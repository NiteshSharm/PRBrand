using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erio.Application;

public sealed class ChiefService(EditorialDbContext db, WorkspaceGate workspaceGate,
    IChiefPlanner planner, TimeProvider clock, ILogger<ChiefService> logger,
    IntelligenceRuntime intelligence)
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task AuthorizeDictationAsync(EditorialActor actor, Guid? conversationId, CancellationToken ct)
    {
        await ActiveAccountAsync(actor.AccountId, ct);
        if (conversationId is not { } id) return;
        var status = await db.ChiefConversations.AsNoTracking()
            .Where(x => x.Id == id && x.OwnerAccountId == actor.AccountId)
            .Select(x => x.Status).SingleOrDefaultAsync(ct);
        if (status is null) throw EditorialException.Missing();
        if (status is not ("question" or "proposed"))
            throw EditorialException.Conflict("conversationState", "This conversation is not awaiting an answer.");
    }

    public async Task AuditDictationAsync(EditorialActor actor, Guid? conversationId, string action, CancellationToken ct)
    {
        if (action is not ("chief.speech.dispatched" or "chief.speech.succeeded" or "chief.speech.failed"))
            throw new ArgumentOutOfRangeException(nameof(action));
        await AuthorizeDictationAsync(actor, conversationId, ct);
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor.AccountId,
            ConversationId = conversationId,
            Action = action,
            At = Now
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<ChiefConversationDto> StartAsync(EditorialActor actor, ChiefStartRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        var text = Validation.Text(request.Text, "text", 4000);
        var hash = Validation.Hash(JsonSerializer.Serialize(request, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var prior = await (from turn in db.ChiefTurns.AsNoTracking()
                           join previous in db.ChiefConversations.AsNoTracking()
                               on turn.ConversationId equals previous.Id
                           where previous.OwnerAccountId == actor.AccountId && turn.Number == 1 &&
                                 turn.IdempotencyKey == key
                           select new { turn.ConversationId, turn.RequestHash }).SingleOrDefaultAsync(ct);
        if (prior is not null)
        {
            if (prior.RequestHash != hash)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            await tx.CommitAsync(ct);
            return await GetAsync(actor, prior.ConversationId, ct);
        }
        var now = Now;
        var conversation = new ChiefConversation
        {
            Id = Guid.NewGuid(),
            OwnerAccountId = actor.AccountId,
            AiProcessingConsent = request.AiProcessingConsent,
            Status = request.AiProcessingConsent ? "planning" : "consentRequired",
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ChiefConversations.Add(conversation);
        db.ChiefTurns.Add(new ChiefTurn
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            Number = 1,
            Text = text,
            IdempotencyKey = key,
            RequestHash = hash,
            At = now
        });
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor.AccountId,
            ConversationId = conversation.Id,
            Action = request.AiProcessingConsent ? "chief.consent.granted" : "chief.conversation.created",
            At = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (request.AiProcessingConsent) await GenerateAsync(actor.AccountId, conversation.Id, ct);
        return await GetAsync(actor, conversation.Id, ct);
    }

    public async Task<ChiefConversationDto[]> ListAsync(EditorialActor actor, CancellationToken ct)
    {
        await ActiveAccountAsync(actor.AccountId, ct);
        var ids = await db.ChiefConversations.AsNoTracking()
            .Where(x => x.OwnerAccountId == actor.AccountId)
            .OrderByDescending(x => x.UpdatedAt).Take(50).Select(x => x.Id).ToArrayAsync(ct);
        var result = new List<ChiefConversationDto>(ids.Length);
        foreach (var id in ids) result.Add(await GetAsync(actor, id, ct));
        return result.ToArray();
    }

    public async Task<ChiefConversationDto> GetAsync(EditorialActor actor, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var c = await LockConversationAsync(actor.AccountId, id, ct);
        var turns = await db.ChiefTurns.AsNoTracking().Where(x => x.ConversationId == id)
            .OrderBy(x => x.Number).Select(x => new ChiefTurnDto(x.Id, x.Number, x.Role, x.Text, x.At)).ToArrayAsync(ct);
        ChiefProposalDto? proposal = null;
        if (c.CurrentProposalRevision > 0 && c.Status is ("proposed" or "committed"))
        {
            var stored = await db.ChiefProposals.AsNoTracking().SingleAsync(
                x => x.ConversationId == id && x.Revision == c.CurrentProposalRevision, ct);
            proposal = JsonSerializer.Deserialize<ChiefProposalDto>(stored.Json, Json);
        }
        var result = new ChiefConversationDto(c.Id, c.Version, c.Status, c.Question, turns, proposal,
            c.Planner, c.PromptVersion, c.UpdatedAt);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<ChiefConversationDto> AppendAsync(EditorialActor actor, Guid id,
        ChiefTurnRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        var text = Validation.Text(request.Text, "text", 4000);
        var hash = Validation.Hash(JsonSerializer.Serialize(request, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var c = await LockConversationAsync(actor.AccountId, id, ct);
        var prior = await db.ChiefTurns.AsNoTracking().SingleOrDefaultAsync(
            x => x.ConversationId == id && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.RequestHash != hash) throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            await tx.CommitAsync(ct);
            return await GetAsync(actor, id, ct);
        }
        Validation.Version(request.ExpectedVersion, c.Version);
        if (!c.AiProcessingConsent) throw EditorialException.Invalid("Grant AI processing consent before continuing.");
        if (c.Status is "planning" or "plannerFailed" or "committed")
            throw EditorialException.Conflict("conversationState", "Refresh or retry planning before adding a turn.");
        var number = await db.ChiefTurns.Where(x => x.ConversationId == id).MaxAsync(x => x.Number, ct) + 1;
        db.ChiefTurns.Add(new ChiefTurn
        {
            Id = Guid.NewGuid(),
            ConversationId = id,
            Number = number,
            Text = text,
            IdempotencyKey = key,
            RequestHash = hash,
            At = Now
        });
        c.Version++;
        c.Status = "planning";
        c.Question = null;
        c.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await GenerateAsync(actor.AccountId, id, ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<ChiefConversationDto> RetryAsync(EditorialActor actor, Guid id,
        ChiefPlanRequest request, CancellationToken ct)
    {
        if (!request.AiProcessingConsent) throw EditorialException.Invalid("Explicit AI processing consent is required.");
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await ActiveAccountAsync(actor.AccountId, ct);
            var c = await LockConversationAsync(actor.AccountId, id, ct);
            var interrupted = c.Status == "planning" && c.UpdatedAt <= Now.AddMinutes(-2);
            if (c.Status is not ("consentRequired" or "plannerFailed") && !interrupted)
                throw EditorialException.Conflict("conversationState", "This conversation is not awaiting planning.");
            var action = c.AiProcessingConsent ? "chief.planner.retried" : "chief.consent.granted";
            c.AiProcessingConsent = true;
            db.ChiefAccountAudits.Add(new ChiefAccountAudit
            {
                Id = Guid.NewGuid(),
                AccountId = actor.AccountId,
                ConversationId = id,
                Action = action,
                At = Now
            });
            c.Status = "planning";
            c.Version++;
            c.UpdatedAt = Now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await GenerateAsync(actor.AccountId, id, ct);
        return await GetAsync(actor, id, ct);
    }

    private async Task GenerateAsync(Guid actor, Guid id, CancellationToken ct)
    {
        ChiefPlannerTurn[] turns;
        ChiefPlannerPassage[] passages;
        ChiefPlannerAvailability[] availability;
        ChiefPlanningInputManifestDto manifest;
        int dispatchVersion;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockAccountAsync(actor, ct);
            var conversation = await LockConversationAsync(actor, id, ct);
            if (!conversation.AiProcessingConsent || conversation.Status != "planning")
                throw EditorialException.Denied();
            dispatchVersion = conversation.Version;
            // Only account-authored turns are sent. Workspace/library data is never read here.
            turns = await db.ChiefTurns.AsNoTracking()
                .Where(x => x.ConversationId == id && x.Role == "user")
                .OrderBy(x => x.Number).Take(20)
                .Select(x => new ChiefPlannerTurn(x.Number, x.Text)).ToArrayAsync(ct);
            var selectedPassages = await (from selected in db.ChiefPlanningPassages.AsNoTracking()
                                          join source in db.ChiefSources.AsNoTracking() on selected.SourceId equals source.Id
                                          where selected.ConversationId == id && selected.OwnerAccountId == actor &&
                                              selected.RevokedAt == null && source.DeletedAt == null &&
                                              selected.SourceSha256 == source.Sha256
                                          orderby selected.SelectedAt, selected.Id
                                          select new { selected, source.Origin }).Take(10).ToArrayAsync(ct);
            passages = selectedPassages.Select(x => new ChiefPlannerPassage(x.selected.Id,
                x.selected.SourceId, x.selected.Text, x.selected.SourceSha256,
                x.Origin == "website" ? "selectedExternalWebsite" : "selectedPrivateSource",
                x.selected.SelectedAt)).ToArray();
            var selectedAvailability = await db.ChiefAvailabilitySelections.AsNoTracking().Where(x =>
                x.ConversationId == id && x.OwnerAccountId == actor && x.RevokedAt == null)
                .OrderBy(x => x.SelectedAt).ThenBy(x => x.Id).Take(10).ToArrayAsync(ct);
            availability = selectedAvailability.Select(x => new ChiefPlannerAvailability(x.Id, x.Kind,
                x.StartUtc, x.EndUtc, x.CheckedAt,
                x.Kind == "manual" ? "founderStated" : "calendarFreeBusySnapshot")).ToArray();
            manifest = new(passages.Select(x => x.Id).ToArray(), availability.Select(x => x.Id).ToArray());
            db.ChiefAccountAudits.Add(new ChiefAccountAudit
            {
                Id = Guid.NewGuid(),
                AccountId = actor,
                ConversationId = id,
                Action = "chief.planner.dispatched",
                At = Now
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        ChiefPlannerResult? result = null;
        EditorialException? failure = null;
        try
        {
            var input = new ChiefPlannerInput(turns, passages, availability);
            result = await planner.PlanAsync(input, ct);
            try { ValidatePlan(result, turns, passages); }
            catch (EditorialException invalid) when (result.Provider == "azure-foundry")
            {
                var detail = SafePlannerValidationDetail(invalid);
                logger.LogWarning("Chief plan rejected by server validation; retrying once with detail {ValidationDetail}; correlation {CorrelationId}",
                    detail, Activity.Current?.Id);
                result = await planner.PlanAsync(input with { ValidationFeedback = detail }, ct);
                ValidatePlan(result, turns, passages);
            }
        }
        catch (Exception ex) when (ex is ProviderFailureException or ProviderOutputException or EditorialException)
        {
            var failureCode = ex switch
            {
                ProviderFailureException provider => provider.Code,
                ProviderOutputException output => output.Code,
                EditorialException validation => validation.Code,
                _ => throw new InvalidOperationException()
            };
            var validationDetail = ex is EditorialException invalid ? SafePlannerValidationDetail(invalid) : "none";
            logger.LogWarning("Chief planning failed: {FailureCode}; failure type {FailureType}; validation detail {ValidationDetail}; correlation {CorrelationId}",
                failureCode, ex.GetType().Name, validationDetail, Activity.Current?.Id);
            failure = new EditorialException(503, "chiefPlannerFailed", "Planning failed. Your words are saved; retry planning.");
        }
        await using var finish = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor, ct);
        var c = await LockConversationAsync(actor, id, ct);
        if (c.Version != dispatchVersion || c.Status != "planning" || !c.AiProcessingConsent)
            throw EditorialException.Stale();
        if (failure is not null)
        {
            c.Status = "plannerFailed";
            db.ChiefAccountAudits.Add(new ChiefAccountAudit
            {
                Id = Guid.NewGuid(),
                AccountId = actor,
                ConversationId = id,
                Action = "chief.planner.failed",
                At = Now
            });
        }
        else
        {
            c.Planner = result!.Provider;
            c.PromptVersion = result.PromptVersion;
            c.Question = result.Question;
            c.Status = result.Proposal is null ? "question" : "proposed";
        }
        c.Version++;
        c.UpdatedAt = Now;
        if (result?.Proposal is { } proposal && failure is null)
        {
            var revision = c.CurrentProposalRevision + 1;
            var saved = proposal with { Revision = revision, InputManifest = manifest };
            c.CurrentProposalRevision = revision;
            db.ChiefProposals.Add(new ChiefProposal
            {
                Id = Guid.NewGuid(),
                ConversationId = id,
                Revision = revision,
                Json = JsonSerializer.Serialize(saved, Json),
                At = Now
            });
        }
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        if (failure is not null) throw failure;
    }

    public async Task<ChiefConversationDto> CorrectAsync(EditorialActor actor, Guid id,
        ChiefProposalCorrectionRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var c = await LockConversationAsync(actor.AccountId, id, ct);
        Validation.Version(request.ExpectedVersion, c.Version);
        if (c.Status != "proposed" || request.ExpectedProposalRevision != c.CurrentProposalRevision)
            throw EditorialException.Stale();
        var turns = await db.ChiefTurns.Where(x => x.ConversationId == id && x.Role == "user")
            .Select(x => new ChiefPlannerTurn(x.Number, x.Text)).ToArrayAsync(ct);
        var correctionPassages = await db.ChiefPlanningPassages.AsNoTracking().Where(x =>
            x.ConversationId == id && x.OwnerAccountId == actor.AccountId && x.RevokedAt == null)
            .Select(x => new ChiefPlannerPassage(x.Id, x.SourceId, x.Text, x.SourceSha256,
                "selectedPrivateSource", x.SelectedAt)).ToArrayAsync(ct);
        ValidateProposal(request.Proposal, turns, correctionPassages, allowConfirmedDue: true);
        var current = await db.ChiefProposals.AsNoTracking().SingleAsync(x =>
            x.ConversationId == id && x.Revision == c.CurrentProposalRevision, ct);
        var currentManifest = JsonSerializer.Deserialize<ChiefProposalDto>(current.Json, Json)?.InputManifest;
        var revision = c.CurrentProposalRevision + 1;
        var corrected = request.Proposal with { Revision = revision, InputManifest = currentManifest };
        db.ChiefProposals.Add(new ChiefProposal
        {
            Id = Guid.NewGuid(),
            ConversationId = id,
            Revision = revision,
            Json = JsonSerializer.Serialize(corrected, Json),
            At = Now
        });
        c.CurrentProposalRevision = revision;
        c.Version++;
        c.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<ChiefCommitDto> CommitAsync(EditorialActor actor, Guid id,
        ChiefCommitRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        if (request.Projects is null || request.Projects.Length is < 1 or > 3 ||
            request.Projects.Any(x => x.CandidateId == Guid.Empty || x.WorkspaceId == Guid.Empty) ||
            request.Projects.Select(x => x.CandidateId).Distinct().Count() != request.Projects.Length)
            throw EditorialException.Invalid("Map one to three unique proposal candidates to workspaces.");
        var hash = Validation.Hash(JsonSerializer.Serialize(request, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var c = await LockConversationAsync(actor.AccountId, id, ct);
        // Locks are taken in stable order for the full cross-workspace transaction.
        var membershipVersions = new Dictionary<Guid, int>();
        foreach (var workspaceId in request.Projects.Select(x => x.WorkspaceId).Distinct().Order())
        {
            var workspace = await db.Workspaces.FromSqlInterpolated(
                $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
                .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
            _ = workspace;
            var member = await db.Memberships.AsNoTracking().SingleOrDefaultAsync(
                x => x.WorkspaceId == workspaceId && x.AccountId == actor.AccountId && x.Active, ct);
            if (member is null) throw EditorialException.Missing();
            if (!member.Admin) throw EditorialException.Denied();
            membershipVersions.Add(workspaceId, member.Version);
        }
        var receipt = await db.ChiefCommitReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.ConversationId == id, ct);
        if (receipt is not null)
        {
            if (receipt.ActorId != actor.AccountId || receipt.IdempotencyKey != key || receipt.RequestHash != hash)
                throw EditorialException.Conflict("alreadyCommitted", "This conversation was committed with different content.");
            var replay = JsonSerializer.Deserialize<ChiefCommitDto>(receipt.ResultJson, Json)!;
            var replayProjects = new List<ChiefProjectDto>();
            foreach (var project in replay.Projects)
            {
                await RequireGrantAsync(actor.AccountId, project.WorkspaceId, project.Id, false, ct);
                var grant = await db.ChiefProjectGrants.AsNoTracking().Where(x =>
                    x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id &&
                    x.AccountId == actor.AccountId).Select(x => new { x.CanManage, x.CanExecute }).SingleAsync(ct);
                replayProjects.Add((await ProjectDtoAsync(project.WorkspaceId, project.Id, ct)) with
                { CanManage = grant.CanManage, CanExecute = grant.CanExecute });
            }
            await tx.CommitAsync(ct);
            return new ChiefCommitDto(id, replayProjects.ToArray());
        }
        Validation.Version(request.ExpectedVersion, c.Version);
        if (c.Status != "proposed" || request.ProposalRevision != c.CurrentProposalRevision)
            throw EditorialException.Stale();
        var stored = await db.ChiefProposals.AsNoTracking().SingleAsync(
            x => x.ConversationId == id && x.Revision == request.ProposalRevision, ct);
        var proposal = JsonSerializer.Deserialize<ChiefProposalDto>(stored.Json, Json)!;
        var manifest = proposal.InputManifest ?? new ChiefPlanningInputManifestDto([], []);
        if (manifest.PassageIds is null || manifest.AvailabilitySelectionIds is null ||
            manifest.PassageIds.Length > 10 || manifest.AvailabilitySelectionIds.Length > 10 ||
            manifest.PassageIds.Length != manifest.PassageIds.Distinct().Count() ||
            manifest.AvailabilitySelectionIds.Length != manifest.AvailabilitySelectionIds.Distinct().Count())
            throw EditorialException.Stale();
        var activePassages = await db.ChiefPlanningPassages.AsNoTracking().Where(x =>
            x.ConversationId == id && x.OwnerAccountId == actor.AccountId && x.RevokedAt == null)
            .ToArrayAsync(ct);
        var activeAvailability = await db.ChiefAvailabilitySelections.AsNoTracking().Where(x =>
            x.ConversationId == id && x.OwnerAccountId == actor.AccountId && x.RevokedAt == null)
            .ToArrayAsync(ct);
        if (!activePassages.Select(x => x.Id).Order().SequenceEqual(manifest.PassageIds.Order()) ||
            !activeAvailability.Select(x => x.Id).Order().SequenceEqual(manifest.AvailabilitySelectionIds.Order()))
            throw EditorialException.Stale();
        foreach (var passage in activePassages)
        {
            var source = await db.ChiefSources.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == passage.SourceId && x.ConversationId == id && x.OwnerAccountId == actor.AccountId &&
                x.DeletedAt == null, ct) ?? throw EditorialException.Stale();
            if (source.Sha256 != passage.SourceSha256 || passage.StartOffset > source.ExtractedText.Length ||
                passage.Length > source.ExtractedText.Length - passage.StartOffset ||
                source.ExtractedText.Substring(passage.StartOffset, passage.Length) != passage.Text)
                throw EditorialException.Stale();
        }
        var sourceTurns = await db.ChiefTurns.AsNoTracking().Where(x => x.ConversationId == id && x.Role == "user")
            .Select(x => new ChiefPlannerTurn(x.Number, x.Text)).ToArrayAsync(ct);
        ValidateProposal(proposal, sourceTurns,
            activePassages.Select(x => new ChiefPlannerPassage(x.Id, x.SourceId, x.Text,
                x.SourceSha256, "selectedPrivateSource", x.SelectedAt)).ToArray(), allowConfirmedDue: true);
        if ((request.AllowPartialSelection != true && request.Projects.Length != proposal.Candidates.Length) ||
            request.Projects.Any(x => proposal.Candidates.All(y => y.Id != x.CandidateId)))
            throw EditorialException.Invalid("Choose current proposed work and map it to workspaces.");
        foreach (var mapping in request.Projects)
        {
            var candidate = proposal.Candidates.Single(x => x.Id == mapping.CandidateId);
            if (mapping.PublicSearchQuery is { } query &&
                !string.Equals(query, candidate.PublicSearchQuery, StringComparison.Ordinal))
                throw EditorialException.Invalid("Approve the exact public research query shown in the current proposal.");
            var acknowledged = mapping.AcknowledgedPlanningPassageIds ?? [];
            if (acknowledged.Length != manifest.PassageIds.Length ||
                !acknowledged.Order().SequenceEqual(manifest.PassageIds.Order()))
                throw EditorialException.Invalid("Acknowledge every selected private passage for each destination project.");
            var acknowledgedAvailability = mapping.AcknowledgedAvailabilitySelectionIds ?? [];
            if (acknowledgedAvailability.Length != manifest.AvailabilitySelectionIds.Length ||
                !acknowledgedAvailability.Order().SequenceEqual(manifest.AvailabilitySelectionIds.Order()))
                throw EditorialException.Invalid("Acknowledge every selected availability window for each destination project.");
        }
        var result = new List<ChiefProjectDto>();
        foreach (var mapping in request.Projects)
        {
            var candidate = proposal.Candidates.Single(x => x.Id == mapping.CandidateId);
            var project = new ChiefProject
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                SourceConversationId = id,
                CreatedByAccountId = actor.AccountId,
                Title = candidate.Title,
                Outcome = candidate.Outcome,
                DueAtUtc = candidate.DueAtUtc,
                DueBasis = candidate.DueBasis,
                PriorityReason = candidate.PriorityReason,
                CreatedAt = Now
            };
            var goal = new ChiefGoal
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                ProjectId = project.Id,
                Text = candidate.Goal
            };
            var plan = new ChiefPlanVersion
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                ProjectId = project.Id,
                Number = 1,
                FirstDayPlan = candidate.FirstDayPlan,
                ContextJson = JsonSerializer.Serialize(candidate.Context, Json),
                At = Now
            };
            var assignment = new ChiefAssignment
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                ProjectId = project.Id,
                OwnerAccountId = candidate.FirstActionOwner == "founder" ? actor.AccountId : null,
                Title = candidate.FirstAssignment,
                ExpectedOutcome = candidate.FirstAssignmentOutcome,
                TimeLimitMinutes = candidate.TimeLimitMinutes
            };
            db.ChiefProjects.Add(project);
            db.ChiefGoals.Add(goal);
            db.ChiefPlanVersions.Add(plan);
            db.ChiefAssignments.Add(assignment);
            foreach (var passage in activePassages)
            {
                db.ChiefProjectPlanningLineages.Add(new ChiefProjectPlanningLineage
                {
                    WorkspaceId = mapping.WorkspaceId,
                    ProjectId = project.Id,
                    PlanningPassageId = passage.Id,
                    SourceId = passage.SourceId
                });
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = mapping.WorkspaceId,
                    ActorId = actor.AccountId,
                    Action = "chief.planning.passage.acknowledged",
                    ResourceType = "chiefPlanningPassage",
                    ResourceId = passage.Id,
                    At = Now,
                    CorrelationId = actor.CorrelationId
                });
            }
            foreach (var selection in activeAvailability)
            {
                db.ChiefProjectAvailabilityLineages.Add(new ChiefProjectAvailabilityLineage
                {
                    WorkspaceId = mapping.WorkspaceId,
                    ProjectId = project.Id,
                    AvailabilitySelectionId = selection.Id
                });
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = mapping.WorkspaceId,
                    ActorId = actor.AccountId,
                    Action = "chief.availability.acknowledged",
                    ResourceType = "chiefAvailabilitySelection",
                    ResourceId = selection.Id,
                    At = Now,
                    CorrelationId = actor.CorrelationId
                });
            }
            ChiefDecisionDto? decisionDto = null;
            if (candidate.Decision is { } suggestedDecision)
            {
                var decision = new ChiefDecision
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = mapping.WorkspaceId,
                    ProjectId = project.Id,
                    Question = suggestedDecision.Question,
                    OptionsJson = JsonSerializer.Serialize(suggestedDecision.Options, Json)
                };
                db.ChiefDecisions.Add(decision);
                decisionDto = DecisionDto(decision);
            }
            var grant = new ChiefProjectGrant
            {
                WorkspaceId = mapping.WorkspaceId,
                ProjectId = project.Id,
                AccountId = actor.AccountId,
                CanRead = true,
                CanManage = true,
                CanExecute = true
            };
            db.ChiefProjectGrants.Add(grant);
            if (mapping.PublicSearchQuery is { } approvedQuery)
            {
                var discovery = new ChiefDiscoveryRun
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = project.WorkspaceId,
                    ProjectId = project.Id,
                    RequestedByAccountId = actor.AccountId,
                    IdempotencyKey = project.Id,
                    RequestHash = Validation.Hash(JsonSerializer.Serialize(new
                    {
                        workspaceId = project.WorkspaceId,
                        projectId = project.Id,
                        ExpectedProjectVersion = project.Version,
                        query = approvedQuery,
                        MaxCandidates = 5
                    })),
                    Query = approvedQuery,
                    MaxCandidates = 5,
                    MembershipVersion = membershipVersions[project.WorkspaceId],
                    GrantVersion = grant.Version,
                    RequestedAt = Now
                };
                db.ChiefDiscoveryRuns.Add(discovery);
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = project.WorkspaceId,
                    ActorId = actor.AccountId,
                    ResourceType = "chiefDiscoveryRun",
                    ResourceId = discovery.Id,
                    Action = "chief.discovery.requested",
                    At = Now,
                    CorrelationId = actor.CorrelationId
                });
            }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                ActorId = actor.AccountId,
                Action = "chief.permission.granted",
                ResourceType = "chiefProject",
                ResourceId = project.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = mapping.WorkspaceId,
                ActorId = actor.AccountId,
                Action = "chief.project.created",
                ResourceType = "chiefProject",
                ResourceId = project.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            result.Add(new(project.Id, mapping.WorkspaceId, project.SourceConversationId, project.Title, goal.Text,
                project.Outcome, plan.FirstDayPlan, project.Status, project.Version,
                [AssignmentDto(assignment)], project.DueAtUtc, project.DueBasis, project.PriorityReason,
                decisionDto, CanManage: true, CanExecute: true));
        }
        var committed = new ChiefCommitDto(id, result.ToArray());
        db.ChiefCommitReceipts.Add(new ChiefCommitReceipt
        {
            ConversationId = id,
            ActorId = actor.AccountId,
            IdempotencyKey = key,
            RequestHash = hash,
            ResultJson = JsonSerializer.Serialize(committed, Json),
            At = Now
        });
        c.Status = "committed";
        c.Version++;
        c.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return committed;
    }

    public Task<ChiefProjectDto[]> ProjectsAsync(EditorialActor actor, Guid workspaceId, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            var ids = await db.ChiefProjectGrants.AsNoTracking()
                .Where(x => x.WorkspaceId == workspaceId && x.AccountId == actor.AccountId &&
                    x.CanRead && !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > Now))
                .Select(x => new { x.ProjectId, x.CanManage, x.CanExecute }).ToArrayAsync(ct);
            var result = new List<ChiefProjectDto>();
            foreach (var id in ids)
                result.Add((await ProjectDtoAsync(workspaceId, id.ProjectId, ct)) with
                { CanManage = id.CanManage, CanExecute = id.CanExecute });
            return result.ToArray();
        }, ct);

    public Task<ChiefProjectDto> ProjectAsync(EditorialActor actor, Guid workspaceId, Guid projectId, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, false, ct);
            var permissions = await db.ChiefProjectGrants.AsNoTracking().Where(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor.AccountId)
                .Select(x => new { x.CanManage, x.CanExecute }).SingleAsync(ct);
            return (await ProjectDtoAsync(workspaceId, projectId, ct)) with
            { CanManage = permissions.CanManage, CanExecute = permissions.CanExecute };
        }, ct);

    public Task<ChiefAssignmentDto> StartAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, VersionRequest request, CancellationToken ct) =>
        ChangeAssignmentAsync(actor, workspaceId, projectId, assignmentId, request.ExpectedVersion, null, ct);

    public Task<ChiefDelegationCandidateDto[]> DelegationCandidatesAsync(EditorialActor actor,
        Guid workspaceId, Guid projectId, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            return await (from member in db.Memberships.AsNoTracking()
                          join account in db.Accounts.AsNoTracking() on member.AccountId equals account.Id
                          where member.WorkspaceId == workspaceId && member.Active && account.Active
                          orderby account.Name, account.Id
                          select new ChiefDelegationCandidateDto(account.Id, account.Name)).ToArrayAsync(ct);
        }, ct);

    public Task<ChiefProjectGrantDto[]> ProjectGrantsAsync(EditorialActor actor,
        Guid workspaceId, Guid projectId, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            return await (from grant in db.ChiefProjectGrants.AsNoTracking()
                          join account in db.Accounts.AsNoTracking() on grant.AccountId equals account.Id
                          where grant.WorkspaceId == workspaceId && grant.ProjectId == projectId
                          orderby account.Name, account.Id
                          select new ChiefProjectGrantDto(grant.AccountId, account.Name, grant.CanRead,
                              grant.CanExecute, grant.CanManage, grant.Revoked, grant.Version)).ToArrayAsync(ct);
        }, ct);

    public Task<ChiefProjectGrantDto> RevokeProjectGrantAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid accountId, VersionRequest request, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            if (accountId == actor.AccountId)
                throw EditorialException.Invalid("Choose another teammate's project grant to revoke.");
            var grant = await db.ChiefProjectGrants.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.AccountId == accountId, ct) ?? throw EditorialException.Missing();
            Validation.Version(request.ExpectedVersion, grant.Version);
            if (grant.Revoked) throw EditorialException.Conflict("grantRevoked", "This project grant was already revoked.");
            grant.Revoked = true;
            grant.Version++;
            await ChiefResearchService.InvalidateAccountRunsAsync(db, workspaceId, accountId, projectId, ct);
            var assignments = await db.ChiefAssignments.Where(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.OwnerAccountId == accountId &&
                (x.Status == "offered" || x.Status == "planned" || x.Status == "inProgress" ||
                 x.Status == "changesRequested")).ToArrayAsync(ct);
            foreach (var assignment in assignments)
            {
                assignment.Status = "blocked";
                assignment.Version++;
                AuditAssignment(actor, workspaceId, assignment.Id, "chief.assignment.blocked");
            }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.permission.revoked",
                ResourceType = "chiefProject",
                ResourceId = projectId,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            var name = await db.Accounts.AsNoTracking().Where(x => x.Id == accountId)
                .Select(x => x.Name).SingleAsync(ct);
            return new ChiefProjectGrantDto(accountId, name, grant.CanRead, grant.CanExecute,
                grant.CanManage, grant.Revoked, grant.Version);
        }, ct);

    public Task<ChiefAssignmentDto> DelegateAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, ChiefDelegationRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        Validation.Id(request.OwnerAccountId, "ownerAccountId");
        var title = Validation.Text(request.Title, "title", 200);
        var outcome = Validation.Text(request.ExpectedOutcome, "expectedOutcome", 1000);
        if (request.TimeLimitMinutes is < 1 or > 1440)
            throw EditorialException.Invalid("Choose a time limit from 1 to 1440 minutes.");
        var hash = Validation.Hash(JsonSerializer.Serialize(new
        {
            workspaceId,
            projectId,
            request.ExpectedProjectVersion,
            request.OwnerAccountId,
            title,
            outcome,
            request.TimeLimitMinutes
        }, Json));
        return workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            var prior = await db.ChiefAssignments.SingleOrDefaultAsync(x =>
                x.CreatedByAccountId == actor.AccountId && x.CreationKey == key, ct);
            if (prior is not null)
            {
                if (prior.WorkspaceId != workspaceId || prior.ProjectId != projectId ||
                    prior.CreationRequestHash != hash)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
                return AssignmentDto(prior);
            }
            var project = await db.ChiefProjects.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.Id == projectId && x.Status == "active", ct) ?? throw EditorialException.Missing();
            Validation.Version(request.ExpectedProjectVersion, project.Version);
            var eligible = await (from member in db.Memberships.AsNoTracking()
                                  join account in db.Accounts.AsNoTracking() on member.AccountId equals account.Id
                                  where member.WorkspaceId == workspaceId && member.AccountId == request.OwnerAccountId &&
                                      member.Active && account.Active
                                  select member.AccountId).AnyAsync(ct);
            if (!eligible) throw EditorialException.Invalid("Choose an active member of this workspace.");
            var grant = await db.ChiefProjectGrants.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.AccountId == request.OwnerAccountId, ct);
            if (grant is null)
                db.ChiefProjectGrants.Add(new ChiefProjectGrant
                {
                    WorkspaceId = workspaceId,
                    ProjectId = projectId,
                    AccountId = request.OwnerAccountId,
                    CanRead = true,
                    CanExecute = true
                });
            else
            {
                grant.CanRead = true;
                grant.CanExecute = true;
                grant.Revoked = false;
                grant.ExpiresAt = null;
                grant.Version++;
            }
            var assignment = new ChiefAssignment
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ProjectId = projectId,
                OwnerAccountId = request.OwnerAccountId,
                Title = title,
                ExpectedOutcome = outcome,
                TimeLimitMinutes = request.TimeLimitMinutes,
                Status = "offered",
                CreatedByAccountId = actor.AccountId,
                CreationKey = key,
                CreationRequestHash = hash
            };
            db.ChiefAssignments.Add(assignment);
            project.Version++;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.assignment.delegated",
                ResourceType = "chiefAssignment",
                ResourceId = assignment.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.permission.granted",
                ResourceType = "chiefProject",
                ResourceId = projectId,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            return AssignmentDto(assignment);
        }, ct);
    }

    public Task<ChiefAssignmentDto> AcceptAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, VersionRequest request, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, true, ct);
            await RequireActiveProjectAsync(workspaceId, projectId, ct);
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            if (assignment.OwnerAccountId != actor.AccountId) throw EditorialException.Denied();
            Validation.Version(request.ExpectedVersion, assignment.Version);
            if (assignment.Status != "offered")
                throw EditorialException.Conflict("assignmentState", "This assignment is no longer awaiting acceptance.");
            assignment.Status = "planned";
            assignment.Version++;
            AuditAssignment(actor, workspaceId, assignment.Id, "chief.assignment.accepted");
            return AssignmentDto(assignment);
        }, ct);

    public Task<ChiefAssignmentDto> DeclineAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, VersionRequest request, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, true, ct);
            await RequireActiveProjectAsync(workspaceId, projectId, ct);
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            if (assignment.OwnerAccountId != actor.AccountId) throw EditorialException.Denied();
            Validation.Version(request.ExpectedVersion, assignment.Version);
            if (assignment.Status != "offered")
                throw EditorialException.Conflict("assignmentState", "This assignment is no longer awaiting a response.");
            assignment.Status = "declined";
            assignment.Version++;
            AuditAssignment(actor, workspaceId, assignment.Id, "chief.assignment.declined");
            return AssignmentDto(assignment);
        }, ct);

    public Task<ChiefAssignmentDto> SubmitAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, ChiefAssignmentCompleteRequest request, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, true, ct);
            await RequireActiveProjectAsync(workspaceId, projectId, ct);
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            if (assignment.OwnerAccountId != actor.AccountId) throw EditorialException.Denied();
            Validation.Version(request.ExpectedVersion, assignment.Version);
            if (assignment.Status != "inProgress" || assignment.CreatedByAccountId is null)
                throw EditorialException.Conflict("assignmentState", "This delegated assignment is not in progress.");
            assignment.Result = Validation.Text(request.Result, "result", 4000);
            assignment.ReviewNote = null;
            assignment.ReviewedAt = null;
            assignment.ReviewedByAccountId = null;
            assignment.Status = "submitted";
            assignment.Version++;
            AuditAssignment(actor, workspaceId, assignment.Id, "chief.assignment.submitted");
            return AssignmentDto(assignment);
        }, ct);

    public Task<ChiefAssignmentDto> ReviewAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, ChiefAssignmentReviewRequest request, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            await RequireActiveProjectAsync(workspaceId, projectId, ct);
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            Validation.Version(request.ExpectedVersion, assignment.Version);
            if (assignment.Status != "submitted" || assignment.CreatedByAccountId is null)
                throw EditorialException.Conflict("assignmentState", "This assignment is not awaiting review.");
            var note = (request.Note ?? "").Trim();
            if (!request.Approve) note = Validation.Text(note, "note", 1000);
            else if (note.Length > 1000) throw EditorialException.Invalid("Review note is too long.");
            assignment.Status = request.Approve ? "approved" : "changesRequested";
            assignment.ReviewNote = note;
            assignment.ReviewedAt = Now;
            assignment.ReviewedByAccountId = actor.AccountId;
            assignment.Version++;
            AuditAssignment(actor, workspaceId, assignment.Id,
                request.Approve ? "chief.assignment.approved" : "chief.assignment.changesRequested");
            return AssignmentDto(assignment);
        }, ct);

    private async Task RequireActiveProjectAsync(Guid workspaceId, Guid projectId, CancellationToken ct)
    {
        if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.Id == projectId && x.Status == "active", ct))
            throw EditorialException.Conflict("projectSourceRevoked",
                "A selected source was removed; this assignment is blocked.");
    }

    private void AuditAssignment(EditorialActor actor, Guid workspaceId, Guid assignmentId, string action) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            ActorId = actor.AccountId,
            Action = action,
            ResourceType = "chiefAssignment",
            ResourceId = assignmentId,
            At = Now,
            CorrelationId = actor.CorrelationId
        });

    public Task<ChiefAssignmentDto> ClaimAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, VersionRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        Validation.Id(assignmentId, "assignmentId");
        var hash = Validation.Hash(JsonSerializer.Serialize(new
        {
            workspaceId,
            projectId,
            assignmentId,
            request.ExpectedVersion
        }, Json));
        return workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, true, ct);
            if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Conflict(
                "projectSourceRevoked", "A selected source was removed; this first action is blocked.");
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            if (assignment.ClaimKey == key && assignment.ClaimRequestHash == hash &&
                assignment.OwnerAccountId == actor.AccountId)
                return AssignmentDto(assignment);
            if (assignment.OwnerAccountId is not null || assignment.Status != "planned")
                throw EditorialException.Conflict("assignmentClaimed", "This first action is no longer available to claim.");
            Validation.Version(request.ExpectedVersion, assignment.Version);
            assignment.OwnerAccountId = actor.AccountId;
            assignment.ClaimKey = key;
            assignment.ClaimRequestHash = hash;
            assignment.Version++;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.assignment.claimed",
                ResourceType = "chiefAssignment",
                ResourceId = assignment.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            return AssignmentDto(assignment);
        }, ct);
    }

    public Task<ChiefAssignmentDto> CompleteAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, ChiefAssignmentCompleteRequest request, CancellationToken ct) =>
        ChangeAssignmentAsync(actor, workspaceId, projectId, assignmentId, request.ExpectedVersion,
            Validation.Text(request.Result, "result", 4000), ct);

    private Task<ChiefAssignmentDto> ChangeAssignmentAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid assignmentId, int version, string? result, CancellationToken ct) =>
        workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, true, ct);
            if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Conflict(
                "projectSourceRevoked", "A selected source was removed; this first action is blocked.");
            var assignment = await db.ChiefAssignments.SingleOrDefaultAsync(x => x.WorkspaceId == workspaceId &&
                x.ProjectId == projectId && x.Id == assignmentId, ct) ?? throw EditorialException.Missing();
            if (assignment.OwnerAccountId is null)
                throw EditorialException.Conflict("assignmentUnassigned", "Assign this first action before starting it.");
            if (assignment.OwnerAccountId != actor.AccountId) throw EditorialException.Denied();
            Validation.Version(version, assignment.Version);
            if (result is null && assignment.Status is not ("planned" or "changesRequested") ||
                result is not null && (assignment.Status != "inProgress" || assignment.CreatedByAccountId is not null))
                throw EditorialException.Conflict("assignmentState", "The assignment is not in the expected state.");
            assignment.Status = result is null ? "inProgress" : "completed";
            assignment.Result = result;
            assignment.Version++;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = result is null ? "chief.assignment.started" : "chief.assignment.completed",
                ResourceType = "chiefAssignment",
                ResourceId = assignment.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            return AssignmentDto(assignment);
        }, ct);

    public Task<ChiefDecisionDto> ResolveDecisionAsync(EditorialActor actor, Guid workspaceId,
        Guid projectId, Guid decisionId, ChiefDecisionResolveRequest request, Guid key,
        CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        Validation.Id(decisionId, "decisionId");
        ValidateOptionId(request.OptionId);
        var hash = Validation.Hash(JsonSerializer.Serialize(new
        {
            workspaceId,
            projectId,
            decisionId,
            request.ExpectedVersion,
            request.OptionId
        }, Json));
        return workspaceGate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            await RequireManageGrantAsync(actor.AccountId, workspaceId, projectId, ct);
            var decision = await db.ChiefDecisions.SingleOrDefaultAsync(x =>
                x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.Id == decisionId, ct)
                ?? throw EditorialException.Missing();
            if (decision.Status == "resolved")
            {
                if (decision.ResolvedByAccountId == actor.AccountId && decision.ResolutionKey == key &&
                    decision.ResolutionHash == hash)
                    return DecisionDto(decision);
                throw EditorialException.Conflict("alreadyResolved", "This decision was resolved with different content.");
            }
            Validation.Version(request.ExpectedVersion, decision.Version);
            var options = JsonSerializer.Deserialize<ChiefDecisionOptionDto[]>(decision.OptionsJson, Json) ?? [];
            if (options.All(x => x.Id != request.OptionId))
                throw EditorialException.Invalid("Choose one current decision option.");
            decision.Status = "resolved";
            decision.ResolvedOptionId = request.OptionId;
            decision.ResolvedByAccountId = actor.AccountId;
            decision.ResolutionKey = key;
            decision.ResolutionHash = hash;
            decision.ResolvedAt = Now;
            decision.Version++;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                ActorId = actor.AccountId,
                Action = "chief.decision.resolved",
                ResourceType = "chiefDecision",
                ResourceId = decision.Id,
                At = Now,
                CorrelationId = actor.CorrelationId
            });
            return DecisionDto(decision);
        }, ct);
    }

    public async Task<ChiefTodayDto> TodayAsync(EditorialActor actor, CancellationToken ct)
    {
        await ActiveAccountAsync(actor.AccountId, ct);
        var workspaceIds = await db.Memberships.AsNoTracking()
            .Where(x => x.AccountId == actor.AccountId && x.Active)
            .Select(x => x.WorkspaceId).OrderBy(x => x).ToArrayAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        foreach (var workspaceId in workspaceIds)
            _ = await db.Workspaces.FromSqlInterpolated(
                $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
                .SingleOrDefaultAsync(ct);
        await ActiveAccountAsync(actor.AccountId, ct);
        var ids = await (from project in db.ChiefProjects.AsNoTracking()
                         join member in db.Memberships.AsNoTracking() on project.WorkspaceId equals member.WorkspaceId
                         join grant in db.ChiefProjectGrants.AsNoTracking()
                             on new { project.WorkspaceId, ProjectId = project.Id, member.AccountId }
                             equals new { grant.WorkspaceId, grant.ProjectId, grant.AccountId }
                         where member.AccountId == actor.AccountId && member.Active && grant.CanRead && !grant.Revoked &&
                             workspaceIds.Contains(project.WorkspaceId) &&
                             (grant.ExpiresAt == null || grant.ExpiresAt > Now)
                         select new { project.WorkspaceId, project.Id, grant.CanManage, grant.CanExecute }).ToArrayAsync(ct);
        var result = new List<ChiefProjectDto>();
        var research = new List<ChiefTodayResearchDto>();
        var scouts = new List<ChiefTodayScoutDto>();
        var discovery = new List<ChiefTodayDiscoveryDto>();
        foreach (var id in ids)
        {
            var project = (await ProjectDtoAsync(id.WorkspaceId, id.Id, ct)) with
            { CanManage = id.CanManage, CanExecute = id.CanExecute };
            result.Add(project);
            var latestRun = await TodayResearchAsync(project, ct);
            if (latestRun is not null) research.Add(latestRun);
            var latestScout = await TodayScoutAsync(project, ct);
            if (latestScout is not null) scouts.Add(latestScout);
            if (project.Status != "active") continue;
            var search = await db.ChiefDiscoveryRuns.AsNoTracking().Where(x =>
                x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id && x.FundingSourceRunId == null)
                .OrderByDescending(x => x.RequestedAt).ThenByDescending(x => x.Id)
                .Select(x => new
                {
                    x.Status,
                    x.CandidatesJson,
                    Current = db.Memberships.Any(m => m.WorkspaceId == x.WorkspaceId &&
                        m.AccountId == x.RequestedByAccountId && m.Active && m.Version == x.MembershipVersion) &&
                        db.ChiefProjectGrants.Any(g => g.WorkspaceId == x.WorkspaceId && g.ProjectId == x.ProjectId &&
                            g.AccountId == x.RequestedByAccountId && g.CanRead && g.CanExecute && g.CanManage &&
                            !g.Revoked && g.Version == x.GrantVersion && (g.ExpiresAt == null || g.ExpiresAt > Now))
                }).FirstOrDefaultAsync(ct);
            if (search is not null)
            {
                var status = search.Current ? search.Status : "invalidated";
                var options = status == "completed"
                    ? JsonSerializer.Deserialize<JsonElement[]>(search.CandidatesJson)?.Length ?? 0 : 0;
                discovery.Add(new(project.WorkspaceId, project.Id, status, options));
            }
        }
        await tx.CommitAsync(ct);
        return new(Now, result
            .OrderBy(x => x.DueBasis == "founderConfirmed" ? 0 : x.DueBasis == "suggested" ? 1 : 2)
            .ThenBy(x => x.DueAtUtc ?? DateTimeOffset.MaxValue)
            .ThenBy(x => x.Id).ToArray(), research.ToArray(), scouts.ToArray(), discovery.ToArray());
    }

    private async Task<ChiefTodayScoutDto?> TodayScoutAsync(ChiefProjectDto project,
        CancellationToken ct)
    {
        if (project.Status != "active") return null;
        var run = await db.ChiefScoutRuns.AsNoTracking().Where(x =>
            x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id && x.Status != "deleted")
            .OrderByDescending(x => x.RequestedAt).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (run is null) return null;
        var current = await db.Memberships.AsNoTracking().AnyAsync(x =>
            x.WorkspaceId == run.WorkspaceId && x.AccountId == run.RequestedByAccountId &&
            x.Active && x.Version == run.MembershipVersion, ct) &&
            await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x =>
                x.WorkspaceId == run.WorkspaceId && x.ProjectId == run.ProjectId &&
                x.AccountId == run.RequestedByAccountId && x.CanRead && x.CanManage &&
                x.CanExecute && !x.Revoked && x.Version == run.GrantVersion &&
                (x.ExpiresAt == null || x.ExpiresAt > Now), ct);
        var pages = current && run.Status is not ("cancelled" or "invalidated")
            ? await db.ChiefScoutPages.AsNoTracking().Where(x => x.RunId == run.Id).ToArrayAsync(ct)
            : [];
        if (pages.Any(x => x.Status == "accepted" &&
            (!Validation.ValidUtf16(x.Text) || Validation.Hash(x.Text) != x.Sha256)))
            current = false;
        var status = run.Status == "cancelled" ? "cancelled" : current ? run.Status : "invalidated";
        var visible = current && status != "cancelled";
        var updated = pages.Select(x => x.ReviewedAt ?? x.FetchedAt)
            .Where(x => x is not null).Select(x => x!.Value)
            .Append(run.FinishedAt ?? run.StartedAt ?? run.RequestedAt).Max();
        return new ChiefTodayScoutDto(run.WorkspaceId, run.ProjectId, run.Id, status,
            visible ? run.TargetName : null,
            visible ? pages.Count(x => x.Status is "pendingReview" or "accepted" or "dismissed") : 0,
            visible ? pages.Count(x => x.Status == "pendingReview") : 0,
            visible ? pages.Count(x => x.Status == "accepted") : 0,
            run.Attempts, updated, visible ? run.ErrorCode : current ? null : "authorizationOrProjectChanged");
    }

    private async Task<ChiefTodayResearchDto?> TodayResearchAsync(ChiefProjectDto project,
        CancellationToken ct)
    {
        // A revoked project is deliberately sanitized in ProjectDtoAsync; do not
        // reveal its research runs through the separate Today projection.
        if (project.Status != "active") return null;
        var run = await db.ChiefResearchRuns.AsNoTracking().Where(x =>
            x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id)
            .OrderByDescending(x => x.RequestedAt).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (run is null) return null;

        var current = await ResearchAuthorityCurrentAsync(run, ct) &&
            await ResearchSourcesCurrentAsync(run, ct);
        var status = run.Status == "cancelled" ? "cancelled" : current ? run.Status : "invalidated";
        string? preview = null;
        if (current && status is "completed" or "partial" &&
            run.ReviewStatus != "dismissed" && run.ArtifactJson is not null)
        {
            try
            {
                var answer = JsonSerializer.Deserialize<ChiefResearchArtifactDto>(run.ArtifactJson)?.Answer;
                if (!string.IsNullOrWhiteSpace(answer))
                    preview = string.Concat(answer.EnumerateRunes().Take(180).Select(x => x.ToString()));
            }
            catch (JsonException) { /* Fail closed on a malformed stored artifact. */ }
        }
        return new(run.WorkspaceId, run.ProjectId, run.Id, status,
            current ? run.ReviewStatus : "pending", run.Attempts,
            run.FinishedAt ?? run.StartedAt ?? run.RequestedAt, preview);
    }

    private async Task<bool> ResearchAuthorityCurrentAsync(ChiefResearchRun run,
        CancellationToken ct) =>
        run.GrantedMembershipVersion is not null && run.GrantedExecutionVersion is not null &&
        await db.Memberships.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.AccountId == run.RequestedByAccountId && x.Active &&
            x.Version == run.GrantedMembershipVersion, ct) &&
        await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x => x.WorkspaceId == run.WorkspaceId &&
            x.ProjectId == run.ProjectId && x.AccountId == run.RequestedByAccountId &&
            x.Version == run.GrantedExecutionVersion && !x.Revoked && x.CanRead &&
            x.CanManage && x.CanExecute && (x.ExpiresAt == null || x.ExpiresAt > Now), ct);

    private async Task<bool> ResearchSourcesCurrentAsync(ChiefResearchRun run,
        CancellationToken ct)
    {
        if (run.Status is "invalidated" or "cancelled") return false;
        var sources = await db.ChiefResearchRunSources.AsNoTracking()
            .Where(x => x.RunId == run.Id).ToArrayAsync(ct);
        if (sources.Length is < 1 or > 3 || sources.Any(x =>
            x.SnapshotUrl is null || x.SnapshotTitle is null || x.SnapshotPublisher is null ||
            x.SnapshotSummary is null || x.SnapshotHash is null ||
            !Validation.ValidUtf16(x.SnapshotSummary) ||
            Validation.Hash(x.SnapshotSummary) != x.SnapshotHash)) return false;
        var sourceIds = sources.Select(x => x.WebsiteId).ToArray();
        var websites = await db.ChiefProjectWebsites.AsNoTracking().Where(x =>
            x.WorkspaceId == run.WorkspaceId && x.ProjectId == run.ProjectId &&
            sourceIds.Contains(x.Id)).ToArrayAsync(ct);
        return sources.All(source => websites.Any(site =>
            site.Id == source.WebsiteId && site.Status == "accepted" &&
            site.Version == source.WebsiteVersion && site.Url == source.SnapshotUrl &&
            site.Title == source.SnapshotTitle && site.Publisher == source.SnapshotPublisher &&
            Validation.Hash(site.Summary) == source.SnapshotHash && intelligence.ApprovedWebsite(site.Url)));
    }

    private async Task<ChiefProjectDto> ProjectDtoAsync(Guid workspaceId, Guid id, CancellationToken ct)
    {
        var p = await db.ChiefProjects.AsNoTracking().SingleOrDefaultAsync(
            x => x.WorkspaceId == workspaceId && x.Id == id, ct) ?? throw EditorialException.Missing();
        var goal = await db.ChiefGoals.AsNoTracking().SingleAsync(
            x => x.WorkspaceId == workspaceId && x.ProjectId == id, ct);
        var plan = await db.ChiefPlanVersions.AsNoTracking().SingleAsync(
            x => x.WorkspaceId == workspaceId && x.ProjectId == id && x.Number == 1, ct);
        var assignments = await db.ChiefAssignments.AsNoTracking().Where(x => x.WorkspaceId == workspaceId && x.ProjectId == id)
            .Select(x => new ChiefAssignmentDto(x.Id, x.WorkspaceId, x.ProjectId, x.Title,
                x.ExpectedOutcome, x.OwnerAccountId, x.Status, x.TimeLimitMinutes,
                x.Result, x.Version, x.ReviewNote, x.ReviewedByAccountId, x.ReviewedAt,
                x.CreatedByAccountId != null)).ToArrayAsync(ct);
        var decision = await db.ChiefDecisions.AsNoTracking().SingleOrDefaultAsync(x =>
            x.WorkspaceId == workspaceId && x.ProjectId == id, ct);
        if (p.Status == "sourceRevoked")
            return new(p.Id, p.WorkspaceId, p.SourceConversationId, "Source removed", "", "", "",
                p.Status, p.Version, assignments.Select(x => x with
                { Title = "", ExpectedOutcome = "", Result = null, ReviewNote = null }).ToArray(), null, "unset", "", null);
        return new(p.Id, p.WorkspaceId, p.SourceConversationId, p.Title, goal.Text, p.Outcome, plan.FirstDayPlan,
            p.Status, p.Version, assignments, p.DueAtUtc, p.DueBasis, p.PriorityReason,
            decision is null ? null : DecisionDto(decision));
    }

    private async Task RequireGrantAsync(Guid actor, Guid workspaceId, Guid projectId, bool execute, CancellationToken ct)
    {
        var grant = await db.ChiefProjectGrants.AsNoTracking().SingleOrDefaultAsync(x =>
            x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor &&
            !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > Now), ct);
        if (grant is null || !grant.CanRead || execute && !grant.CanExecute) throw EditorialException.Missing();
    }

    private async Task RequireManageGrantAsync(Guid actor, Guid workspaceId, Guid projectId, CancellationToken ct)
    {
        var grant = await db.ChiefProjectGrants.AsNoTracking().SingleOrDefaultAsync(x =>
            x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor &&
            !x.Revoked && (x.ExpiresAt == null || x.ExpiresAt > Now), ct);
        if (grant is null || !grant.CanRead || !grant.CanManage) throw EditorialException.Missing();
    }

    private static ChiefDecisionDto DecisionDto(ChiefDecision decision) =>
        new(decision.Id, decision.WorkspaceId, decision.ProjectId, decision.Question,
            JsonSerializer.Deserialize<ChiefDecisionOptionDto[]>(decision.OptionsJson, Json) ?? [],
            decision.Status, decision.Version, decision.ResolvedOptionId, decision.ResolvedAt);

    private static void ValidateOptionId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 40 ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw EditorialException.Invalid("Use a stable decision option ID of at most 40 ASCII characters.");
    }

    private async Task ActiveAccountAsync(Guid actor, CancellationToken ct)
    {
        if (!await db.Accounts.AsNoTracking().AnyAsync(x => x.Id == actor && x.Active, ct))
            throw EditorialException.Missing();
    }

    private async Task<Account> LockAccountAsync(Guid actor, CancellationToken ct) =>
        await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {actor} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();

    private async Task<ChiefConversation> LockConversationAsync(Guid actor, Guid id, CancellationToken ct) =>
        await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {id} AND [OwnerAccountId] = {actor}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();

    private static ChiefAssignmentDto AssignmentDto(ChiefAssignment x) =>
        new(x.Id, x.WorkspaceId, x.ProjectId, x.Title, x.ExpectedOutcome,
            x.OwnerAccountId, x.Status, x.TimeLimitMinutes, x.Result, x.Version,
            x.ReviewNote, x.ReviewedByAccountId, x.ReviewedAt,
            x.CreatedByAccountId is not null);

    private static void ValidatePlan(ChiefPlannerResult result, ChiefPlannerTurn[] turns,
        ChiefPlannerPassage[] passages)
    {
        Validation.Text(result.Provider, "planner", 80);
        Validation.Text(result.PromptVersion, "promptVersion", 80);
        if (result.Proposal is { } proposal)
        {
            if (result.Question is not null) throw new ProviderOutputException("chiefInvalidOutput");
            ValidateProposal(proposal, turns, passages, allowConfirmedDue: false);
        }
        else Validation.Text(result.Question, "question", 1000);
    }

    private static string SafePlannerValidationDetail(EditorialException error)
    {
        // Only fixed validator labels reach telemetry. Never log a model value,
        // source passage, or conversation text when a provider plan is rejected.
        foreach (var field in new[] { "planner", "promptVersion", "question", "firstDayPlan",
            "title", "goal", "outcome", "workspaceSuggestion", "firstAssignment",
            "firstAssignmentOutcome", "priorityReason", "decision question",
            "decision option label", "context" })
            if (error.Message.StartsWith(field + " must be valid text,", StringComparison.Ordinal))
                return "text:" + field;
        return error.Message switch
        {
            "Proposal needs one to three unique candidates." => "candidateShape",
            "Due date and basis must be consistent; only a user correction can confirm a due date." => "dueDateBasis",
            "First action owner must be founder or unassigned." => "firstActionOwner",
            "Decision needs two to four unique options." => "decisionOptions",
            "Use a stable decision option ID of at most 40 ASCII characters." => "decisionOptionId",
            "Use a bounded first assignment and at most ten context items." => "assignmentBounds",
            "Context provenance must refer to a user turn or be inferred/unknown." => "contextProvenance",
            _ => "other"
        };
    }

    private static void ValidateProposal(ChiefProposalDto proposal, ChiefPlannerTurn[] turns,
        ChiefPlannerPassage[] passages, bool allowConfirmedDue)
    {
        if (proposal.Candidates is null || proposal.Candidates.Length is < 1 or > 3 ||
            proposal.Candidates.Any(x => x.Id == Guid.Empty) ||
            proposal.Candidates.Select(x => x.Id).Distinct().Count() != proposal.Candidates.Length)
            throw EditorialException.Invalid("Proposal needs one to three unique candidates.");
        Validation.Text(proposal.FirstDayPlan, "firstDayPlan", 3000);
        foreach (var c in proposal.Candidates)
        {
            Validation.Text(c.Title, "title", 200);
            Validation.Text(c.Goal, "goal", 1000);
            Validation.Text(c.Outcome, "outcome", 1000);
            Validation.Text(c.FirstDayPlan, "firstDayPlan", 3000);
            Validation.Text(c.WorkspaceSuggestion, "workspaceSuggestion", 200);
            Validation.Text(c.FirstAssignment, "firstAssignment", 200);
            Validation.Text(c.FirstAssignmentOutcome, "firstAssignmentOutcome", 1000);
            if (c.PublicSearchQuery is { } query &&
                (query.Length is < 10 or > 300 || query != query.Trim() || query.Any(char.IsControl) ||
                 !Validation.ValidUtf16(query)))
                throw EditorialException.Invalid("A proposed public research query must contain 10 to 300 characters on one line.");
            if (c.DueBasis is not ("unset" or "suggested" or "founderConfirmed") ||
                c.DueBasis == "founderConfirmed" && !allowConfirmedDue ||
                c.DueBasis == "unset" && c.DueAtUtc is not null ||
                c.DueBasis != "unset" && c.DueAtUtc is null ||
                c.DueAtUtc is { } due &&
                (due.Offset != TimeSpan.Zero || due < DateTimeOffset.UtcNow.AddYears(-5) ||
                 due > DateTimeOffset.UtcNow.AddYears(5)))
                throw EditorialException.Invalid("Due date and basis must be consistent; only a user correction can confirm a due date.");
            Validation.Text(c.PriorityReason, "priorityReason", 300, required: false);
            if (c.FirstActionOwner is not ("founder" or "unassigned"))
                throw EditorialException.Invalid("First action owner must be founder or unassigned.");
            if (c.Decision is { } decision)
            {
                Validation.Text(decision.Question, "decision question", 300);
                if (decision.Options is null || decision.Options.Length is < 2 or > 4 ||
                    decision.Options.Any(x => x is null) ||
                    decision.Options.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != decision.Options.Length)
                    throw EditorialException.Invalid("Decision needs two to four unique options.");
                foreach (var option in decision.Options)
                {
                    ValidateOptionId(option.Id);
                    Validation.Text(option.Label, "decision option label", 120);
                }
            }
            if (c.TimeLimitMinutes is < 5 or > 480 || c.Context is null || c.Context.Length > 10)
                throw EditorialException.Invalid("Use a bounded first assignment and at most ten context items.");
            foreach (var item in c.Context)
            {
                Validation.Text(item.Text, "context", 500);
                if (item.Provenance is not ("confirmed" or "inferred" or "unknown" or "selectedSource") ||
                    item.Provenance == "selectedSource" &&
                    (item.UserTurnNumber is not null || item.PlanningPassageId is not { } passageId ||
                     !passages.Any(p => p.Id == passageId &&
                         Validation.Normalize(p.Text).Contains(Validation.Normalize(item.Text), StringComparison.Ordinal))) ||
                    item.Provenance != "selectedSource" && item.PlanningPassageId is not null ||
                    item.Provenance == "confirmed" && item.UserTurnNumber is null ||
                    item.UserTurnNumber is { } number && !turns.Any(t => t.Number == number) ||
                    item.Provenance == "confirmed" && !turns.Any(t =>
                        t.Number == item.UserTurnNumber &&
                        Validation.Normalize(t.Text).Contains(Validation.Normalize(item.Text), StringComparison.Ordinal)))
                    throw EditorialException.Invalid("Context provenance must refer to a user turn or be inferred/unknown.");
            }
        }
    }
}
