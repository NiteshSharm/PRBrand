using System.Data;
using System.Text.Json;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefPlanningSelectionService(EditorialDbContext db, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ChiefPlanningPassageDto> SelectPassageAsync(EditorialActor actor, Guid conversationId,
        ChiefPlanningPassageRequest request, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        Validation.Id(request.SourceId, "sourceId");
        if (!request.UseInPlanConsent || request.StartOffset < 0 || request.Length is < 1 or > 4000 ||
            request.ExpectedSourceSha256 is null || request.ExpectedSourceSha256.Length != 64 ||
            request.ExpectedSourceSha256.Any(x => !Uri.IsHexDigit(x)))
            throw EditorialException.Invalid("Choose a bounded source passage and explicitly allow its use in this plan.");
        var hash = Validation.Hash(JsonSerializer.Serialize(new { conversationId, request }, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var conversation = await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var prior = await db.ChiefPlanningPassages.AsNoTracking().SingleOrDefaultAsync(x =>
            x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.RequestHash != hash) throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            if (prior.RevokedAt is not null) throw EditorialException.Missing();
            await tx.CommitAsync(ct);
            var origin = await db.ChiefSources.AsNoTracking().Where(x => x.Id == prior.SourceId)
                .Select(x => x.Origin).SingleAsync(ct);
            return Detail(prior, origin);
        }
        Validation.Version(request.ExpectedVersion, conversation.Version);
        RequireEditable(conversation);
        var source = await db.ChiefSources.FromSqlInterpolated(
            $"SELECT * FROM [ChiefSources] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {request.SourceId} AND [ConversationId] = {conversationId} AND [OwnerAccountId] = {actor.AccountId} AND [DeletedAt] IS NULL")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        if (source.Sha256 != request.ExpectedSourceSha256)
            throw EditorialException.Conflict("staleSource", "The source changed. Select the passage again.");
        if (request.StartOffset > source.ExtractedText.Length ||
            request.Length > source.ExtractedText.Length - request.StartOffset)
            throw EditorialException.Invalid("The passage is outside the current source text.");
        var text = source.ExtractedText.Substring(request.StartOffset, request.Length);
        if (!Validation.ValidUtf16(text) || string.IsNullOrWhiteSpace(text))
            throw EditorialException.Invalid("Select a nonempty passage on whole Unicode characters.");
        if (await db.ChiefPlanningPassages.CountAsync(x => x.ConversationId == conversationId &&
            x.RevokedAt == null, ct) >= 10)
            throw EditorialException.Conflict("selectionLimit", "Use at most ten planning passages.");
        var selected = new ChiefPlanningPassage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            OwnerAccountId = actor.AccountId,
            SourceId = source.Id,
            IdempotencyKey = key,
            RequestHash = hash,
            StartOffset = request.StartOffset,
            Length = request.Length,
            SourceSha256 = source.Sha256,
            Text = text,
            SelectedAt = Now
        };
        db.ChiefPlanningPassages.Add(selected);
        Changed(conversation, actor.AccountId, "chief.planning.passage.selected");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Detail(selected, source.Origin);
    }

    public async Task<ChiefPlanningPassageDto[]> ListPassagesAsync(EditorialActor actor, Guid conversationId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var rows = await (from passage in db.ChiefPlanningPassages.AsNoTracking()
                          join source in db.ChiefSources.AsNoTracking() on passage.SourceId equals source.Id
                          where passage.ConversationId == conversationId && passage.OwnerAccountId == actor.AccountId &&
                              passage.RevokedAt == null && source.DeletedAt == null
                          orderby passage.SelectedAt, passage.Id
                          select new { passage, source.Origin }).Take(10).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return rows.Select(x => Detail(x.passage, x.Origin)).ToArray();
    }

    public async Task RevokePassageAsync(EditorialActor actor, Guid conversationId, Guid passageId,
        int expectedVersion, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var conversation = await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var passage = await db.ChiefPlanningPassages.SingleOrDefaultAsync(x => x.Id == passageId &&
            x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId, ct)
            ?? throw EditorialException.Missing();
        if (passage.RevokedAt is not null)
        {
            if (passage.RevocationKey == key && passage.RevocationExpectedVersion == expectedVersion)
            { await tx.CommitAsync(ct); return; }
            if (passage.RevocationKey == key)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different version.");
            throw EditorialException.Missing();
        }
        Validation.Version(expectedVersion, conversation.Version);
        RequireEditable(conversation, allowCommitted: true);
        passage.RevokedAt = Now;
        passage.RevocationKey = key;
        passage.RevocationExpectedVersion = expectedVersion;
        passage.Text = "";
        Changed(conversation, actor.AccountId, "chief.planning.passage.revoked");
        await BlockDependentProjectsAsync(db, actor, passage.SourceId, passage.Id, Now, ct);
        await RedactStoredOutputAsync(db, conversationId, passage.SourceId, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<ChiefCalendarFreeBusyDto> RecordCalendarCheckUnderGuardAsync(EditorialActor actor,
        Guid conversationId, DateTimeOffset start, DateTimeOffset end,
        ChiefCalendarFreeBusyDto result, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A locked Google read transaction is required.");
        var grant = await CurrentCalendarGrantAsync(actor.AccountId, ct);
        var check = new ChiefCalendarCheck
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            OwnerAccountId = actor.AccountId,
            StartUtc = start.ToUniversalTime(),
            EndUtc = end.ToUniversalTime(),
            // Selection only needs to know whether the exact window was free.
            // Never retain raw provider busy intervals in the check ledger.
            BusyJson = result.Busy.Length == 0 ? "[]" : "[1]",
            CheckedAt = result.CheckedAt,
            ExpiresAt = result.CheckedAt.AddMinutes(5),
            GrantConnectedAt = grant.ConnectedAt
        };
        db.ChiefCalendarChecks.Add(check);
        return result with { CheckId = check.Id };
    }

    public async Task<ChiefAvailabilitySelectionDto?> ReplayAvailabilityAsync(EditorialActor actor,
        Guid conversationId, ChiefAvailabilitySelectionRequest request, Guid key, CancellationToken ct)
    {
        ValidateAvailabilityRequest(request);
        var hash = Validation.Hash(JsonSerializer.Serialize(new { conversationId, request }, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var prior = await db.ChiefAvailabilitySelections.AsNoTracking().SingleOrDefaultAsync(x =>
            x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
        if (prior is null) { await tx.CommitAsync(ct); return null; }
        if (prior.RequestHash != hash) throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
        if (prior.RevokedAt is not null) throw EditorialException.Missing();
        if (prior.Kind == "calendar") await CurrentCalendarGrantAsync(actor.AccountId, ct);
        await tx.CommitAsync(ct);
        return Detail(prior);
    }

    public async Task<ChiefAvailabilitySelectionDto> SelectAvailabilityAsync(EditorialActor actor,
        Guid conversationId, ChiefAvailabilitySelectionRequest request, Guid key,
        Guid? freshCheckId, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        ValidateAvailabilityRequest(request);
        var hash = Validation.Hash(JsonSerializer.Serialize(new { conversationId, request }, Json));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var conversation = await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var prior = await db.ChiefAvailabilitySelections.AsNoTracking().SingleOrDefaultAsync(x =>
            x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.RequestHash != hash) throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            if (prior.RevokedAt is not null) throw EditorialException.Missing();
            if (prior.Kind == "calendar") await CurrentCalendarGrantAsync(actor.AccountId, ct);
            await tx.CommitAsync(ct);
            return Detail(prior);
        }
        Validation.Version(request.ExpectedVersion, conversation.Version);
        RequireEditable(conversation);
        DateTimeOffset? checkedAt = null;
        if (request.Kind == "calendar")
        {
            var grant = await CurrentCalendarGrantAsync(actor.AccountId, ct);
            var original = await db.ChiefCalendarChecks.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == request.CalendarCheckId && x.ConversationId == conversationId &&
                x.OwnerAccountId == actor.AccountId, ct) ?? throw EditorialException.Missing();
            var fresh = await db.ChiefCalendarChecks.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == freshCheckId && x.ConversationId == conversationId &&
                x.OwnerAccountId == actor.AccountId, ct) ?? throw EditorialException.Missing();
            if (original.StartUtc != request.StartUtc || original.EndUtc != request.EndUtc ||
                original.ExpiresAt <= Now || fresh.StartUtc != request.StartUtc ||
                fresh.EndUtc != request.EndUtc || fresh.ExpiresAt <= Now ||
                original.GrantConnectedAt != grant.ConnectedAt || fresh.GrantConnectedAt != grant.ConnectedAt)
                throw EditorialException.Conflict("availabilityStale", "Check this Calendar window again.");
            if (original.BusyJson != "[]" || fresh.BusyJson != "[]")
                throw EditorialException.Conflict("availabilityBusy", "This Calendar window is busy. Choose another.");
            checkedAt = fresh.CheckedAt;
        }
        if (await db.ChiefAvailabilitySelections.CountAsync(x => x.ConversationId == conversationId &&
            x.RevokedAt == null, ct) >= 10)
            throw EditorialException.Conflict("selectionLimit", "Use at most ten availability windows.");
        var selected = new ChiefAvailabilitySelection
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            OwnerAccountId = actor.AccountId,
            IdempotencyKey = key,
            RequestHash = hash,
            Kind = request.Kind,
            StartUtc = request.StartUtc,
            EndUtc = request.EndUtc,
            CalendarCheckId = request.Kind == "calendar" ? freshCheckId : null,
            CheckedAt = checkedAt,
            SelectedAt = Now
        };
        db.ChiefAvailabilitySelections.Add(selected);
        Changed(conversation, actor.AccountId, "chief.availability.selected");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Detail(selected);
    }

    public void ValidateAvailabilityRequest(ChiefAvailabilitySelectionRequest request)
    {
        if (!request.UseInPlanConsent || request.Kind is not ("manual" or "calendar") ||
            request.StartUtc.Offset != TimeSpan.Zero || request.EndUtc.Offset != TimeSpan.Zero ||
            request.StartUtc >= request.EndUtc || request.EndUtc - request.StartUtc > TimeSpan.FromDays(7) ||
            request.StartUtc < Now.AddDays(-30) || request.EndUtc > Now.AddDays(365) ||
            request.Kind == "manual" && request.CalendarCheckId is not null ||
            request.Kind == "calendar" && (request.CalendarCheckId is null || !request.CalendarReadConsent))
            throw EditorialException.Invalid("Choose and explicitly consent to one bounded UTC availability window.");
    }

    public async Task<ChiefAvailabilitySelectionDto[]> ListAvailabilityAsync(EditorialActor actor,
        Guid conversationId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var rows = await db.ChiefAvailabilitySelections.AsNoTracking().Where(x =>
            x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId && x.RevokedAt == null)
            .OrderBy(x => x.SelectedAt).ThenBy(x => x.Id).Take(10).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return rows.Select(Detail).ToArray();
    }

    public async Task RevokeAvailabilityAsync(EditorialActor actor, Guid conversationId,
        Guid selectionId, int expectedVersion, Guid key, CancellationToken ct)
    {
        Validation.Id(key, "Idempotency-Key");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var conversation = await LockOwnerAsync(actor.AccountId, conversationId, ct);
        var row = await db.ChiefAvailabilitySelections.SingleOrDefaultAsync(x => x.Id == selectionId &&
            x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId, ct)
            ?? throw EditorialException.Missing();
        if (row.RevokedAt is not null)
        {
            if (row.RevocationKey == key && row.RevocationExpectedVersion == expectedVersion)
            { await tx.CommitAsync(ct); return; }
            if (row.RevocationKey == key)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different version.");
            throw EditorialException.Missing();
        }
        Validation.Version(expectedVersion, conversation.Version);
        RequireEditable(conversation, allowCommitted: true);
        row.RevokedAt = Now;
        row.RevocationKey = key;
        row.RevocationExpectedVersion = expectedVersion;
        Changed(conversation, actor.AccountId, "chief.availability.revoked");
        await BlockDependentAvailabilityProjectsAsync(db, actor, [row.Id], Now, ct);
        await RedactAvailabilityOutputAsync(db, conversationId, [row.Id], ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<ChiefConversation> LockOwnerAsync(Guid accountId, Guid conversationId, CancellationToken ct)
    {
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {accountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        return await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {accountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
    }

    private async Task<ChiefGoogleCapabilityGrant> CurrentCalendarGrantAsync(Guid accountId, CancellationToken ct) =>
        await db.ChiefGoogleCapabilityGrants.AsNoTracking().SingleOrDefaultAsync(x =>
            x.AccountId == accountId && x.Capability == "calendar" &&
            x.GrantedScope == "https://www.googleapis.com/auth/calendar.events.freebusy", ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "Connect Calendar and check availability again.");

    private static void RequireEditable(ChiefConversation conversation, bool allowCommitted = false)
    {
        if ((conversation.Status is "committed" or "sourceRevoked") && !allowCommitted)
            throw EditorialException.Conflict("conversationState", "Wait for planning to finish before changing selections.");
    }

    private void Changed(ChiefConversation conversation, Guid actor, string action)
    {
        if (conversation.Status is "proposed" or "committed" or "planning")
        {
            conversation.Status = conversation.Status == "committed" ? "sourceRevoked" : "plannerFailed";
            conversation.Question = null;
        }
        conversation.Version++;
        conversation.UpdatedAt = Now;
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor,
            ConversationId = conversation.Id,
            Action = action,
            At = Now
        });
    }

    public static async Task BlockDependentProjectsAsync(EditorialDbContext db, EditorialActor actor,
        Guid sourceId, Guid? passageId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = await db.ChiefProjectPlanningLineages.AsNoTracking()
            .Where(x => x.SourceId == sourceId && (passageId == null || x.PlanningPassageId == passageId))
            .Select(x => new { x.WorkspaceId, x.ProjectId }).Distinct().OrderBy(x => x.WorkspaceId)
            .ThenBy(x => x.ProjectId).ToArrayAsync(ct);
        await BlockProjectsAsync(db, actor, ids.Select(x => (x.WorkspaceId, x.ProjectId)).ToArray(), now, ct);
    }

    public static async Task BlockDependentAvailabilityProjectsAsync(EditorialDbContext db, EditorialActor actor,
        Guid[] selectionIds, DateTimeOffset now, CancellationToken ct)
    {
        if (selectionIds.Length == 0) return;
        var ids = await db.ChiefProjectAvailabilityLineages.AsNoTracking()
            .Where(x => selectionIds.Contains(x.AvailabilitySelectionId))
            .Select(x => new { x.WorkspaceId, x.ProjectId }).Distinct().OrderBy(x => x.WorkspaceId)
            .ThenBy(x => x.ProjectId).ToArrayAsync(ct);
        await BlockProjectsAsync(db, actor, ids.Select(x => (x.WorkspaceId, x.ProjectId)).ToArray(), now, ct);
    }

    private static async Task BlockProjectsAsync(EditorialDbContext db, EditorialActor actor,
        (Guid WorkspaceId, Guid ProjectId)[] ids, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var workspaceId in ids.Select(x => x.WorkspaceId).Distinct())
            _ = await db.Workspaces.FromSqlInterpolated(
                $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
                .SingleAsync(ct);
        foreach (var id in ids)
        {
            var project = await db.ChiefProjects.SingleAsync(x => x.WorkspaceId == id.WorkspaceId && x.Id == id.ProjectId, ct);
            if (project.Status == "sourceRevoked") continue;
            project.Status = "sourceRevoked";
            project.Title = "Source removed";
            project.Outcome = "";
            project.PriorityReason = "";
            project.DueAtUtc = null;
            project.DueBasis = "unset";
            project.Version++;
            var goal = await db.ChiefGoals.SingleAsync(x => x.WorkspaceId == id.WorkspaceId &&
                x.ProjectId == id.ProjectId, ct);
            goal.Text = "";
            var plans = await db.ChiefPlanVersions.Where(x => x.WorkspaceId == id.WorkspaceId &&
                x.ProjectId == id.ProjectId).ToArrayAsync(ct);
            foreach (var plan in plans) { plan.FirstDayPlan = ""; plan.ContextJson = "[]"; }
            var assignments = await db.ChiefAssignments.Where(x => x.WorkspaceId == id.WorkspaceId &&
                x.ProjectId == id.ProjectId).ToArrayAsync(ct);
            foreach (var assignment in assignments)
            { assignment.Title = ""; assignment.ExpectedOutcome = ""; assignment.Result = null; assignment.ReviewNote = null; }
            var decision = await db.ChiefDecisions.SingleOrDefaultAsync(x => x.WorkspaceId == id.WorkspaceId &&
                x.ProjectId == id.ProjectId, ct);
            if (decision is not null) { decision.Question = ""; decision.OptionsJson = "[]"; }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = id.WorkspaceId,
                ActorId = actor.AccountId,
                Action = "chief.project.source.revoked",
                ResourceType = "chiefProject",
                ResourceId = id.ProjectId,
                At = now,
                CorrelationId = actor.CorrelationId
            });
        }
    }

    private static async Task RedactStoredOutputAsync(EditorialDbContext db, Guid conversationId,
        Guid sourceId, CancellationToken ct)
    {
        var dependent = await db.ChiefProjectPlanningLineages.AsNoTracking().Where(x => x.SourceId == sourceId)
            .Select(x => x.ProjectId).Distinct().ToArrayAsync(ct);
        await RedactOutputAsync(db, conversationId, dependent, ct);
    }

    public static async Task RedactAvailabilityOutputAsync(EditorialDbContext db, Guid conversationId,
        Guid[] selectionIds, CancellationToken ct)
    {
        var dependent = await db.ChiefProjectAvailabilityLineages.AsNoTracking()
            .Where(x => selectionIds.Contains(x.AvailabilitySelectionId))
            .Select(x => x.ProjectId).Distinct().ToArrayAsync(ct);
        await RedactOutputAsync(db, conversationId, dependent, ct);
    }

    private static async Task RedactOutputAsync(EditorialDbContext db, Guid conversationId,
        Guid[] dependent, CancellationToken ct)
    {
        var proposals = await db.ChiefProposals.Where(x => x.ConversationId == conversationId).ToArrayAsync(ct);
        foreach (var proposal in proposals) proposal.Json = "{}";
        var receipt = await db.ChiefCommitReceipts.SingleOrDefaultAsync(x => x.ConversationId == conversationId, ct);
        if (receipt is null) return;
        var previous = JsonSerializer.Deserialize<ChiefCommitDto>(receipt.ResultJson, Json);
        if (previous is null) return;
        receipt.ResultJson = JsonSerializer.Serialize(previous with
        {
            Projects = previous.Projects.Select(x => dependent.Contains(x.Id) ? x with
            {
                Title = "Source removed",
                Goal = "",
                Outcome = "",
                FirstDayPlan = "",
                PriorityReason = "",
                DueAtUtc = null,
                DueBasis = "unset",
                Decision = null,
                Status = "sourceRevoked",
                Assignments = x.Assignments.Select(a => a with
                { Title = "", ExpectedOutcome = "", Result = null, ReviewNote = null }).ToArray()
            } : x).ToArray()
        }, Json);
    }

    private static ChiefPlanningPassageDto Detail(ChiefPlanningPassage x, string sourceOrigin = "unknown") =>
        new(x.Id, x.ConversationId, x.SourceId, x.Text, x.StartOffset, x.Length,
            x.SourceSha256, x.SelectedAt, sourceOrigin);
    private static ChiefAvailabilitySelectionDto Detail(ChiefAvailabilitySelection x) =>
        new(x.Id, x.ConversationId, x.Kind, x.StartUtc, x.EndUtc, x.CheckedAt, x.SelectedAt);
}
