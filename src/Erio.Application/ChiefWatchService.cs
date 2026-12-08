using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

/// <summary>Opt-in checks of one already accepted project website. Fetched text is private
/// external evidence until a project manager explicitly reviews the exact check.</summary>
public sealed class ChiefWatchService(EditorialDbContext db, WorkspaceGate gate,
    IntelligenceRuntime runtime, ICuratedFeedReader reader, TimeProvider clock)
{
    private sealed record Work(Guid WatchId, Guid CheckId, Guid Token, Guid ActorId,
        Guid WorkspaceId, Guid ProjectId, Guid WebsiteId, int WebsiteVersion,
        string Url, string Publisher);

    public Task<ChiefWebsiteWatchDto> CreateAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefWebsiteWatchCreateRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(projectId, "projectId");
            Validation.Id(request.WebsiteId, "websiteId");
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var hash = Validation.Hash(JsonSerializer.Serialize(new
            {
                workspaceId,
                projectId,
                request.ExpectedProjectVersion,
                request.WebsiteId,
                request.ExpectedWebsiteVersion,
                request.FrequencyMinutes,
                request.ExpiresAt,
                request.FetchConsent
            }));
            await ChiefIdempotencyLock.AcquireWatchAsync(db, actor.AccountId, key, ct);
            var prior = await db.ChiefWebsiteWatches.SingleOrDefaultAsync(x =>
                x.CreatedByAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != hash)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different watch.");
                return Dto(prior);
            }
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x =>
                (x.SubjectAccountId == actor.AccountId || x.SubjectAccountId == null) &&
                x.ResourceType == "chiefWebsiteWatchKey" &&
                x.ResourceId == key && x.Action == "chief.watch.deletedKey", ct))
                throw EditorialException.Conflict("watchDeleted",
                    "This watch request was deleted. Create a new watch with a new idempotency key.");
            if (!request.FetchConsent)
                throw EditorialException.Invalid("Explicitly consent to recurring website checks.");
            if (request.FrequencyMinutes is < 60 or > 10080)
                throw EditorialException.Invalid("Choose a frequency from 60 minutes to seven days.");
            var now = clock.GetUtcNow();
            if (request.ExpiresAt < now.AddDays(1) || request.ExpiresAt > now.AddDays(30))
                throw EditorialException.Invalid("Choose a watch expiry between one and 30 days from now.");
            var oneHourAgo = now.AddHours(-1);
            var liveCreates = await db.ChiefWebsiteWatches.CountAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.CreatedAt >= oneHourAgo, ct);
            var deletedCreates = await db.AuditEvents.AsNoTracking().CountAsync(x =>
                x.WorkspaceId == workspaceId && x.ResourceType == "chiefWatchProjectUsage" &&
                x.ResourceId == projectId && x.Action == "chief.watch.createdDeleted" &&
                x.At >= oneHourAgo, ct);
            if (liveCreates + deletedCreates >= 20)
                throw new EditorialException(429, "watchRateLimited",
                    "This project has reached 20 watch creations in the past hour. Try again later.");
            var project = await db.ChiefProjects.SingleAsync(x =>
                x.WorkspaceId == workspaceId && x.Id == projectId, ct);
            Validation.Version(request.ExpectedProjectVersion, project.Version);
            runtime.Require();
            var website = await RequireWebsiteAsync(workspaceId, projectId, request.WebsiteId,
                request.ExpectedWebsiteVersion, ct);
            if (await db.ChiefWebsiteWatches.AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.WebsiteId == website.Id &&
                x.Status != "stopped" && x.Status != "expired", ct))
                throw EditorialException.Conflict("watchAlreadyExists",
                    "Pause, resume, or stop the existing watch for this project website.");
            var watch = new ChiefWebsiteWatch
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                WebsiteId = website.Id,
                WebsiteVersion = website.Version,
                CreatedByAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = hash,
                FrequencyMinutes = request.FrequencyMinutes,
                ExpiresAt = request.ExpiresAt,
                CreatedAt = now,
                NextCheckAt = now
            };
            db.ChiefWebsiteWatches.Add(watch);
            Audit(actor.AccountId, watch, "chief.watch.created", actor.CorrelationId);
            return Dto(watch);
        }, ct);

    public Task<ChiefWebsiteWatchDto[]> ListAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            return (await db.ChiefWebsiteWatches.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId)
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct))
                .Select(Dto).ToArray();
        }, ct);

    public Task<ChiefWebsiteWatchDto> GetAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            return Dto(await FindAsync(workspaceId, projectId, watchId, ct));
        }, ct);

    public Task<bool> DeleteAsync(EditorialActor actor, Guid workspaceId, Guid projectId,
        Guid watchId, int expectedVersion, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var watch = await FindAsync(workspaceId, projectId, watchId, ct);
            Validation.Version(expectedVersion, watch.Version);
            await ChiefIdempotencyLock.AcquireWatchAsync(db, watch.CreatedByAccountId,
                watch.IdempotencyKey, ct);
            db.ChiefWebsiteWatchChecks.RemoveRange(await db.ChiefWebsiteWatchChecks
                .Where(x => x.WatchId == watch.Id).ToArrayAsync(ct));
            db.ChiefWebsiteWatches.Remove(watch);
            Audit(actor.AccountId, watch, "chief.watch.deleted", actor.CorrelationId);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                SubjectAccountId = watch.CreatedByAccountId,
                Action = "chief.watch.deletedKey",
                ResourceType = "chiefWebsiteWatchKey",
                ResourceId = watch.IdempotencyKey,
                At = clock.GetUtcNow(),
                CorrelationId = actor.CorrelationId
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.watch.createdDeleted",
                ResourceType = "chiefWatchProjectUsage",
                ResourceId = projectId,
                At = watch.CreatedAt,
                CorrelationId = actor.CorrelationId
            });
            return true;
        }, ct);

    public Task<ChiefWebsiteWatchCheckDto[]> ChecksAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            await FindAsync(workspaceId, projectId, watchId, ct);
            return (await db.ChiefWebsiteWatchChecks.AsNoTracking().Where(x => x.WatchId == watchId)
                .OrderByDescending(x => x.SlotAt).Take(100).ToArrayAsync(ct)).Select(Dto).ToArray();
        }, ct);

    public Task<ChiefWebsiteWatchDto> PauseAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, ChiefWebsiteWatchVersionRequest request, CancellationToken ct) =>
        ChangeAsync(actor, workspaceId, projectId, watchId, request.ExpectedVersion, "paused", ct);

    public Task<ChiefWebsiteWatchDto> StopAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, ChiefWebsiteWatchVersionRequest request, CancellationToken ct) =>
        ChangeAsync(actor, workspaceId, projectId, watchId, request.ExpectedVersion, "stopped", ct);

    private Task<ChiefWebsiteWatchDto> ChangeAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, int expectedVersion, string target, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var watch = await FindAsync(workspaceId, projectId, watchId, ct);
            Validation.Version(expectedVersion, watch.Version);
            if (target == "paused" && watch.Status != "active" ||
                target == "stopped" && watch.Status is not ("active" or "paused"))
                throw EditorialException.Conflict("watchState", "The watch cannot make this transition from its current state.");
            watch.Status = target;
            watch.NextCheckAt = null;
            watch.Version++;
            await RedactPendingChecksAsync(watch.Id, target == "stopped" ? "watchStopped" : "watchPaused", ct);
            Audit(actor.AccountId, watch, "chief.watch." + target, actor.CorrelationId);
            return Dto(watch);
        }, ct);

    public Task<ChiefWebsiteWatchDto> ResumeAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, ChiefWebsiteWatchResumeRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var watch = await FindAsync(workspaceId, projectId, watchId, ct);
            Validation.Version(request.ExpectedVersion, watch.Version);
            if (watch.Status != "paused")
                throw EditorialException.Conflict("watchState", "Only a paused watch can resume.");
            if (!request.FetchConsent)
                throw EditorialException.Invalid("Confirm recurring website checks before resuming.");
            if (clock.GetUtcNow() >= watch.ExpiresAt)
                throw EditorialException.Conflict("watchExpired", "This watch has expired. Stop it and create a new consented watch.");
            await RequireWebsiteAsync(workspaceId, projectId, watch.WebsiteId,
                request.ExpectedWebsiteVersion, ct);
            if (request.ExpectedWebsiteVersion != watch.WebsiteVersion)
                throw EditorialException.Stale();
            watch.Status = "active";
            watch.NextCheckAt = clock.GetUtcNow();
            watch.LastErrorCode = null;
            watch.Version++;
            Audit(actor.AccountId, watch, "chief.watch.resumed", actor.CorrelationId);
            return Dto(watch);
        }, ct);

    public Task<ChiefWebsiteWatchCheckDto> ReviewAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid watchId, Guid checkId, ChiefWebsiteWatchCheckReviewRequest request,
        Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var watch = await FindAsync(workspaceId, projectId, watchId, ct);
            var check = await db.ChiefWebsiteWatchChecks.SingleOrDefaultAsync(x =>
                x.Id == checkId && x.WatchId == watchId && x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId, ct) ?? throw EditorialException.Missing();
            if (check.ReviewKey == key)
            {
                if (check.ReviewExpectedVersion != request.ExpectedVersion ||
                    check.ReviewExpectedWebsiteVersion != request.ExpectedWebsiteVersion ||
                    check.ReviewAccepted != request.Accept)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different check review.");
                return Dto(check);
            }
            Validation.Version(request.ExpectedVersion, check.Version);
            if (check.Status != "pendingReview" || watch.Status is "stopped" or "expired")
                throw EditorialException.Conflict("watchCheckState", "Only a pending check on a current watch can be reviewed.");
            var website = await RequireWebsiteAsync(workspaceId, projectId, watch.WebsiteId,
                request.ExpectedWebsiteVersion, ct);
            if (website.Version != check.WebsiteVersion || watch.WebsiteVersion != website.Version)
                throw EditorialException.Stale();
            if (request.Accept)
            {
                if (!runtime.Approved(check.Url))
                    throw EditorialException.Conflict("watchSourceChanged", "The observed destination is no longer approved.");
                website.Url = check.Url;
                website.Title = check.Title;
                website.Summary = check.Summary;
                website.Publisher = check.Publisher;
                website.WarningsJson = check.WarningsJson;
                website.Version++;
                website.FetchedAt = check.FinishedAt;
                website.ReviewedAt = clock.GetUtcNow();
                watch.WebsiteVersion = website.Version;
                await InvalidateResearchAsync(website.Id, ct);
            }
            check.Status = request.Accept ? "accepted" : "dismissed";
            check.ReviewKey = key;
            check.ReviewExpectedVersion = request.ExpectedVersion;
            check.ReviewExpectedWebsiteVersion = request.ExpectedWebsiteVersion;
            check.ReviewAccepted = request.Accept;
            check.ReviewedAt = clock.GetUtcNow();
            check.Version++;
            if (watch.Status == "active")
                ScheduleNext(watch);
            watch.Version++;
            Audit(actor.AccountId, watch, request.Accept ? "chief.watch.check.accepted" : "chief.watch.check.dismissed", actor.CorrelationId);
            return Dto(check);
        }, ct);

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidate = await db.ChiefWebsiteWatches.AsNoTracking().Where(x =>
            x.Status == "active" && x.NextCheckAt != null && x.NextCheckAt <= now &&
            !db.ChiefWebsiteWatchChecks.Any(c => c.WatchId == x.Id &&
                c.Status == "fetching" && c.LeaseUntil > now))
            .OrderBy(x => x.NextCheckAt).Select(x => new
            { x.Id, x.WorkspaceId, x.ProjectId, x.CreatedByAccountId }).FirstOrDefaultAsync(ct);
        if (candidate is null) return false;
        Work? work;
        try
        {
            work = await gate.RunAsync(candidate.CreatedByAccountId, candidate.WorkspaceId,
                null, Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.CreatedByAccountId, candidate.WorkspaceId,
                        candidate.ProjectId, true, ct);
                    var watch = await FindAsync(candidate.WorkspaceId, candidate.ProjectId, candidate.Id, ct);
                    if (watch.Status != "active" || watch.NextCheckAt is null ||
                        watch.NextCheckAt > clock.GetUtcNow()) return null;
                    if (clock.GetUtcNow() >= watch.ExpiresAt)
                    {
                        watch.Status = "expired";
                        watch.NextCheckAt = null;
                        watch.Version++;
                        await RedactPendingChecksAsync(watch.Id, "watchExpired", ct);
                        return null;
                    }
                    ChiefProjectWebsite website;
                    try
                    {
                        website = await RequireWebsiteAsync(watch.WorkspaceId, watch.ProjectId,
                            watch.WebsiteId, watch.WebsiteVersion, ct);
                    }
                    catch (EditorialException e) when (e.Status is 404 or 409)
                    {
                        watch.Status = "stopped";
                        watch.NextCheckAt = null;
                        watch.LastErrorCode = "watchSourceChanged";
                        watch.Version++;
                        await RedactPendingChecksAsync(watch.Id, "watchSourceChanged", ct);
                        return null;
                    }
                    var check = await db.ChiefWebsiteWatchChecks.SingleOrDefaultAsync(x =>
                        x.WatchId == watch.Id && x.Status == "fetching", ct);
                    if (check is not null && check.LeaseUntil > clock.GetUtcNow()) return null;
                    if (check is not null && check.Attempts >= 2)
                    {
                        check.Status = "failed";
                        check.ErrorCode = "watchFetchInterrupted";
                        check.FinishedAt = clock.GetUtcNow();
                        check.Version++;
                        Advance(watch, check.ErrorCode);
                        return null;
                    }
                    var token = Guid.NewGuid();
                    if (check is null)
                    {
                        check = new ChiefWebsiteWatchCheck
                        {
                            Id = Guid.NewGuid(),
                            WorkspaceId = watch.WorkspaceId,
                            ProjectId = watch.ProjectId,
                            WatchId = watch.Id,
                            WebsiteVersion = website.Version,
                            SlotAt = watch.NextCheckAt.Value,
                            FetchToken = token,
                            LeaseUntil = clock.GetUtcNow().AddSeconds(40),
                            StartedAt = clock.GetUtcNow()
                        };
                        db.ChiefWebsiteWatchChecks.Add(check);
                    }
                    else
                    {
                        check.Attempts++;
                        check.FetchToken = token;
                        check.LeaseUntil = clock.GetUtcNow().AddSeconds(40);
                        check.Version++;
                    }
                    return new Work(watch.Id, check.Id, token, watch.CreatedByAccountId,
                        watch.WorkspaceId, watch.ProjectId, website.Id, website.Version,
                        website.Url, website.Publisher);
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            db.ChangeTracker.Clear();
            await StopUntrustedAsync(candidate.Id, "watchAuthorizationChanged", ct);
            return true;
        }
        if (work is null) return true;
        FeedResult? result = null;
        string? failure = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            result = await reader.ReadAsync(new Uri(work.Url), new Uri(work.Url).Host, timeout.Token);
            failure = ValidateResult(result);
        }
        catch (ProviderFailureException e) { failure = e.Code; }
        catch (ProviderOutputException e) { failure = e.Code; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { failure = "watchFetchTimedOut"; }
        try
        {
            return await gate.RunAsync(work.ActorId, work.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(work.ActorId, work.WorkspaceId, work.ProjectId, true, ct);
                    var watch = await FindAsync(work.WorkspaceId, work.ProjectId, work.WatchId, ct);
                    var check = await db.ChiefWebsiteWatchChecks.SingleAsync(x => x.Id == work.CheckId &&
                        x.WatchId == work.WatchId, ct);
                    if (watch.Status != "active" || check.Status != "fetching" ||
                        check.FetchToken != work.Token) return false;
                    ChiefProjectWebsite website;
                    try
                    {
                        website = await RequireWebsiteAsync(work.WorkspaceId, work.ProjectId,
                            work.WebsiteId, work.WebsiteVersion, ct);
                    }
                    catch (EditorialException e) when (e.Status is 404 or 409)
                    {
                        watch.Status = "stopped";
                        watch.NextCheckAt = null;
                        watch.LastErrorCode = "watchSourceChanged";
                        watch.Version++;
                        await RedactPendingChecksAsync(watch.Id, "watchSourceChanged", ct);
                        return true;
                    }
                    if (clock.GetUtcNow() >= watch.ExpiresAt)
                    {
                        watch.Status = "expired";
                        watch.NextCheckAt = null;
                        watch.Version++;
                        await RedactPendingChecksAsync(watch.Id, "watchExpired", ct);
                        return true;
                    }
                    check.FinishedAt = clock.GetUtcNow();
                    if (failure is not null || result is null)
                    {
                        check.Status = "failed";
                        check.ErrorCode = failure ?? "watchFetchFailed";
                        Advance(watch, check.ErrorCode);
                    }
                    else
                    {
                        var article = result.Articles[0];
                        var digest = Digest(article.CanonicalUrl, article.Title, article.Summary, article.Publisher);
                        var baseline = Digest(website.Url, website.Title, website.Summary, website.Publisher);
                        var dismissed = await db.ChiefWebsiteWatchChecks.AsNoTracking().AnyAsync(x =>
                            x.WatchId == watch.Id && x.Status == "dismissed" && x.ContentDigest == digest, ct);
                        check.ContentDigest = digest;
                        if (digest == baseline || dismissed)
                        {
                            check.Status = "unchanged";
                            check.ErrorCode = dismissed && digest != baseline ? "previouslyDismissedChange" : null;
                            Advance(watch, null);
                        }
                        else
                        {
                            check.Status = "pendingReview";
                            check.Url = article.CanonicalUrl;
                            check.Title = article.Title;
                            check.Summary = article.Summary;
                            check.Publisher = article.Publisher;
                            check.WarningsJson = JsonSerializer.Serialize(result.Warnings);
                            watch.NextCheckAt = null;
                            watch.LastCheckAt = clock.GetUtcNow();
                            watch.LastErrorCode = null;
                            watch.Version++;
                        }
                    }
                    check.Version++;
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            db.ChangeTracker.Clear();
            await StopUntrustedAsync(work.WatchId, "watchAuthorizationChanged", ct);
            return true;
        }
    }

    private string? ValidateResult(FeedResult? result)
    {
        if (result?.Articles is not { Count: 1 } || result.Warnings is null ||
            result.Articles[0] is not { } article ||
            string.IsNullOrWhiteSpace(article.Title) || article.Title.Length > 300 ||
            string.IsNullOrWhiteSpace(article.Summary) || article.Summary.Length > 4000 ||
            string.IsNullOrWhiteSpace(article.Publisher) || article.Publisher.Length > 300 ||
            !Validation.ValidUtf16(article.Title) || !Validation.ValidUtf16(article.Summary) ||
            article.CanonicalUrl.Length > 2000 ||
            JsonSerializer.Serialize(result.Warnings).Length > 1000 ||
            !result.Warnings.Contains("websitePageRequiresReview", StringComparer.Ordinal) ||
            !runtime.Approved(article.CanonicalUrl)) return "watchPageRejected";
        return null;
    }

    private void Advance(ChiefWebsiteWatch watch, string? error)
    {
        watch.LastCheckAt = clock.GetUtcNow();
        watch.LastErrorCode = error;
        ScheduleNext(watch);
        watch.Version++;
    }

    private void ScheduleNext(ChiefWebsiteWatch watch)
    {
        var next = clock.GetUtcNow().AddMinutes(watch.FrequencyMinutes);
        if (next >= watch.ExpiresAt)
        {
            watch.Status = "expired";
            watch.NextCheckAt = null;
        }
        else watch.NextCheckAt = next;
    }

    private async Task StopUntrustedAsync(Guid watchId, string code, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var watch = await db.ChiefWebsiteWatches.SingleOrDefaultAsync(x => x.Id == watchId, ct);
        if (watch is not null && watch.Status is "active" or "paused")
        {
            watch.Status = "stopped";
            watch.NextCheckAt = null;
            watch.LastErrorCode = code;
            watch.Version++;
            await RedactPendingChecksAsync(watch.Id, code, ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private async Task RedactPendingChecksAsync(Guid watchId, string code, CancellationToken ct)
    {
        foreach (var check in await db.ChiefWebsiteWatchChecks.Where(x => x.WatchId == watchId &&
            (x.Status == "fetching" || x.Status == "pendingReview")).ToArrayAsync(ct))
        {
            check.Status = "invalidated";
            check.Url = "";
            check.Title = "";
            check.Summary = "";
            check.Publisher = "";
            check.WarningsJson = "[]";
            check.ContentDigest = "";
            check.ErrorCode = code;
            check.Version++;
        }
    }

    private async Task InvalidateResearchAsync(Guid websiteId, CancellationToken ct)
    {
        var runIds = await db.ChiefResearchRunSources.Where(x => x.WebsiteId == websiteId)
            .Select(x => x.RunId).ToArrayAsync(ct);
        foreach (var run in await db.ChiefResearchRuns.Where(x => runIds.Contains(x.Id)).ToArrayAsync(ct))
        {
            run.Status = "invalidated";
            run.ReviewStatus = "pending";
            run.ErrorCode = "researchSourceChanged";
            run.Version++;
        }
        foreach (var source in await db.ChiefResearchRunSources.Where(x => runIds.Contains(x.RunId)).ToArrayAsync(ct))
        {
            source.Status = "invalidated";
            source.Claim = "";
            source.SupportingText = "";
            source.ErrorCode = "researchSourceChanged";
        }
    }

    private async Task<ChiefProjectWebsite> RequireWebsiteAsync(Guid workspaceId, Guid projectId,
        Guid websiteId, int expectedVersion, CancellationToken ct)
    {
        var website = await db.ChiefProjectWebsites.SingleOrDefaultAsync(x => x.Id == websiteId &&
            x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct);
        if (website is null || website.Status != "accepted" || website.Version != expectedVersion ||
            !runtime.Approved(website.Url))
            throw EditorialException.Conflict("watchSourceChanged", "Choose a current accepted project website on an approved host.");
        return website;
    }

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool manage, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.ProjectId == projectId && x.AccountId == actor && x.CanRead &&
            (!manage || x.CanManage) && !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > now), ct))
            throw EditorialException.Missing();
    }

    private async Task<ChiefWebsiteWatch> FindAsync(Guid workspaceId, Guid projectId,
        Guid watchId, CancellationToken ct) =>
        await db.ChiefWebsiteWatches.SingleOrDefaultAsync(x => x.Id == watchId &&
            x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct)
        ?? throw EditorialException.Missing();

    private static ChiefWebsiteWatchDto Dto(ChiefWebsiteWatch watch) =>
        new(watch.Id, watch.WorkspaceId, watch.ProjectId, watch.WebsiteId,
            watch.WebsiteVersion, watch.FrequencyMinutes, watch.ExpiresAt, watch.Status,
            watch.Version, watch.NextCheckAt, watch.LastCheckAt, watch.LastErrorCode,
            watch.CreatedAt);

    private static ChiefWebsiteWatchCheckDto Dto(ChiefWebsiteWatchCheck check) =>
        new(check.Id, check.WatchId, check.WebsiteVersion, check.SlotAt, check.Status,
            check.Version, check.Url, check.Title, check.Summary, check.Publisher,
            JsonSerializer.Deserialize<string[]>(check.WarningsJson) ?? [], check.ErrorCode,
            check.StartedAt, check.FinishedAt, check.ReviewedAt);

    private void Audit(Guid actor, ChiefWebsiteWatch watch, string action, string correlation) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = watch.WorkspaceId,
            ActorId = actor,
            Action = action,
            ResourceType = "chiefWebsiteWatch",
            ResourceId = watch.Id,
            At = clock.GetUtcNow(),
            CorrelationId = correlation
        });

    private static string Digest(string url, string title, string summary, string publisher) =>
        Validation.Hash(JsonSerializer.Serialize(new { url, title, summary, publisher }));
}
