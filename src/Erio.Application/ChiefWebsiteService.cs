using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefWebsiteService(
    EditorialDbContext db, WorkspaceGate gate, IntelligenceRuntime runtime,
    ICuratedFeedReader reader, ISelectedWebsiteReader selectedReader, TimeProvider clock)
{
    public async Task<ChiefProjectWebsiteDto> FetchAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefProjectWebsiteRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(workspaceId, "workspaceId");
        Validation.Id(projectId, "projectId");
        Validation.Id(key, "Idempotency-Key");
        if (string.IsNullOrWhiteSpace(request.Url) || request.Url.Length > 2000 ||
            !Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
            throw EditorialException.Invalid("Enter a valid website URL.");
        var url = uri.AbsoluteUri;
        var hash = Validation.Hash($"chiefWebsite|{workspaceId:D}|{projectId:D}|{url}");
        var staged = await gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, manage: true, ct);
            if (!request.FetchConsent)
                throw EditorialException.Invalid("Confirm this project's website fetch before continuing.");
            runtime.Require();
            if (!runtime.ApprovedWebsite(url))
                throw EditorialException.Invalid("Enter a public HTTPS website without credentials or a fragment.");
            var prior = await db.ChiefProjectWebsites.SingleOrDefaultAsync(x =>
                x.CreatedByAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != hash)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different website request.");
                return (Website: prior, New: false);
            }
            var website = new ChiefProjectWebsite
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                CreatedByAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = hash,
                Url = url,
                Publisher = uri.Host,
                RequestedAt = clock.GetUtcNow()
            };
            db.ChiefProjectWebsites.Add(website);
            Audit(actor, website, "chief.website.fetch.requested");
            return (Website: website, New: true);
        }, ct);
        if (!staged.New) return Dto(staged.Website);

        FeedResult? result = null;
        string? failure = null;
        try
        {
            result = runtime.Approved(url)
                ? await reader.ReadAsync(uri, uri.Host, ct)
                : await selectedReader.ReadAsync(uri, ct);
            if (result?.Articles is not { Count: 1 } || result.Warnings is null ||
                result.Articles[0] is not { } article ||
                string.IsNullOrWhiteSpace(article.Title) || article.Title.Length > 300 ||
                string.IsNullOrWhiteSpace(article.Summary) || article.Summary.Length > 4000 ||
                string.IsNullOrWhiteSpace(article.Publisher) || article.Publisher.Length > 300 ||
                !Validation.ValidUtf16(article.Title) || !Validation.ValidUtf16(article.Summary) ||
                article.CanonicalUrl.Length > 2000 ||
                JsonSerializer.Serialize(result.Warnings).Length > 1000 ||
                !result.Warnings.Contains("websitePageRequiresReview", StringComparer.Ordinal) ||
                !runtime.ApprovedWebsite(article.CanonicalUrl) ||
                (!runtime.Approved(url) &&
                    (!Uri.TryCreate(article.CanonicalUrl, UriKind.Absolute, out var canonical) ||
                     !string.Equals(canonical.IdnHost, uri.IdnHost, StringComparison.OrdinalIgnoreCase))))
                failure = "websitePageRequired";
        }
        catch (ProviderFailureException ex) { failure = ex.Code; }
        catch (ProviderOutputException ex) { failure = ex.Code; }
        // The network read happens outside the SQL lock. Recheck authority before
        // storing any returned text, so a revocation during the read wins.
        return await gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, manage: true, ct);
            var website = await db.ChiefProjectWebsites.SingleAsync(x =>
                x.Id == staged.Website.Id && x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct);
            if (website.Status != "fetching") return Dto(website);
            if (failure is null && result is { Articles.Count: 1 })
            {
                var article = result.Articles[0];
                website.Url = article.CanonicalUrl;
                website.Title = article.Title;
                website.Summary = article.Summary;
                website.Publisher = article.Publisher;
                website.WarningsJson = JsonSerializer.Serialize(result.Warnings);
                website.Status = "pendingReview";
                website.FetchedAt = clock.GetUtcNow();
                Audit(actor, website, "chief.website.fetch.reviewReady");
            }
            else
            {
                website.Status = "failed";
                website.ErrorCode = failure ?? "websiteReadFailed";
                Audit(actor, website, "chief.website.fetch.failed");
            }
            website.Version++;
            return Dto(website);
        }, ct);
    }

    public Task<ChiefProjectWebsiteDto[]> ListAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, manage: false, ct);
            return (await db.ChiefProjectWebsites.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Status != "removed")
                .OrderByDescending(x => x.RequestedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct))
                .Select(Dto).ToArray();
        }, ct);

    public Task<bool> RemoveAsync(EditorialActor actor, Guid workspaceId, Guid projectId,
        Guid websiteId, int expectedVersion, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(websiteId, "websiteId");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, manage: true, ct);
            var website = await db.ChiefProjectWebsites.SingleOrDefaultAsync(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Id == websiteId, ct)
                ?? throw EditorialException.Missing();
            if (website.Status == "removed") return true;
            Validation.Version(expectedVersion, website.Version);
            website.Status = "removed";
            website.Url = "";
            website.Title = "";
            website.Summary = "";
            website.Publisher = "";
            website.WarningsJson = "[]";
            website.ErrorCode = null;
            website.Version++;
            var dependentRunIds = await db.ChiefResearchRunSources.Where(x => x.WebsiteId == websiteId)
                .Select(x => x.RunId).ToArrayAsync(ct);
            if (dependentRunIds.Length > 0)
            {
                var runs = await db.ChiefResearchRuns.Where(x => dependentRunIds.Contains(x.Id)).ToArrayAsync(ct);
                var sources = await db.ChiefResearchRunSources.Where(x => dependentRunIds.Contains(x.RunId)).ToArrayAsync(ct);
                foreach (var run in runs)
                    ChiefResearchService.Invalidate(run, sources.Where(x => x.RunId == run.Id), "researchSourceChanged");
            }
            foreach (var watch in await db.ChiefWebsiteWatches.Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId &&
                x.WebsiteId == websiteId).ToArrayAsync(ct))
            {
                watch.Status = "stopped";
                watch.NextCheckAt = null;
                watch.LastErrorCode = "watchSourceRemoved";
                watch.Version++;
                foreach (var check in await db.ChiefWebsiteWatchChecks.Where(x =>
                    x.WatchId == watch.Id).ToArrayAsync(ct))
                {
                    if (check.Status is "fetching" or "pendingReview")
                        check.Status = "invalidated";
                    check.Url = "";
                    check.Title = "";
                    check.Summary = "";
                    check.Publisher = "";
                    check.WarningsJson = "[]";
                    check.ContentDigest = "";
                    check.ErrorCode = "watchSourceRemoved";
                    check.Version++;
                }
            }
            Audit(actor, website, "chief.website.removed");
            return true;
        }, ct);

    public Task<ChiefProjectWebsiteDto> ReviewAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid websiteId, ChiefProjectWebsiteReviewRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(websiteId, "websiteId");
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, manage: true, ct);
            var website = await db.ChiefProjectWebsites.SingleOrDefaultAsync(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Id == websiteId, ct)
                ?? throw EditorialException.Missing();
            if (website.ReviewKey == key)
            {
                if (website.ReviewAccepted != request.Accept)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different review.");
                return Dto(website);
            }
            Validation.Version(request.ExpectedVersion, website.Version);
            if (website.Status != "pendingReview")
                throw EditorialException.Conflict("websiteState", "Only a fetched website awaiting review can be accepted or dismissed.");
            if (request.Accept)
            {
                runtime.Require();
                if (!runtime.ApprovedWebsite(website.Url))
                    throw EditorialException.Conflict("websiteNotApproved", "The website URL is no longer eligible; fetch a current source.");
            }
            website.Status = request.Accept ? "accepted" : "dismissed";
            website.ReviewKey = key;
            website.ReviewAccepted = request.Accept;
            website.ReviewedAt = clock.GetUtcNow();
            website.Version++;
            Audit(actor, website, request.Accept ? "chief.website.accepted" : "chief.website.dismissed");
            return Dto(website);
        }, ct);

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool manage, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x =>
            x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor &&
            x.CanRead && (!manage || x.CanManage) && !x.Revoked &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct)) throw EditorialException.Missing();
    }

    private void Audit(EditorialActor actor, ChiefProjectWebsite website, string action) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = website.WorkspaceId,
            ActorId = actor.AccountId,
            Action = action,
            ResourceType = "chiefProjectWebsite",
            ResourceId = website.Id,
            At = clock.GetUtcNow(),
            CorrelationId = actor.CorrelationId
        });

    private static ChiefProjectWebsiteDto Dto(ChiefProjectWebsite website) =>
        new(website.Id, website.WorkspaceId, website.ProjectId,
            website.Url, website.Title, website.Summary, website.Publisher,
            JsonSerializer.Deserialize<string[]>(website.WarningsJson) ?? [],
            website.Status, website.ErrorCode, website.Version,
            website.RequestedAt, website.FetchedAt, website.ReviewedAt);
}
