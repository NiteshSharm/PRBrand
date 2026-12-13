using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

/// <summary>
/// Project research over immutable, explicitly selected accepted summaries.
/// </summary>
public sealed class ChiefResearchService(EditorialDbContext db, WorkspaceGate gate,
    IntelligenceRuntime runtime, TimeProvider clock, IProjectResearcher? researcher = null)
{
    public Task<ChiefResearchRunDto> StartAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefResearchRunRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(projectId, "projectId");
            Validation.Id(key, "Idempotency-Key");
            var question = Validation.Text(request.Question, "question", 500).Trim();
            if (question.Length < 10)
                throw EditorialException.Invalid("question needs at least ten characters.");
            if (request.TimeLimitMinutes is < 5 or > 10)
                throw EditorialException.Invalid("Choose a research time limit between five and ten minutes.");
            if (request.Sources is null || request.Sources.Length is < 1 or > 3 ||
                request.Sources.Any(x => x.Id == Guid.Empty || x.Version < 1) ||
                request.Sources.Select(x => x.Id).Distinct().Count() != request.Sources.Length)
                throw EditorialException.Invalid("Choose one to three distinct accepted project websites.");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct, execute: true);
            var sourceIds = request.Sources.Select(x => x.Id).ToArray();
            var fingerprint = Validation.Hash(JsonSerializer.Serialize(new
            {
                workspaceId,
                projectId,
                request.ExpectedProjectVersion,
                question,
                request.TimeLimitMinutes,
                sources = request.Sources.OrderBy(x => x.Id).ToArray()
            }));
            await ChiefIdempotencyLock.AcquireResearchAsync(db, actor.AccountId, key, ct);
            var prior = await db.ChiefResearchRuns.SingleOrDefaultAsync(x =>
                x.RequestedByAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != fingerprint)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different research request.");
                return await DtoAsync(prior, ct);
            }
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x =>
                (x.SubjectAccountId == actor.AccountId || x.SubjectAccountId == null) &&
                x.ResourceType == "chiefResearchRunKey" &&
                x.ResourceId == key && x.Action == "chief.research.deletedKey", ct))
                throw EditorialException.Conflict("researchDeleted",
                    "This request was deleted. Start a new research request with a new idempotency key.");
            var project = await db.ChiefProjects.SingleAsync(x =>
                x.WorkspaceId == workspaceId && x.Id == projectId, ct);
            Validation.Version(request.ExpectedProjectVersion, project.Version);
            var membershipVersion = await db.Memberships.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.AccountId == actor.AccountId)
                .Select(x => x.Version).SingleAsync(ct);
            var grantVersion = await db.ChiefProjectGrants.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor.AccountId)
                .Select(x => x.Version).SingleAsync(ct);
            if (await db.ChiefResearchRuns.AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && (x.Status == "queued" || x.Status == "running"), ct))
                throw EditorialException.Conflict("researchAlreadyRunning",
                    "Wait for the current project research run to finish before starting another.");
            var oneHourAgo = clock.GetUtcNow().AddHours(-1);
            var liveRequests = await db.ChiefResearchRuns.CountAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.RequestedAt >= oneHourAgo, ct);
            var deletedRequests = await db.AuditEvents.AsNoTracking().CountAsync(x =>
                x.WorkspaceId == workspaceId && x.ResourceType == "chiefResearchProjectUsage" &&
                x.ResourceId == projectId && x.Action == "chief.research.requestedDeleted" &&
                x.At >= oneHourAgo, ct);
            if (liveRequests + deletedRequests >= 20)
                throw new EditorialException(429, "researchRateLimited",
                    "This project has reached 20 research requests in the past hour. Try again later.");
            runtime.Require();
            var websites = await db.ChiefProjectWebsites.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && sourceIds.Contains(x.Id))
                .ToArrayAsync(ct);
            if (websites.Length != sourceIds.Length || request.Sources.Any(source =>
                !websites.Any(site => site.Id == source.Id && site.Version == source.Version &&
                    site.Status == "accepted" && runtime.ApprovedWebsite(site.Url))))
                throw EditorialException.Conflict("researchSourceChanged", "Choose current accepted project websites.");
            var run = new ChiefResearchRun
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                RequestedByAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = fingerprint,
                Question = question,
                GrantedMembershipVersion = membershipVersion,
                GrantedExecutionVersion = grantVersion,
                TimeLimitMinutes = request.TimeLimitMinutes,
                RequestedAt = clock.GetUtcNow(),
                DeadlineAt = clock.GetUtcNow().AddMinutes(request.TimeLimitMinutes)
            };
            db.ChiefResearchRuns.Add(run);
            foreach (var source in request.Sources)
            {
                var site = websites.Single(x => x.Id == source.Id);
                db.ChiefResearchRunSources.Add(new ChiefResearchRunSource
                {
                    RunId = run.Id,
                    WebsiteId = source.Id,
                    WebsiteVersion = source.Version,
                    SnapshotUrl = site.Url,
                    SnapshotTitle = site.Title,
                    SnapshotPublisher = site.Publisher,
                    SnapshotSummary = site.Summary,
                    SnapshotHash = Validation.Hash(site.Summary)
                });
            }
            Audit(actor.AccountId, run, "chief.research.requested", actor.CorrelationId);
            await db.SaveChangesAsync(ct);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefResearchRunDto[]> ListAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            var runs = await db.ChiefResearchRuns.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId)
                .OrderByDescending(x => x.RequestedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct);
            var result = new List<ChiefResearchRunDto>(runs.Length);
            foreach (var run in runs) result.Add(await DtoAsync(run, ct));
            return result.ToArray();
        }, ct);

    public Task<ChiefResearchRunDto> GetAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<bool> DeleteAsync(EditorialActor actor, Guid workspaceId, Guid projectId,
        Guid runId, int expectedVersion, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(expectedVersion, run.Version);
            await ChiefIdempotencyLock.AcquireResearchAsync(db, run.RequestedByAccountId,
                run.IdempotencyKey, ct);
            db.ChiefResearchRunSources.RemoveRange(await db.ChiefResearchRunSources
                .Where(x => x.RunId == run.Id).ToArrayAsync(ct));
            db.ChiefResearchRuns.Remove(run);
            Audit(actor.AccountId, run, "chief.research.deleted", actor.CorrelationId);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                SubjectAccountId = run.RequestedByAccountId,
                Action = "chief.research.deletedKey",
                ResourceType = "chiefResearchRunKey",
                ResourceId = run.IdempotencyKey,
                At = clock.GetUtcNow(),
                CorrelationId = actor.CorrelationId
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.research.requestedDeleted",
                ResourceType = "chiefResearchProjectUsage",
                ResourceId = projectId,
                At = run.RequestedAt,
                CorrelationId = actor.CorrelationId
            });
            return true;
        }, ct);

    public Task<ChiefResearchRunDto> ReviewAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefResearchReviewRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (run.ReviewKey == key)
            {
                if (run.ReviewAccepted != request.Accept ||
                    run.ReviewExpectedVersion != request.ExpectedVersion)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different review.");
                return await DtoAsync(run, ct);
            }
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status is not ("completed" or "partial") || run.ReviewStatus != "pending")
                throw EditorialException.Conflict("researchState", "Only a finished unreviewed run can be reviewed.");
            if (request.Accept)
            {
                var result = await DtoAsync(run, ct);
                if (!result.Findings.Any(x => x.Status == "unverified") ||
                    result.Findings.Any(x => x.Status == "invalidated"))
                    throw EditorialException.Conflict("researchSourceChanged", "A selected source changed; request a current research run.");
            }
            run.ReviewStatus = request.Accept ? "accepted" : "dismissed";
            run.ReviewAccepted = request.Accept;
            run.ReviewKey = key;
            run.ReviewExpectedVersion = request.ExpectedVersion;
            run.ReviewedByAccountId = actor.AccountId;
            run.ReviewedAt = clock.GetUtcNow();
            run.Version++;
            Audit(actor.AccountId, run, request.Accept ? "chief.research.accepted" : "chief.research.dismissed", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefResearchRunDto> RetryAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefResearchRetryRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct, execute: true);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (run.RetryKey == key)
            {
                if (run.RetryExpectedVersion != request.ExpectedVersion)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different retry.");
                return await DtoAsync(run, ct);
            }
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status != "failed" || !run.RetryAllowed || run.Attempts >= 2 || run.ReviewStatus != "pending")
                throw EditorialException.Conflict("researchNotRetryable", "Only a safely retryable failed run below its retry limit can be retried.");
            var sources = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id).ToArrayAsync(ct);
            if (!await AuthorityCurrentAsync(run, ct))
                throw EditorialException.Conflict("researchAuthorityChanged", "Project authority changed; start a new research run.");
            if (!await SourcesCurrentAsync(run, sources, ct))
                throw EditorialException.Conflict("researchSourceChanged", "Choose current accepted project websites.");
            foreach (var source in sources)
            { source.Status = "pending"; source.ErrorCode = null; }
            run.Status = "queued";
            run.ErrorCode = null;
            run.RetryAllowed = false;
            run.RetryKey = key;
            run.RetryExpectedVersion = request.ExpectedVersion;
            run.DeadlineAt = clock.GetUtcNow().AddMinutes(run.TimeLimitMinutes);
            run.FinishedAt = null;
            run.Version++;
            Audit(actor.AccountId, run, "chief.research.retry.requested", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public Task<ChiefResearchRunDto> CancelAsync(EditorialActor actor, Guid workspaceId, Guid projectId,
        Guid runId, ChiefResearchCancelRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(key, "Idempotency-Key");
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (run.CancelKey == key && run.CancelledByAccountId == actor.AccountId)
            {
                if (run.CancelExpectedVersion != request.ExpectedVersion)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different cancellation.");
                return await DtoAsync(run, ct);
            }
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status is not ("queued" or "running"))
                throw EditorialException.Conflict("researchState", "Only queued or running research can be cancelled.");
            run.Status = "cancelled";
            run.CancelKey = key;
            run.CancelledByAccountId = actor.AccountId;
            run.CancelExpectedVersion = request.ExpectedVersion;
            run.RetryAllowed = false;
            run.FinishedAt = clock.GetUtcNow();
            run.Version++;
            Audit(actor.AccountId, run, "chief.research.cancelled", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidate = await db.ChiefResearchRuns.AsNoTracking()
            .Where(x => x.Status == "queued" || (x.Status == "running" &&
                (x.DeadlineAt <= now || !db.ChiefResearchRunSources.Any(s => s.RunId == x.Id) ||
                 db.ChiefResearchRunSources.Any(s => s.RunId == x.Id && s.SnapshotHash == null))))
            .OrderBy(x => x.RequestedAt).Select(x => new { x.Id, x.WorkspaceId, x.ProjectId, x.RequestedByAccountId })
            .FirstOrDefaultAsync(ct);
        if (candidate is null) return false;
        ResearchClaim? claim;
        try
        {
            claim = await gate.RunAsync(candidate.RequestedByAccountId, candidate.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                        candidate.ProjectId, true, ct, execute: true);
                    var run = await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == candidate.Id, ct);
                    if (run is null || run.Status is not ("queued" or "running")) return null;
                    if (run.Status == "running")
                    {
                        var legacySources = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id).ToArrayAsync(ct);
                        if (legacySources.Length == 0 || legacySources.Any(x => x.SnapshotHash is null))
                        {
                            Invalidate(run, legacySources, "researchSnapshotMissing");
                            return null;
                        }
                        if (clock.GetUtcNow() < run.DeadlineAt) return null;
                        Fail(run, "researchOutcomeUncertain", false);
                        return null;
                    }
                    var sources = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id)
                        .OrderBy(x => x.WebsiteId).ToArrayAsync(ct);
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        Invalidate(run, sources, "authorizationOrProjectChanged");
                        return null;
                    }
                    if (!await SourcesCurrentAsync(run, sources, ct))
                    {
                        Invalidate(run, sources, "researchSourceChanged");
                        return null;
                    }
                    if (clock.GetUtcNow() >= run.DeadlineAt)
                    {
                        run.Attempts++;
                        Fail(run, "researchDeadlineExceeded", true);
                        return null;
                    }
                    run.Status = "running";
                    run.StartedAt = clock.GetUtcNow();
                    run.Attempts++;
                    run.Version++;
                    return new ResearchClaim(run.Id, run.Version, run.Attempts, run.DeadlineAt,
                        new ProjectResearchInput(run.Question, sources.Select(ToInput).ToArray()));
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutContentAsync(candidate.Id, candidate.WorkspaceId, ct);
            return true;
        }
        if (claim is null)
            return await db.ChiefResearchRuns.AsNoTracking().AnyAsync(x => x.Id == candidate.Id, ct);

        ProjectResearchResult? result = null;
        string? failure = null;
        var retryable = false;
        try
        {
            if (researcher is null) throw new ProviderFailureException("researchNotConfigured");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var remaining = claim.DeadlineAt - clock.GetUtcNow();
            if (remaining <= TimeSpan.Zero) throw new ProviderFailureException("researchDeadlineExceeded");
            timeout.CancelAfter(remaining);
            result = await researcher.ResearchAsync(claim.Input, timeout.Token);
            ResearchOutputValidation.Result(claim.Input, result);
            if (result.Citations.Length == 0) { result = null; failure = "researchNoSupportedClaims"; }
        }
        catch (ProviderFailureException e) { failure = e.Code; retryable = e.Retryable && !e.OutcomeUncertain; }
        catch (ProviderOutputException) { failure = "researchInvalidOutput"; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { failure = "researchOutcomeUncertain"; }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
        { failure = "researchProviderFailed"; }

        try
        {
            await gate.RunAsync(candidate.RequestedByAccountId, candidate.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                        candidate.ProjectId, true, ct, execute: true);
                    var run = await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == claim.Id, ct);
                    if (run is null || run.Status != "running" || run.Version != claim.Version || run.Attempts != claim.Attempt)
                        return false;
                    var sources = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id)
                        .OrderBy(x => x.WebsiteId).ToArrayAsync(ct);
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        Invalidate(run, sources, "authorizationOrProjectChanged");
                        return true;
                    }
                    if (!await SourcesCurrentAsync(run, sources, ct))
                    {
                        Invalidate(run, sources, "researchSourceChanged");
                        return true;
                    }
                    if (clock.GetUtcNow() >= run.DeadlineAt)
                        Fail(run, "researchOutcomeUncertain", false);
                    else if (failure is not null || result is null)
                        Fail(run, failure ?? "researchProviderFailed", retryable);
                    else
                    {
                        ResearchOutputValidation.Result(new ProjectResearchInput(run.Question, sources.Select(ToInput).ToArray()), result);
                        var citations = result.Citations.Select(x => new ChiefResearchCitationDto(
                            x.Claim, x.SourceId, x.SourceVersion, x.Quote)).ToArray();
                        var contentHash = Validation.Hash(JsonSerializer.Serialize(new
                        { result.Answer, Citations = citations, result.Gaps, result.Provider, result.Model, result.PromptVersion }));
                        var artifact = new ChiefResearchArtifactDto(Guid.NewGuid(), run.Attempts, result.Answer,
                            citations, result.Gaps, result.Provider, result.Model, result.PromptVersion,
                            contentHash, clock.GetUtcNow());
                        run.ArtifactJson = JsonSerializer.Serialize(artifact);
                        foreach (var source in sources)
                        {
                            var citation = citations.FirstOrDefault(x => x.SourceId == source.WebsiteId);
                            source.Status = citation is null ? "unknown" : "unverified";
                            source.Claim = citation?.Claim ?? "";
                            source.SupportingText = citation?.Quote ?? "";
                            source.ErrorCode = citation is null ? "insufficientEvidence" : null;
                        }
                        run.Status = result.Gaps.Length > 0 || sources.Any(x => x.Status == "unknown") ? "partial" : "completed";
                        run.FinishedAt = clock.GetUtcNow();
                        run.Version++;
                    }
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutContentAsync(candidate.Id, candidate.WorkspaceId, ct);
        }
        return true;
    }

    private sealed record ResearchClaim(Guid Id, int Version, int Attempt, DateTimeOffset DeadlineAt,
        ProjectResearchInput Input);

    private static ProjectResearchSource ToInput(ChiefResearchRunSource s) =>
        new(s.WebsiteId, s.WebsiteVersion, s.SnapshotUrl!, s.SnapshotTitle!, s.SnapshotPublisher!,
            s.SnapshotSummary!, s.SnapshotHash!);

    private async Task<bool> AuthorityCurrentAsync(ChiefResearchRun run, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return run.GrantedMembershipVersion is not null && run.GrantedExecutionVersion is not null &&
        await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.Id == run.ProjectId && x.Status == "active", ct) &&
        await db.Memberships.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.AccountId == run.RequestedByAccountId && x.Active && x.Version == run.GrantedMembershipVersion, ct) &&
        await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.ProjectId == run.ProjectId && x.AccountId == run.RequestedByAccountId &&
            x.Version == run.GrantedExecutionVersion && !x.Revoked && x.CanRead && x.CanManage && x.CanExecute &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct);
    }

    private async Task<bool> SourcesCurrentAsync(ChiefResearchRun run, ChiefResearchRunSource[] sources, CancellationToken ct)
    {
        if (sources.Length is < 1 or > 3 || sources.Any(s => s.SnapshotUrl is null || s.SnapshotTitle is null ||
            s.SnapshotPublisher is null || s.SnapshotSummary is null || s.SnapshotHash is null ||
            !Validation.ValidUtf16(s.SnapshotSummary) || Validation.Hash(s.SnapshotSummary) != s.SnapshotHash))
            return false;
        var ids = sources.Select(x => x.WebsiteId).ToArray();
        var sites = await db.ChiefProjectWebsites.AsNoTracking().Where(x => x.WorkspaceId == run.WorkspaceId &&
            x.ProjectId == run.ProjectId && ids.Contains(x.Id)).ToArrayAsync(ct);
        return sources.All(s => sites.Any(w => w.Id == s.WebsiteId && w.Status == "accepted" &&
            w.Version == s.WebsiteVersion && w.Url == s.SnapshotUrl && w.Title == s.SnapshotTitle &&
            w.Publisher == s.SnapshotPublisher && Validation.Hash(w.Summary) == s.SnapshotHash && runtime.ApprovedWebsite(w.Url)));
    }

    private void Fail(ChiefResearchRun run, string code, bool retryable)
    {
        run.Status = "failed";
        run.ErrorCode = code.Length <= 80 ? code : "researchProviderFailed";
        run.RetryAllowed = retryable;
        run.FinishedAt = clock.GetUtcNow();
        run.Version++;
    }

    internal static void Invalidate(ChiefResearchRun run, IEnumerable<ChiefResearchRunSource> sources, string code)
    {
        if (run.Status != "cancelled") run.Status = "invalidated";
        run.ReviewStatus = "pending";
        run.ErrorCode = code;
        run.RetryAllowed = false;
        run.ArtifactJson = null;
        run.Version++;
        foreach (var source in sources)
        {
            source.Status = "invalidated";
            source.Claim = "";
            source.SupportingText = "";
            source.ErrorCode = code;
            source.SnapshotUrl = source.SnapshotTitle = source.SnapshotPublisher = source.SnapshotSummary = source.SnapshotHash = null;
        }
    }

    internal static async Task InvalidateAccountRunsAsync(EditorialDbContext db, Guid workspaceId,
        Guid accountId, Guid? projectId, CancellationToken ct)
    {
        await ChiefDiscoveryService.InvalidateAccountRunsAsync(db, workspaceId, accountId, projectId, ct);
        await ChiefScoutService.InvalidateAccountRunsAsync(db, workspaceId, accountId, projectId, ct);
        var runs = await db.ChiefResearchRuns.Where(x => x.WorkspaceId == workspaceId &&
            x.RequestedByAccountId == accountId && (projectId == null || x.ProjectId == projectId) &&
            x.Status != "invalidated").ToArrayAsync(ct);
        var ids = runs.Select(x => x.Id).ToArray();
        var sources = await db.ChiefResearchRunSources.Where(x => ids.Contains(x.RunId)).ToArrayAsync(ct);
        foreach (var run in runs)
            Invalidate(run, sources.Where(x => x.RunId == run.Id), "authorizationOrProjectChanged");
    }

    private async Task InvalidateWithoutContentAsync(Guid runId, Guid workspaceId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await db.Workspaces.FromSqlInterpolated(
            $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}").SingleOrDefaultAsync(ct);
        var run = await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == runId, ct);
        if (run is null || run.Status is not ("queued" or "running")) return;
        Invalidate(run, await db.ChiefResearchRunSources.Where(x => x.RunId == runId).ToArrayAsync(ct),
            "authorizationOrProjectChanged");
        run.FinishedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<ChiefResearchRun> FindAsync(Guid workspaceId, Guid projectId,
        Guid runId, CancellationToken ct) =>
        await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == runId &&
            x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct)
        ?? throw EditorialException.Missing();

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool manage, CancellationToken ct, bool execute = false)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.Id == projectId &&
            x.WorkspaceId == workspaceId && x.Status == "active", ct)) throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.ProjectId == projectId && x.AccountId == actor && x.CanRead &&
            (!manage || x.CanManage) && (!execute || x.CanExecute) &&
            !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > now), ct))
            throw EditorialException.Missing();
    }

    private async Task<ChiefResearchRunDto> DtoAsync(ChiefResearchRun run, CancellationToken ct)
    {
        var sourceRows = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id)
            .OrderBy(x => x.WebsiteId).ToArrayAsync(ct);
        var sourceIds = sourceRows.Select(x => x.WebsiteId).ToArray();
        var websites = await db.ChiefProjectWebsites.AsNoTracking().Where(x =>
            x.WorkspaceId == run.WorkspaceId && x.ProjectId == run.ProjectId && sourceIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var findings = sourceRows.Select(source =>
        {
            websites.TryGetValue(source.WebsiteId, out var website);
            var current = run.Status != "invalidated" && website is not null &&
                website.Status == "accepted" && website.Version == source.WebsiteVersion &&
                runtime.ApprovedWebsite(website.Url) && (source.SnapshotHash is null ||
                    (source.SnapshotSummary is not null && source.SnapshotHash == Validation.Hash(source.SnapshotSummary) &&
                     source.SnapshotHash == Validation.Hash(website.Summary) &&
                     source.SnapshotUrl == website.Url && source.SnapshotTitle == website.Title &&
                     source.SnapshotPublisher == website.Publisher));
            return new ChiefResearchFindingDto(source.WebsiteId, source.WebsiteVersion,
                current ? website!.Url : "", current ? website!.Title : "",
                current ? website!.Publisher : "", current ? source.Claim : "",
                current ? source.SupportingText : "", current ? source.Status : "invalidated",
                current ? source.ErrorCode : "researchSourceChanged");
        }).ToArray();
        var stale = findings.Any(x => x.Status == "invalidated");
        return new(run.Id, run.WorkspaceId, run.ProjectId, run.Question,
            run.TimeLimitMinutes, run.DeadlineAt,
            run.Status == "cancelled" ? "cancelled" : stale ? "invalidated" : run.Status, run.Version, run.Attempts,
            stale ? "pending" : run.ReviewStatus, findings, run.RequestedAt, run.StartedAt,
            run.FinishedAt, stale ? null : run.ReviewedAt,
            stale ? "researchSourceChanged" : run.ErrorCode,
            stale || run.Status is "invalidated" or "cancelled" || run.ArtifactJson is null
                ? null : JsonSerializer.Deserialize<ChiefResearchArtifactDto>(run.ArtifactJson));
    }

    private void Audit(Guid actor, ChiefResearchRun run, string action, string correlation) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = run.WorkspaceId,
            ActorId = actor,
            Action = action,
            ResourceType = "chiefResearchRun",
            ResourceId = run.Id,
            At = clock.GetUtcNow(),
            CorrelationId = correlation
        });
}
