using System.Text.Json;
using System.Net.Mail;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefScoutService(EditorialDbContext db, WorkspaceGate gate,
    IntelligenceRuntime runtime, IScoutPageReader reader, TimeProvider clock)
{
    public Task<ChiefScoutRunDto> StartAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefScoutStartRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(projectId, "projectId");
            Validation.Id(key, "Idempotency-Key");
            var name = Validation.Text(request.TargetName, "targetName", 200).Trim();
            if (name.Length < 3 || request.MaxPages is < 1 or > 5 || !request.FetchConsent ||
                string.IsNullOrWhiteSpace(request.SeedUrl) || request.SeedUrl.Length > 2000 ||
                !Uri.TryCreate(request.SeedUrl, UriKind.Absolute, out var uri))
                throw EditorialException.Invalid("Choose a target, one to five pages, and confirm the website fetch.");
            runtime.Require();
            if (!runtime.ApprovedWebsite(uri.AbsoluteUri))
                throw EditorialException.Invalid("Choose a public HTTPS website without credentials or a fragment.");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: true, ct);
            var url = uri.AbsoluteUri;
            var fingerprint = Validation.Hash(JsonSerializer.Serialize(new
            { workspaceId, projectId, request.ExpectedProjectVersion, name, url, request.MaxPages }));
            await ChiefIdempotencyLock.AcquireScoutAsync(db, actor.AccountId, key, ct);
            var prior = await db.ChiefScoutRuns.SingleOrDefaultAsync(x =>
                x.RequestedByAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.Status == "deleted")
                    throw EditorialException.Conflict("scoutDeleted", "This scout was deleted. Start a new one with a new request key.");
                if (prior.RequestHash != fingerprint)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different scout request.");
                if (!await AuthorityCurrentAsync(prior, ct)) await InvalidateAsync(prior, ct);
                return await DtoAsync(prior, ct);
            }
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.ResourceType == "chiefScoutRunKey" &&
                x.ResourceId == key && x.SubjectAccountId == actor.AccountId && x.Action == "chief.scout.deletedKey", ct))
                throw EditorialException.Conflict("scoutDeleted", "This scout was deleted. Start a new one with a new request key.");
            var project = await db.ChiefProjects.SingleAsync(x =>
                x.WorkspaceId == workspaceId && x.Id == projectId, ct);
            Validation.Version(request.ExpectedProjectVersion, project.Version);
            if (await db.ChiefScoutRuns.AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && (x.Status == "queued" || x.Status == "fetching"), ct))
                throw EditorialException.Conflict("scoutAlreadyRunning", "Wait for the current site scout to finish.");
            var hour = clock.GetUtcNow().AddHours(-1);
            if (await db.ChiefScoutRuns.CountAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.RequestedAt >= hour, ct) >= 10 ||
                await db.ChiefScoutRuns.CountAsync(x => x.RequestedByAccountId == actor.AccountId &&
                x.RequestedAt >= hour, ct) >= 20 ||
                await db.ChiefScoutRuns.CountAsync(x => x.Host == uri.IdnHost &&
                x.RequestedByAccountId == actor.AccountId && x.RequestedAt >= hour, ct) >= 10)
                throw new EditorialException(429, "scoutRateLimited", "Site scout limit reached. Try again later.");
            var member = await db.Memberships.AsNoTracking().Where(x => x.WorkspaceId == workspaceId &&
                x.AccountId == actor.AccountId).Select(x => x.Version).SingleAsync(ct);
            var grant = await db.ChiefProjectGrants.AsNoTracking().Where(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.AccountId == actor.AccountId).Select(x => x.Version).SingleAsync(ct);
            var run = new ChiefScoutRun
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                RequestedByAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = fingerprint,
                TargetName = name,
                SeedUrl = url,
                Host = uri.IdnHost,
                MaxPages = request.MaxPages,
                MembershipVersion = member,
                GrantVersion = grant,
                RequestedAt = clock.GetUtcNow()
            };
            db.ChiefScoutRuns.Add(run);
            Audit(actor.AccountId, run, "chief.scout.requested", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefScoutRunDto[]> ListAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) => gate.RunAsync(actor.AccountId,
        workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: false, ct);
            var runs = await db.ChiefScoutRuns.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Status != "deleted")
                .OrderByDescending(x => x.RequestedAt).Take(10).ToArrayAsync(ct);
            var result = new List<ChiefScoutRunDto>();
            foreach (var run in runs)
            {
                if (!await AuthorityCurrentAsync(run, ct))
                {
                    var tracked = await FindAsync(workspaceId, projectId, run.Id, ct);
                    await InvalidateAsync(tracked, ct);
                    result.Add(await DtoAsync(tracked, ct));
                }
                else result.Add(await DtoAsync(run, ct));
            }
            return result.ToArray();
        }, ct);

    public Task<ChiefScoutRunDto> GetAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, CancellationToken ct) => gate.RunAsync(actor.AccountId,
        workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: false, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (!await AuthorityCurrentAsync(run, ct)) await InvalidateAsync(run, ct);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefScoutRunDto> ReviewPageAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, Guid pageId, ChiefScoutPageReviewRequest request,
        Guid key, CancellationToken ct) => gate.RunAsync(actor.AccountId, workspaceId,
        null, Capability.Scope, async _ =>
        {
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (run.Status is not ("awaitingReview" or "partial"))
                throw EditorialException.Conflict("scoutNotReviewable", "Wait for the site scout to finish fetching.");
            if (!await AuthorityCurrentAsync(run, ct))
            {
                await InvalidateAsync(run, ct);
                return await DtoAsync(run, ct);
            }
            var page = await db.ChiefScoutPages.SingleOrDefaultAsync(x => x.RunId == runId && x.Id == pageId, ct)
                ?? throw EditorialException.Missing();
            if (page.ReviewKey == key)
            {
                if (page.ReviewAccepted != request.Accept)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different review.");
                return await DtoAsync(run, ct);
            }
            Validation.Version(request.ExpectedVersion, page.Version);
            if (page.Status != "pendingReview")
                throw EditorialException.Conflict("scoutPageState", "Only a fetched page awaiting review can be accepted or dismissed.");
            page.Status = request.Accept ? "accepted" : "dismissed";
            page.ReviewAccepted = request.Accept;
            page.ReviewKey = key;
            page.ReviewedByAccountId = actor.AccountId;
            page.ReviewedAt = clock.GetUtcNow();
            page.Version++;
            run.Version++;
            Audit(actor.AccountId, run, request.Accept ? "chief.scout.page.accepted" : "chief.scout.page.dismissed",
                actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefScoutRunDto> CancelAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefScoutVersionRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status is not ("queued" or "fetching"))
                throw EditorialException.Conflict("scoutNotRunning", "This scout is no longer running.");
            run.Status = "cancelled";
            run.ErrorCode = "scoutCancelled";
            run.FinishedAt = clock.GetUtcNow();
            run.Version++;
            await ErasePagesAsync(run.Id, ct);
            Audit(actor.AccountId, run, "chief.scout.cancelled", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefScoutRunDto> RetryAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefScoutVersionRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status != "failed" || run.Attempts >= 2 || !await AuthorityCurrentAsync(run, ct))
                throw EditorialException.Conflict("scoutRetryUnavailable", "Start a new scout with current access.");
            await ErasePagesAsync(run.Id, ct);
            run.Status = "queued";
            run.ErrorCode = null;
            run.StartedAt = null;
            run.FinishedAt = null;
            run.Version++;
            Audit(actor.AccountId, run, "chief.scout.retried", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<bool> DeleteAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, int expectedVersion, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, execute: true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(expectedVersion, run.Version);
            await ChiefIdempotencyLock.AcquireScoutAsync(db, run.RequestedByAccountId, run.IdempotencyKey, ct);
            await ErasePagesAsync(run.Id, ct);
            // A text-free tombstone keeps hourly project, account and host limits
            // effective after deletion, without retaining captured source content.
            run.Status = "deleted";
            run.TargetName = "";
            run.SeedUrl = "";
            run.ErrorCode = null;
            run.FinishedAt = clock.GetUtcNow();
            run.Version++;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                SubjectAccountId = run.RequestedByAccountId,
                Action = "chief.scout.deletedKey",
                ResourceType = "chiefScoutRunKey",
                ResourceId = run.IdempotencyKey,
                At = clock.GetUtcNow(),
                CorrelationId = actor.CorrelationId
            });
            Audit(actor.AccountId, run, "chief.scout.deleted", actor.CorrelationId);
            return true;
        }, ct);

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var old = clock.GetUtcNow().AddMinutes(-2);
        var candidate = await db.ChiefScoutRuns.AsNoTracking()
            .Where(x => x.Status == "queued" || (x.Status == "fetching" && x.StartedAt < old))
            .OrderBy(x => x.RequestedAt)
            .Select(x => new { x.Id, x.WorkspaceId, x.ProjectId, x.RequestedByAccountId })
            .FirstOrDefaultAsync(ct);
        if (candidate is null) return false;
        Claim? claim = null;
        try
        {
            claim = await gate.RunAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                null, Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                        candidate.ProjectId, execute: true, ct);
                    var run = await FindAsync(candidate.WorkspaceId, candidate.ProjectId, candidate.Id, ct);
                    if (run.Status == "fetching")
                    {
                        await ErasePagesAsync(run.Id, ct);
                        Fail(run, "scoutFetchInterrupted");
                        return null;
                    }
                    if (run.Status != "queued") return null;
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        await InvalidateAsync(run, ct);
                        return null;
                    }
                    run.Status = "fetching";
                    run.StartedAt = clock.GetUtcNow();
                    run.Attempts++;
                    run.Version++;
                    return new Claim(run.Id, run.WorkspaceId, run.ProjectId,
                        run.RequestedByAccountId, run.Attempts, run.SeedUrl, run.Host, run.MaxPages);
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutAuthorityAsync(candidate.Id, candidate.WorkspaceId, ct);
            return true;
        }
        if (claim is null) return true;
        var targets = new List<string> { claim.SeedUrl };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failures = 0;
        for (var index = 0; index < targets.Count && index < claim.MaxPages; index++)
        {
            var url = targets[index];
            if (!seen.Add(url)) continue;
            try
            {
                if (!await CanContinueAsync(claim, ct)) return true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                var content = await reader.ReadAsync(new Uri(url), claim.Host, timeout.Token);
                if (!ValidPage(content, claim.Host))
                    throw new ProviderOutputException("scoutInvalidPage");
                if (!await CommitPageAsync(claim, content, null, ct)) return true;
                if (index == 0)
                {
                    foreach (var link in content.Links.OrderBy(x => LinkPriority(x.Kind)))
                    {
                        if (targets.Count >= claim.MaxPages) break;
                        if (ValidLinkUrl(link.Url, claim.Host) &&
                            !targets.Contains(link.Url, StringComparer.OrdinalIgnoreCase)) targets.Add(link.Url);
                    }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
            {
                if (ct.IsCancellationRequested) throw;
                failures++;
                var code = e switch
                {
                    ProviderFailureException failure => failure.Code,
                    ProviderOutputException output => output.Code,
                    _ => "scoutReadFailed"
                };
                if (!await CommitPageAsync(claim, null, new FailedPage(url, code), ct)) return true;
                if (index == 0) break;
            }
        }
        try
        {
            await gate.RunAsync(claim.AccountId, claim.WorkspaceId, null, Capability.Scope, async _ =>
            {
                await RequireProjectAsync(claim.AccountId, claim.WorkspaceId, claim.ProjectId, execute: true, ct);
                var run = await FindAsync(claim.WorkspaceId, claim.ProjectId, claim.Id, ct);
                if (run.Status != "fetching" || run.Attempts != claim.Attempt) return false;
                if (!await AuthorityCurrentAsync(run, ct)) await InvalidateAsync(run, ct);
                else
                {
                    var count = await db.ChiefScoutPages.CountAsync(x => x.RunId == run.Id &&
                        x.Status == "pendingReview", ct);
                    run.Status = count == 0 ? "failed" : failures > 0 ? "partial" : "awaitingReview";
                    run.ErrorCode = count == 0 ? "scoutNoReadablePages" : failures > 0 ? "scoutSomePagesFailed" : null;
                    run.FinishedAt = clock.GetUtcNow();
                    run.Version++;
                }
                return true;
            }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        { await InvalidateWithoutAuthorityAsync(claim.Id, claim.WorkspaceId, ct); }
        return true;
    }

    private static int LinkPriority(string kind) => kind switch
    { "contact" => 0, "mandate" => 1, "about" => 2, "activity" => 3, _ => 4 };

    private static bool ValidPage(ScoutPageContent page, string host) =>
        page is not null && page.Url.Length <= 2000 && page.Title.Length is > 0 and <= 300 &&
        page.Text.Length is >= 20 and <= 12000 && Validation.ValidUtf16(page.Text) &&
        Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase) &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        page.Links is { Length: <= 20 } && page.ContactLinks is { Length: <= 20 } &&
        page.Links.All(x => x.Label.Length <= 160 && ValidLinkUrl(x.Url, host)) &&
        page.ContactLinks.All(x => x.Label.Length is > 0 and <= 160 &&
            (x.Kind is "email" or "phone" or "contactPage" or "form") &&
            x.Url.Length <= 300 && ValidContactUrl(x, host) &&
            page.Text.Contains(x.Url, StringComparison.Ordinal) &&
            page.Text.Contains(x.Label, StringComparison.Ordinal)) &&
        JsonSerializer.Serialize(page.ContactLinks).Length <= 4000;

    private static bool ValidContactUrl(ScoutPageLink link, string host) => link.Kind switch
    {
        "email" => link.Url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) &&
            !link.Url.Contains('%') && !link.Url.Contains('?') &&
            !link.Url.Any(char.IsControl) && !link.Url.Any(char.IsWhiteSpace) &&
            MailAddress.TryCreate(link.Url[7..], out var mailbox) &&
            mailbox.Address == link.Url[7..],
        "phone" => link.Url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase) &&
            link.Url[4..].Length is >= 6 and <= 32 &&
            link.Url[4..].All(c => char.IsDigit(c) || c is '+' or '-' or '(' or ')' or ' '),
        "contactPage" or "form" => ValidLinkUrl(link.Url, host),
        _ => false
    };

    private static bool ValidLinkUrl(string url, string host) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Fragment.Length == 0 && uri.AbsoluteUri.Length <= 2000 &&
        string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase) &&
        !IntelligenceRuntime.HasCredentials(uri);

    private async Task<bool> CanContinueAsync(Claim claim, CancellationToken ct)
    {
        try
        {
            return await gate.RunAsync(claim.AccountId, claim.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(claim.AccountId, claim.WorkspaceId, claim.ProjectId, execute: true, ct);
                    var run = await FindAsync(claim.WorkspaceId, claim.ProjectId, claim.Id, ct);
                    if (run.Status != "fetching" || run.Attempts != claim.Attempt) return false;
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        await InvalidateAsync(run, ct);
                        return false;
                    }
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutAuthorityAsync(claim.Id, claim.WorkspaceId, ct);
            return false;
        }
    }

    private async Task<bool> CommitPageAsync(Claim claim, ScoutPageContent? content,
        FailedPage? failed, CancellationToken ct)
    {
        try
        {
            return await gate.RunAsync(claim.AccountId, claim.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(claim.AccountId, claim.WorkspaceId, claim.ProjectId, execute: true, ct);
                    var run = await FindAsync(claim.WorkspaceId, claim.ProjectId, claim.Id, ct);
                    if (run.Status != "fetching" || run.Attempts != claim.Attempt) return false;
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        await InvalidateAsync(run, ct);
                        return false;
                    }
                    var address = content?.Url ?? failed!.Url;
                    if (!await db.ChiefScoutPages.AnyAsync(x => x.RunId == run.Id && x.Url == address, ct))
                        db.ChiefScoutPages.Add(new ChiefScoutPage
                        {
                            Id = Guid.NewGuid(),
                            RunId = run.Id,
                            Url = address,
                            Title = content?.Title ?? "",
                            Text = content?.Text ?? "",
                            Sha256 = content is null ? "" : Validation.Hash(content.Text),
                            ContactLinksJson = content is null ? "[]" : JsonSerializer.Serialize(content.ContactLinks),
                            Status = content is null ? "failed" : "pendingReview",
                            ErrorCode = failed?.Code,
                            FetchedAt = clock.GetUtcNow()
                        });
                    run.Version++;
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutAuthorityAsync(claim.Id, claim.WorkspaceId, ct);
            return false;
        }
    }

    private async Task<bool> AuthorityCurrentAsync(ChiefScoutRun run, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.Id == run.ProjectId && x.Status == "active", ct) &&
            await db.Memberships.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.AccountId == run.RequestedByAccountId && x.Active && x.Version == run.MembershipVersion, ct) &&
            await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.ProjectId == run.ProjectId && x.AccountId == run.RequestedByAccountId &&
            x.CanRead && x.CanManage && x.CanExecute && !x.Revoked && x.Version == run.GrantVersion &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct);
    }

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId,
        Guid projectId, bool execute, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.ProjectId == projectId && x.AccountId == actor && x.CanRead && !x.Revoked &&
            (!execute || (x.CanManage && x.CanExecute)) && (x.ExpiresAt == null || x.ExpiresAt > now), ct))
            throw EditorialException.Missing();
    }

    private async Task<ChiefScoutRun> FindAsync(Guid workspaceId, Guid projectId,
        Guid runId, CancellationToken ct) => await db.ChiefScoutRuns.SingleOrDefaultAsync(x =>
        x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Id == runId && x.Status != "deleted", ct)
        ?? throw EditorialException.Missing();

    private async Task<ChiefScoutRunDto> DtoAsync(ChiefScoutRun run, CancellationToken ct)
    {
        var pages = run.Status is "invalidated" or "cancelled" or "deleted" ? [] :
            await db.ChiefScoutPages.Where(x => x.RunId == run.Id)
                .OrderBy(x => x.FetchedAt).ThenBy(x => x.Id).ToArrayAsync(ct);
        var pageDtos = pages.Select(PageDto).ToArray();
        var accepted = pageDtos.Where(x => x.Status == "accepted" &&
            x.Sha256 == Validation.Hash(x.Text)).ToArray();
        var routes = accepted.SelectMany(x => x.ContactLinks.Select(link => link with
        { PageId = x.Id, PageVersion = x.Version, PageSha256 = x.Sha256, PageUrl = x.Url }))
            .OrderBy(x => x.Kind switch
            { "email" => 0, "form" => 1, "contactPage" => 2, "phone" => 3, _ => 4 })
            .DistinctBy(x => x.Value, StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        var first = accepted.FirstOrDefault(x => x.Text.Length >= 20);
        var quote = first?.Text[..Math.Min(first.Text.Length, 300)];
        var card = accepted.Length == 0 ? null : new ChiefScoutCardDto(run.TargetName, run.Host,
            quote, first?.Id, routes, new[]
            {
                routes.Length == 0 ? "Published professional contact route unknown." : null,
                "Investor fit and personal interests require further evidence review."
            }.Where(x => x is not null).Select(x => x!).ToArray());
        return new ChiefScoutRunDto(run.Id, run.WorkspaceId, run.ProjectId, run.TargetName,
            run.SeedUrl, run.Host, run.Status, run.Version, run.Attempts, run.MaxPages,
            pageDtos, card, run.ErrorCode, run.RequestedAt, run.FinishedAt);
    }

    private static ChiefScoutPageDto PageDto(ChiefScoutPage page) =>
        new(page.Id, page.Url, page.Title, page.Text, page.Sha256, page.Status,
            page.Version, page.ErrorCode, page.FetchedAt,
            (JsonSerializer.Deserialize<ScoutPageLink[]>(page.ContactLinksJson) ?? [])
            .Select(x => new ChiefScoutContactDto(x.Kind, x.Url, x.Label, page.Id,
                page.Version, page.Sha256, page.Url)).ToArray());

    private async Task ErasePagesAsync(Guid runId, CancellationToken ct)
    {
        var pages = await db.ChiefScoutPages.Where(x => x.RunId == runId).ToArrayAsync(ct);
        db.ChiefScoutPages.RemoveRange(pages);
    }

    private async Task InvalidateAsync(ChiefScoutRun run, CancellationToken ct)
    {
        await ErasePagesAsync(run.Id, ct);
        run.Status = "invalidated";
        run.ErrorCode = "authorizationOrProjectChanged";
        run.FinishedAt = clock.GetUtcNow();
        run.Version++;
    }

    internal static async Task InvalidateAccountRunsAsync(EditorialDbContext db,
        Guid workspaceId, Guid accountId, Guid? projectId, CancellationToken ct)
    {
        var runs = await db.ChiefScoutRuns.Where(x => x.WorkspaceId == workspaceId &&
            x.RequestedByAccountId == accountId && (projectId == null || x.ProjectId == projectId) &&
            x.Status != "invalidated").ToArrayAsync(ct);
        var ids = runs.Select(x => x.Id).ToArray();
        db.ChiefScoutPages.RemoveRange(await db.ChiefScoutPages.Where(x => ids.Contains(x.RunId)).ToArrayAsync(ct));
        foreach (var run in runs)
        {
            run.Status = "invalidated";
            run.ErrorCode = "authorizationOrProjectChanged";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.Version++;
        }
    }

    private async Task InvalidateWithoutAuthorityAsync(Guid runId, Guid workspaceId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await db.Workspaces.FromSqlInterpolated(
            $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
            .SingleOrDefaultAsync(ct);
        var run = await db.ChiefScoutRuns.SingleOrDefaultAsync(x => x.Id == runId, ct);
        if (run?.Status is "queued" or "fetching")
        {
            await InvalidateAsync(run, ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private void Fail(ChiefScoutRun run, string code)
    {
        run.Status = "failed";
        run.ErrorCode = code;
        run.FinishedAt = clock.GetUtcNow();
        run.Version++;
    }

    private void Audit(Guid actor, ChiefScoutRun run, string action, string correlation) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = run.WorkspaceId,
            ActorId = actor,
            Action = action,
            ResourceType = "chiefScoutRun",
            ResourceId = run.Id,
            At = clock.GetUtcNow(),
            CorrelationId = correlation
        });

    private sealed record Claim(Guid Id, Guid WorkspaceId, Guid ProjectId,
        Guid AccountId, int Attempt, string SeedUrl, string Host, int MaxPages);
    private sealed record FailedPage(string Url, string Code);
}
