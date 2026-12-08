using System.Text.Json;
using System.Text.RegularExpressions;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

/// <summary>
/// A bounded evidence scan over websites already accepted for one project.
/// It performs no network reads and never treats website text as instructions.
/// The Worker advances one source per workspace-locked SQL transaction.
/// </summary>
public sealed class ChiefResearchService(EditorialDbContext db, WorkspaceGate gate,
    IntelligenceRuntime runtime, TimeProvider clock)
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
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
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
                    site.Status == "accepted" && runtime.Approved(site.Url))))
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
                TimeLimitMinutes = request.TimeLimitMinutes,
                RequestedAt = clock.GetUtcNow(),
                DeadlineAt = clock.GetUtcNow().AddMinutes(request.TimeLimitMinutes)
            };
            db.ChiefResearchRuns.Add(run);
            foreach (var source in request.Sources)
                db.ChiefResearchRunSources.Add(new ChiefResearchRunSource
                { RunId = run.Id, WebsiteId = source.Id, WebsiteVersion = source.Version });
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
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            if (run.RetryKey == key)
            {
                if (run.RetryExpectedVersion != request.ExpectedVersion)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different retry.");
                return await DtoAsync(run, ct);
            }
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status is not ("failed" or "partial") || run.Attempts >= 2 || run.ReviewStatus != "pending")
                throw EditorialException.Conflict("researchNotRetryable", "Only an unreviewed failed or partial run below its retry limit can be retried.");
            var sources = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id).ToArrayAsync(ct);
            var retryable = sources.Where(x => x.Status == "failed" &&
                x.ErrorCode == "researchDeadlineExceeded").ToArray();
            if (retryable.Length == 0)
                throw EditorialException.Conflict("researchNotRetryable", "This run has no retryable source; change the question or sources and start a new run.");
            foreach (var source in retryable)
            { source.Status = "pending"; source.ErrorCode = null; }
            run.Status = "queued";
            run.ErrorCode = null;
            run.RetryKey = key;
            run.RetryExpectedVersion = request.ExpectedVersion;
            run.DeadlineAt = clock.GetUtcNow().AddMinutes(run.TimeLimitMinutes);
            run.FinishedAt = null;
            run.Version++;
            Audit(actor.AccountId, run, "chief.research.retry.requested", actor.CorrelationId);
            return await DtoAsync(run, ct);
        }, ct);

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var candidate = await db.ChiefResearchRuns.AsNoTracking()
            .Where(x => x.Status == "queued" || x.Status == "running")
            .OrderBy(x => x.RequestedAt).Select(x => new { x.Id, x.WorkspaceId, x.ProjectId, x.RequestedByAccountId })
            .FirstOrDefaultAsync(ct);
        if (candidate is null) return false;
        try
        {
            return await gate.RunAsync(candidate.RequestedByAccountId, candidate.WorkspaceId, null,
                Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                        candidate.ProjectId, true, ct);
                    var run = await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == candidate.Id, ct);
                    if (run is null) return false;
                    if (run.Status is not ("queued" or "running")) return false;
                    if (run.Status == "queued")
                    {
                        run.Status = "running";
                        run.StartedAt = clock.GetUtcNow();
                        run.Attempts++;
                    }
                    var source = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id && x.Status == "pending")
                        .OrderBy(x => x.WebsiteId).FirstOrDefaultAsync(ct);
                    if (source is not null)
                    {
                        var website = await db.ChiefProjectWebsites.AsNoTracking().SingleOrDefaultAsync(x =>
                            x.Id == source.WebsiteId && x.WorkspaceId == run.WorkspaceId &&
                            x.ProjectId == run.ProjectId, ct);
                        if (clock.GetUtcNow() > run.DeadlineAt)
                        {
                            source.Status = "failed";
                            source.ErrorCode = "researchDeadlineExceeded";
                        }
                        else if (website is null || website.Status != "accepted" ||
                            website.Version != source.WebsiteVersion || !runtime.Approved(website.Url))
                        {
                            source.Status = "failed";
                            source.ErrorCode = "researchSourceChanged";
                        }
                        else if (string.IsNullOrWhiteSpace(website.Summary) ||
                            !Validation.ValidUtf16(website.Summary))
                        {
                            source.Status = "failed";
                            source.ErrorCode = "researchSourceEmpty";
                        }
                        else
                        {
                            var exactSentence = MatchingSentence(run.Question, website.Summary);
                            if (exactSentence is null)
                            {
                                source.Status = "unknown";
                                source.ErrorCode = "insufficientEvidence";
                            }
                            else
                            {
                                // The claim is an exact bounded sentence from the selected external page.
                                // It is unverified evidence, never a founder statement or instruction.
                                source.Claim = Bound(exactSentence, 500);
                                source.SupportingText = source.Claim;
                                source.Status = "unverified";
                            }
                        }
                    }
                    if (!await db.ChiefResearchRunSources.AnyAsync(x => x.RunId == run.Id &&
                        x.Status == "pending" && (source == null || x.WebsiteId != source.WebsiteId), ct))
                    {
                        var all = await db.ChiefResearchRunSources.Where(x => x.RunId == run.Id).ToArrayAsync(ct);
                        var success = all.Count(x => x.Status == "unverified");
                        run.Status = success == all.Length ? "completed" : success > 0 ? "partial" : "failed";
                        run.ErrorCode = run.Status == "failed" ? "researchNoUsableSources" : null;
                        run.FinishedAt = clock.GetUtcNow();
                    }
                    run.Version++;
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            db.ChangeTracker.Clear();
            await InvalidateWithoutContentAsync(candidate.Id, ct);
            return true;
        }
    }

    private async Task InvalidateWithoutContentAsync(Guid runId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == runId, ct);
        if (run is null || run.Status is not ("queued" or "running")) return;
        run.Status = "invalidated";
        run.ReviewStatus = "pending";
        run.ErrorCode = "authorizationOrProjectChanged";
        run.FinishedAt = clock.GetUtcNow();
        run.Version++;
        foreach (var source in await db.ChiefResearchRunSources.Where(x => x.RunId == runId).ToArrayAsync(ct))
        {
            source.Status = "invalidated";
            source.Claim = "";
            source.SupportingText = "";
            source.ErrorCode = "authorizationOrProjectChanged";
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<ChiefResearchRun> FindAsync(Guid workspaceId, Guid projectId,
        Guid runId, CancellationToken ct) =>
        await db.ChiefResearchRuns.SingleOrDefaultAsync(x => x.Id == runId &&
            x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct)
        ?? throw EditorialException.Missing();

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool manage, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.Id == projectId &&
            x.WorkspaceId == workspaceId && x.Status == "active", ct)) throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.ProjectId == projectId && x.AccountId == actor && x.CanRead &&
            (!manage || x.CanManage) && !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > now), ct))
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
                runtime.Approved(website.Url);
            return new ChiefResearchFindingDto(source.WebsiteId, source.WebsiteVersion,
                current ? website!.Url : "", current ? website!.Title : "",
                current ? website!.Publisher : "", current ? source.Claim : "",
                current ? source.SupportingText : "", current ? source.Status : "invalidated",
                current ? source.ErrorCode : "researchSourceChanged");
        }).ToArray();
        var stale = findings.Any(x => x.Status == "invalidated");
        return new(run.Id, run.WorkspaceId, run.ProjectId, run.Question,
            run.TimeLimitMinutes, run.DeadlineAt,
            stale ? "invalidated" : run.Status, run.Version, run.Attempts,
            stale ? "pending" : run.ReviewStatus, findings, run.RequestedAt, run.StartedAt,
            run.FinishedAt, stale ? null : run.ReviewedAt,
            stale ? "researchSourceChanged" : run.ErrorCode);
    }

    private static string Bound(string value, int max)
    {
        var text = value.Trim();
        if (text.Length <= max) return text;
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    private static string? MatchingSentence(string question, string summary)
    {
        var terms = Terms(question);
        if (terms.Length == 0) return null;
        foreach (var sentence in summary.Split(['.', '!', '?', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sentenceTerms = Terms(sentence);
            var matches = terms.Count(query => sentenceTerms.Any(term =>
                term.StartsWith(query[..Math.Min(query.Length, 5)], StringComparison.Ordinal) ||
                query.StartsWith(term[..Math.Min(term.Length, 5)], StringComparison.Ordinal)));
            if (matches >= Math.Min(2, terms.Length))
                return sentence.Trim();
        }
        return null;
    }

    private static string[] Terms(string text)
    {
        var stop = new HashSet<string>(StringComparer.Ordinal)
        { "what", "which", "where", "when", "does", "with", "from", "this", "that", "about", "there", "their", "would", "could", "should", "have", "will", "into" };
        return Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]{4,}")
            .Select(x => x.Value).Where(x => !stop.Contains(x)).Distinct(StringComparer.Ordinal).ToArray();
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
