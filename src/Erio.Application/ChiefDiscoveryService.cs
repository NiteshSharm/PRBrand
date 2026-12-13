using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefDiscoveryService(EditorialDbContext db, WorkspaceGate gate,
    IntelligenceRuntime runtime, IPublicDiscovery provider, TimeProvider clock,
    IPublicFundingPdfReader? fundingPdf = null)
{
    public Task<ChiefDiscoveryRunDto> StartAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefDiscoveryRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            Validation.Id(projectId, "projectId");
            Validation.Id(key, "Idempotency-Key");
            var query = Validation.Text(request.Query, "query", 300).Trim();
            if (query.Length < 10 || request.MaxCandidates is < 1 or > 5 || !request.SearchConsent)
                throw EditorialException.Invalid("Enter a specific query, choose one to five candidates, and consent to public search.");
            var selection = request.Funding;
            var facts = selection is null ? "" : Validation.Text(selection.PublicProjectFacts ?? "",
                "publicProjectFacts", 450, required: false).Trim();
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var fingerprint = Validation.Hash(selection is null ? JsonSerializer.Serialize(new
            { workspaceId, projectId, request.ExpectedProjectVersion, query, request.MaxCandidates })
                : JsonSerializer.Serialize(new
                {
                    workspaceId,
                    projectId,
                    request.ExpectedProjectVersion,
                    selection.SourceRunId,
                    selection.ExpectedSourceRunVersion,
                    selection.Url,
                    facts
                }));
            await ChiefIdempotencyLock.AcquireDiscoveryAsync(db, actor.AccountId, key, ct);
            var prior = await db.ChiefDiscoveryRuns.SingleOrDefaultAsync(x =>
                x.RequestedByAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != fingerprint)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different search.");
                return await ReadDtoAsync(prior, ct);
            }
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x =>
                (x.SubjectAccountId == actor.AccountId || x.SubjectAccountId == null) &&
                x.ResourceType == "chiefDiscoveryRunKey" && x.ResourceId == key &&
                x.Action == "chief.discovery.deletedKey", ct))
                throw EditorialException.Conflict("discoveryDeleted",
                    "This search was deleted. Start a new search with a new request key.");
            var project = await db.ChiefProjects.SingleAsync(x =>
                x.WorkspaceId == workspaceId && x.Id == projectId, ct);
            Validation.Version(request.ExpectedProjectVersion, project.Version);
            if (await db.ChiefDiscoveryRuns.AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && (x.Status == "queued" || x.Status == "running"), ct))
                throw EditorialException.Conflict("discoveryAlreadyRunning", "Wait for the current search to finish.");
            var oneHourAgo = clock.GetUtcNow().AddHours(-1);
            var liveRequests = await db.ChiefDiscoveryRuns.CountAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.RequestedAt >= oneHourAgo, ct);
            var deletedRequests = await db.AuditEvents.AsNoTracking().CountAsync(x =>
                x.WorkspaceId == workspaceId && x.ResourceType == "chiefDiscoveryProjectUsage" &&
                x.ResourceId == projectId && x.Action == "chief.discovery.requestedDeleted" &&
                x.At >= oneHourAgo, ct);
            if (liveRequests + deletedRequests >= 10)
                throw new EditorialException(429, "discoveryRateLimited", "This project has reached ten searches this hour.");
            var memberVersion = await db.Memberships.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.AccountId == actor.AccountId).Select(x => x.Version).SingleAsync(ct);
            var grantVersion = await db.ChiefProjectGrants.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor.AccountId)
                .Select(x => x.Version).SingleAsync(ct);
            FundingResearchInput? funding = null;
            if (selection is not null)
            {
                var source = await FindAsync(workspaceId, projectId, selection.SourceRunId, ct);
                if (source.Status != "completed" || source.FundingSourceRunId is not null ||
                    !await RequesterAuthorityCurrentAsync(source, ct))
                    throw EditorialException.Conflict("fundingSourceUnavailable", "Refresh research options and choose a saved result.");
                Validation.Version(selection.ExpectedSourceRunVersion, source.Version);
                var selected = ReadCandidates(source).SingleOrDefault(x =>
                    string.Equals(x.Url, selection.Url, StringComparison.Ordinal));
                if (selected is null)
                    throw EditorialException.Invalid("Choose a saved option from this search.");
                funding = new(selected.Title, selected.Url, facts);
            }
            var run = new ChiefDiscoveryRun
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                RequestedByAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = fingerprint,
                Query = funding is null ? query : "Financing diligence",
                MaxCandidates = funding is null ? request.MaxCandidates : 1,
                FundingSourceRunId = selection?.SourceRunId,
                FundingSourceVersion = selection?.ExpectedSourceRunVersion,
                FundingInputJson = funding is null ? null : JsonSerializer.Serialize(funding),
                MembershipVersion = memberVersion,
                GrantVersion = grantVersion,
                RequestedAt = clock.GetUtcNow()
            };
            db.ChiefDiscoveryRuns.Add(run);
            Audit(actor.AccountId, run, "chief.discovery.requested", actor.CorrelationId);
            return Dto(run);
        }, ct);

    public Task<ChiefDiscoveryRunDto[]> ListAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            var runs = await db.ChiefDiscoveryRuns.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId)
                .OrderByDescending(x => x.RequestedAt).Take(10).ToArrayAsync(ct);
            var results = new List<ChiefDiscoveryRunDto>(runs.Length);
            foreach (var run in runs)
                results.Add(await ReadDtoAsync(run, ct));
            return results.ToArray();
        }, ct);

    public Task<ChiefDiscoveryRunDto> GetAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            return await ReadDtoAsync(await FindAsync(workspaceId, projectId, runId, ct), ct);
        }, ct);

    public Task<ChiefFundingReadinessDto> FundingReadinessAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, false, ct);
            var runs = await db.ChiefDiscoveryRuns.AsNoTracking().Where(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.FundingSourceRunId != null && x.Status == "completed")
                .OrderByDescending(x => x.FinishedAt).Take(10).ToArrayAsync(ct);
            FundingChecklistSnapshot? checklist = null;
            foreach (var run in runs)
            {
                if (ReadFundingResult(run)?.Checklist is not { } found || !await AuthorityCurrentAsync(run, ct))
                    continue;
                checklist = found;
                break;
            }
            return new ChiefFundingReadinessDto(
                await ChiefFundingChecklist.CompareAsync(db, workspaceId, projectId, checklist, ct),
                ChiefFundingChecklist.InvestorRoutes());
        }, ct);

    public Task<bool> DeleteAsync(EditorialActor actor, Guid workspaceId, Guid projectId,
        Guid runId, int expectedVersion, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(expectedVersion, run.Version);
            await ChiefIdempotencyLock.AcquireDiscoveryAsync(db, run.RequestedByAccountId,
                run.IdempotencyKey, ct);
            var dependentRuns = await db.ChiefDiscoveryRuns.Where(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.FundingSourceRunId == run.Id && x.Status != "invalidated")
                .ToArrayAsync(ct);
            foreach (var dependent in dependentRuns) Invalidate(dependent);
            db.ChiefDiscoveryRuns.Remove(run);
            Audit(actor.AccountId, run, "chief.discovery.deleted", actor.CorrelationId);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                SubjectAccountId = run.RequestedByAccountId,
                Action = "chief.discovery.deletedKey",
                ResourceType = "chiefDiscoveryRunKey",
                ResourceId = run.IdempotencyKey,
                At = clock.GetUtcNow(),
                CorrelationId = actor.CorrelationId
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.discovery.requestedDeleted",
                ResourceType = "chiefDiscoveryProjectUsage",
                ResourceId = projectId,
                At = run.RequestedAt,
                CorrelationId = actor.CorrelationId
            });
            return true;
        }, ct);

    public Task<ChiefDiscoveryRunDto> CancelAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefDiscoveryVersionRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status is not ("queued" or "running"))
                throw EditorialException.Conflict("discoveryNotRunning", "This search has already finished.");
            run.Status = "cancelled";
            run.CandidatesJson = "[]";
            run.FinishedAt = clock.GetUtcNow();
            run.Version++;
            Audit(actor.AccountId, run, "chief.discovery.cancelled", actor.CorrelationId);
            return await ReadDtoAsync(run, ct);
        }, ct);

    public Task<ChiefDiscoveryRunDto> RetryAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid runId, ChiefDiscoveryVersionRequest request, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireProjectAsync(actor.AccountId, workspaceId, projectId, true, ct);
            var run = await FindAsync(workspaceId, projectId, runId, ct);
            Validation.Version(request.ExpectedVersion, run.Version);
            if (run.Status != "failed" || run.Attempts >= 2 || !await AuthorityCurrentAsync(run, ct))
                throw EditorialException.Conflict("discoveryRetryUnavailable", "Start a new search with current access.");
            run.Status = "queued";
            run.ErrorCode = null;
            run.FinishedAt = null;
            run.Version++;
            Audit(actor.AccountId, run, "chief.discovery.retried", actor.CorrelationId);
            return Dto(run);
        }, ct);

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var old = clock.GetUtcNow().AddMinutes(-2);
        var candidate = await db.ChiefDiscoveryRuns.AsNoTracking()
            .Where(x => x.Status == "queued" || (x.Status == "running" && x.StartedAt < old))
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
                    await RequireProjectAsync(candidate.RequestedByAccountId,
                        candidate.WorkspaceId, candidate.ProjectId, true, ct);
                    var run = await FindAsync(candidate.WorkspaceId, candidate.ProjectId, candidate.Id, ct);
                    if (run.Status == "running")
                    {
                        if (run.StartedAt < old)
                            Fail(run, "discoveryOutcomeUncertain");
                        return null;
                    }
                    if (run.Status != "queued") return null;
                    if (!await AuthorityCurrentAsync(run, ct))
                    {
                        Invalidate(run);
                        return null;
                    }
                    run.Status = "running";
                    run.StartedAt = clock.GetUtcNow();
                    run.Attempts++;
                    run.Version++;
                    return new Claim(run.Version, run.Attempts, run.Query, run.MaxCandidates, FundingInput(run));
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        {
            await InvalidateWithoutAuthorityAsync(candidate.Id, candidate.WorkspaceId, ct);
            return true;
        }
        if (claim is null) return true;
        PublicDiscoveryCandidate[]? hits = null;
        FundingResearchFinding[]? findings = null;
        var checklistTask = fundingPdf is not null && claim.Funding is { } selectedFunding &&
            ChiefFundingChecklist.AppliesTo(selectedFunding)
            ? ChiefFundingChecklist.ReadAsync(fundingPdf, clock, ct)
            : Task.FromResult<FundingChecklistSnapshot?>(null);
        string? failure = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            if (claim.Funding is { } funding)
            {
                findings = await provider.AssessFundingAsync(funding, timeout.Token);
                if (findings is null || findings.Length > 20)
                    throw new ProviderOutputException("discoveryInvalidOutput");
                findings = findings.Where(x => ValidFinding(x, funding))
                    .DistinctBy(x => (x.Section, x.Text)).GroupBy(x => x.Section)
                    .SelectMany(group => group.Take(4)).ToArray();
                if (findings.Length == 0) failure = "fundingNoCitedFindings";
            }
            else
            {
                hits = await provider.SearchAsync(claim.Query, claim.MaxCandidates, timeout.Token);
                if (hits is null || hits.Length > claim.MaxCandidates)
                    throw new ProviderOutputException("discoveryInvalidOutput");
                hits = hits.Where(x => ValidCandidate(x)).DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase).ToArray();
                if (hits.Length == 0) failure = "discoveryNoUsableCandidates";
            }
        }
        catch (ProviderFailureException e) { failure = e.Code; }
        catch (ProviderOutputException e) { failure = e.Code; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { failure = "discoveryTimedOut"; }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
        { failure = "discoveryProviderFailed"; }
        var checklist = await checklistTask;
        try
        {
            await gate.RunAsync(candidate.RequestedByAccountId, candidate.WorkspaceId,
                null, Capability.Scope, async _ =>
                {
                    await RequireProjectAsync(candidate.RequestedByAccountId,
                        candidate.WorkspaceId, candidate.ProjectId, true, ct);
                    var run = await FindAsync(candidate.WorkspaceId, candidate.ProjectId, candidate.Id, ct);
                    if (run.Status != "running" || run.Version != claim.Version || run.Attempts != claim.Attempt)
                        return false;
                    if (!await AuthorityCurrentAsync(run, ct)) Invalidate(run);
                    else if (failure is not null && checklist is null) Fail(run, failure);
                    else
                    {
                        if (hits is not null)
                            run.CandidatesJson = JsonSerializer.Serialize(hits.Select(x =>
                                new StoredCandidate(x.Url, x.Title, clock.GetUtcNow(),
                                    x.ResearchNote is { Length: > 0 and <= 400 } note &&
                                    Validation.ValidUtf16(note) && !note.Any(char.IsControl) ? note : null)).ToArray());
                        if (claim.Funding is not null)
                        {
                            run.FundingFindingsJson = JsonSerializer.Serialize(new FundingResult(findings ?? [], checklist));
                            run.ErrorCode = failure;
                        }
                        run.Status = "completed";
                        run.FinishedAt = clock.GetUtcNow();
                        run.Version++;
                    }
                    return true;
                }, ct);
        }
        catch (EditorialException e) when (e.Status is 403 or 404)
        { await InvalidateWithoutAuthorityAsync(candidate.Id, candidate.WorkspaceId, ct); }
        return true;
    }

    private static bool ValidCandidate(PublicDiscoveryCandidate hit, bool allowPdfPageReference = false)
    {
        if (hit is null || hit.Url is null || hit.Title is null ||
            hit.Url.Length > 2000 || hit.Title.Length is < 1 or > 200 ||
            !Validation.ValidUtf16(hit.Url) || !Validation.ValidUtf16(hit.Title) ||
            !Uri.TryCreate(hit.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            (uri.Fragment.Length != 0 && !(allowPdfPageReference && IsPdfPageReference(uri))) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            Uri.CheckHostName(uri.Host) != UriHostNameType.Dns || !uri.Host.Contains('.') ||
            IntelligenceRuntime.HasCredentials(uri)) return false;
        return true;
    }

    private static bool IsPdfPageReference(Uri uri) =>
        uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) &&
        uri.Fragment.StartsWith("#page=", StringComparison.OrdinalIgnoreCase) &&
        uri.Fragment.Length is >= 7 and <= 12 && uri.Fragment[6..].All(char.IsAsciiDigit);

    private static bool ValidFinding(FundingResearchFinding finding, FundingResearchInput input)
    {
        if (finding is null || !FundingResearchSections.IsKnown(finding.Section) ||
            finding.Text is not { Length: >= 12 and <= 400 } ||
            !Validation.ValidUtf16(finding.Text) || finding.Text.Any(char.IsControl) ||
            !ValidCandidate(new(finding.SourceUrl, finding.SourceTitle), allowPdfPageReference: true) ||
            finding.SourceTitle.Any(char.IsControl)) return false;
        var sourceHost = new Uri(finding.SourceUrl).IdnHost;
        var targetHost = new Uri(input.OptionUrl).IdnHost;
        if (FundingResearchSections.IsTargetEvidence(finding.Section))
            return SamePublicHost(sourceHost, targetHost);
        return !SamePublicHost(sourceHost, targetHost);
    }

    private static bool SamePublicHost(string first, string second) =>
        string.Equals(WithoutWww(first), WithoutWww(second), StringComparison.OrdinalIgnoreCase);

    private static string WithoutWww(string host) =>
        host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    private async Task<bool> AuthorityCurrentAsync(ChiefDiscoveryRun run, CancellationToken ct)
    {
        if (!await RequesterAuthorityCurrentAsync(run, ct)) return false;
        if (run.FundingSourceRunId is not { } sourceId) return true;
        var source = await db.ChiefDiscoveryRuns.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == sourceId && x.WorkspaceId == run.WorkspaceId && x.ProjectId == run.ProjectId &&
            x.Status == "completed" && x.Version == run.FundingSourceVersion, ct);
        return run.FundingInputJson is not null && source is not null && await RequesterAuthorityCurrentAsync(source, ct);
    }

    private async Task<bool> RequesterAuthorityCurrentAsync(ChiefDiscoveryRun run, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.Id == run.ProjectId && x.Status == "active", ct) &&
            await db.Memberships.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
                x.AccountId == run.RequestedByAccountId && x.Active && x.Version == run.MembershipVersion, ct) &&
            await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
                x.ProjectId == run.ProjectId && x.AccountId == run.RequestedByAccountId &&
                x.CanRead && x.CanManage && x.CanExecute && !x.Revoked &&
                x.Version == run.GrantVersion && (x.ExpiresAt == null || x.ExpiresAt > now), ct);
    }

    private async Task RequireProjectAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool execute, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x =>
            x.Id == projectId && x.WorkspaceId == workspaceId && x.Status == "active", ct))
            throw EditorialException.Missing();
        var now = clock.GetUtcNow();
        if (!await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.ProjectId == projectId && x.AccountId == actor && x.CanRead &&
            (!execute || (x.CanManage && x.CanExecute)) && !x.Revoked &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct)) throw EditorialException.Missing();
    }

    private async Task<ChiefDiscoveryRun> FindAsync(Guid workspaceId, Guid projectId,
        Guid runId, CancellationToken ct) =>
        await db.ChiefDiscoveryRuns.SingleOrDefaultAsync(x => x.Id == runId &&
            x.WorkspaceId == workspaceId && x.ProjectId == projectId, ct)
        ?? throw EditorialException.Missing();

    private ChiefDiscoveryRunDto Dto(ChiefDiscoveryRun run, ChiefFundingChecklistDto? checklist = null,
        FundingResult? result = null)
    {
        var candidates = run.Status == "completed" ? ReadCandidates(run) : [];
        var findings = result?.Findings ?? [];
        var input = FundingInput(run);
        var funding = input is null ? null : new ChiefFundingDiligenceDto(input.OptionName, input.OptionUrl,
            findings.Select(x => new ChiefFundingFindingDto(x.Section, x.Text, x.SourceUrl, x.SourceTitle)).ToArray(),
            checklist, run.Status == "completed" && ChiefFundingChecklist.AppliesTo(input)
                ? ChiefFundingChecklist.InvestorRoutes() : []);
        return new(run.Id, run.WorkspaceId, run.ProjectId, run.Query, run.MaxCandidates,
            run.Status, run.Version, run.Attempts,
            candidates.Select(x => new ChiefDiscoveryCandidateDto(x.Url, x.Title, x.FoundAt,
                runtime.ApprovedWebsite(x.Url), x.ResearchNote)).ToArray(), run.ErrorCode, run.RequestedAt, run.FinishedAt, funding);
    }

    private static StoredCandidate[] ReadCandidates(ChiefDiscoveryRun run) =>
        JsonSerializer.Deserialize<StoredCandidate[]>(run.CandidatesJson) ?? [];

    private static FundingResearchInput? FundingInput(ChiefDiscoveryRun run) =>
        run.FundingInputJson is { } json ? JsonSerializer.Deserialize<FundingResearchInput>(json) : null;

    private static FundingResult? ReadFundingResult(ChiefDiscoveryRun run)
    {
        if (run.Status != "completed" || run.FundingFindingsJson is not { } json) return null;
        return json.StartsWith('[')
            ? new(JsonSerializer.Deserialize<FundingResearchFinding[]>(json) ?? [], null)
            : JsonSerializer.Deserialize<FundingResult>(json);
    }

    private async Task<ChiefDiscoveryRunDto> ReadDtoAsync(ChiefDiscoveryRun run, CancellationToken ct)
    {
        if (run.Status != "invalidated" && await AuthorityCurrentAsync(run, ct))
        {
            var result = ReadFundingResult(run);
            var input = FundingInput(run);
            var checklist = input is not null && run.Status == "completed" && ChiefFundingChecklist.AppliesTo(input)
                ? await ChiefFundingChecklist.CompareAsync(db, run.WorkspaceId, run.ProjectId, result?.Checklist, ct) : null;
            return Dto(run, checklist, result);
        }
        return new(run.Id, run.WorkspaceId, run.ProjectId, "", run.MaxCandidates, "invalidated",
            run.Version, run.Attempts, [], "authorizationOrProjectChanged", run.RequestedAt, run.FinishedAt);
    }

    private void Fail(ChiefDiscoveryRun run, string code)
    {
        run.Status = "failed";
        run.ErrorCode = code.Length <= 80 ? code : "discoveryProviderFailed";
        run.FinishedAt = clock.GetUtcNow();
        run.Version++;
    }

    private static void Invalidate(ChiefDiscoveryRun run)
    {
        run.Status = "invalidated";
        run.ErrorCode = "authorizationOrProjectChanged";
        run.CandidatesJson = "[]";
        run.FundingInputJson = null;
        run.FundingFindingsJson = null;
        run.FinishedAt = DateTimeOffset.UtcNow;
        run.Version++;
    }

    private async Task InvalidateWithoutAuthorityAsync(Guid runId, Guid workspaceId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await db.Workspaces.FromSqlInterpolated(
            $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
            .SingleOrDefaultAsync(ct);
        var run = await db.ChiefDiscoveryRuns.SingleOrDefaultAsync(x => x.Id == runId, ct);
        if (run?.Status is "queued" or "running")
        {
            Invalidate(run);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    internal static async Task InvalidateAccountRunsAsync(EditorialDbContext db, Guid workspaceId,
        Guid accountId, Guid? projectId, CancellationToken ct)
    {
        var runs = await db.ChiefDiscoveryRuns.Where(x => x.WorkspaceId == workspaceId &&
            x.RequestedByAccountId == accountId && (projectId == null || x.ProjectId == projectId) &&
            x.Status != "invalidated").ToArrayAsync(ct);
        foreach (var run in runs) Invalidate(run);
    }

    private void Audit(Guid actor, ChiefDiscoveryRun run, string action, string correlation) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = run.WorkspaceId,
            ActorId = actor,
            Action = action,
            ResourceType = "chiefDiscoveryRun",
            ResourceId = run.Id,
            At = clock.GetUtcNow(),
            CorrelationId = correlation
        });

    private sealed record Claim(int Version, int Attempt, string Query, int MaxCandidates, FundingResearchInput? Funding);
    private sealed record StoredCandidate(string Url, string Title, DateTimeOffset FoundAt, string? ResearchNote);
    private sealed record FundingResult(FundingResearchFinding[] Findings, FundingChecklistSnapshot? Checklist);
}
