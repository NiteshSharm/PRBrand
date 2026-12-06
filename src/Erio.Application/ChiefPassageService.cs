using System.Data;
using System.Text.Json;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefPassageService(EditorialDbContext db, WorkspaceGate gate, TimeProvider clock)
{
    public async Task<ChiefProjectSourcePassageDto> TransferAsync(EditorialActor actor,
        Guid workspaceId, Guid projectId, ChiefProjectSourcePassageRequest request,
        Guid idempotencyKey, CancellationToken ct)
    {
        Validation.Id(workspaceId, "workspaceId");
        Validation.Id(projectId, "projectId");
        Validation.Id(request.ConversationId, "conversationId");
        Validation.Id(request.SourceId, "sourceId");
        Validation.Id(idempotencyKey, "Idempotency-Key");
        if (request.StartOffset < 0 || request.Length is < 1 or > 4000 ||
            request.ExpectedSourceSha256 is null || request.ExpectedSourceSha256.Length != 64 ||
            request.ExpectedSourceSha256.Any(c => !Uri.IsHexDigit(c)))
            throw EditorialException.Invalid("Choose a 1–4000 character passage and the current source SHA-256.");
        var requestHash = Validation.Hash(JsonSerializer.Serialize(new
        {
            workspaceId,
            projectId,
            request.ConversationId,
            request.SourceId,
            request.StartOffset,
            request.Length,
            request.ExpectedSourceSha256
        }));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {actor.AccountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {request.ConversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        _ = await db.Workspaces.FromSqlInterpolated(
            $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        if (!await db.Memberships.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
            x.AccountId == actor.AccountId && x.Active, ct)) throw EditorialException.Missing();
        var project = await db.ChiefProjects.AsNoTracking().SingleOrDefaultAsync(x =>
            x.WorkspaceId == workspaceId && x.Id == projectId && x.Status == "active", ct)
            ?? throw EditorialException.Missing();
        if (project.SourceConversationId != request.ConversationId) throw EditorialException.Missing();
        await RequireGrantAsync(actor.AccountId, workspaceId, projectId, manage: true, ct);
        var source = await db.ChiefSources.FromSqlInterpolated(
            $"SELECT * FROM [ChiefSources] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {request.SourceId} AND [ConversationId] = {request.ConversationId} AND [OwnerAccountId] = {actor.AccountId} AND [DeletedAt] IS NULL")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        if (!string.Equals(source.Sha256, request.ExpectedSourceSha256, StringComparison.Ordinal))
            throw EditorialException.Conflict("staleSource", "The source changed. Review it and select the passage again.");
        var prior = await db.ChiefProjectSourcePassages.AsNoTracking().SingleOrDefaultAsync(x =>
            x.CreatedByAccountId == actor.AccountId && x.IdempotencyKey == idempotencyKey, ct);
        if (prior is not null)
        {
            if (prior.RequestHash != requestHash)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            if (prior.DeletedAt is not null) throw EditorialException.Missing();
            await tx.CommitAsync(ct);
            return Detail(prior, canOpenSource: true);
        }
        if (request.StartOffset > source.ExtractedText.Length ||
            request.Length > source.ExtractedText.Length - request.StartOffset)
            throw EditorialException.Invalid("The passage selection is outside the current source text.");
        var passageText = source.ExtractedText.Substring(request.StartOffset, request.Length);
        if (!Validation.ValidUtf16(passageText) || string.IsNullOrWhiteSpace(passageText))
            throw EditorialException.Invalid("Select a nonempty passage on whole Unicode characters.");
        var now = clock.GetUtcNow();
        var passage = new ChiefProjectSourcePassage
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            ProjectId = projectId,
            ConversationId = request.ConversationId,
            SourceId = request.SourceId,
            CreatedByAccountId = actor.AccountId,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            Text = passageText,
            StartOffset = request.StartOffset,
            Length = request.Length,
            SourceSha256 = source.Sha256,
            CreatedAt = now
        };
        db.ChiefProjectSourcePassages.Add(passage);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            ActorId = actor.AccountId,
            Action = "chief.source.passage.transferred",
            ResourceType = "chiefProjectPassage",
            ResourceId = passage.Id,
            At = now,
            CorrelationId = actor.CorrelationId
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Detail(passage, canOpenSource: true);
    }

    public Task<ChiefProjectSourcePassageDto[]> ListAsync(EditorialActor actor,
        Guid workspaceId, Guid projectId, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Scope, async _ =>
        {
            if (!await db.ChiefProjects.AsNoTracking().AnyAsync(x => x.WorkspaceId == workspaceId &&
                x.Id == projectId && x.Status == "active", ct)) throw EditorialException.Missing();
            await RequireGrantAsync(actor.AccountId, workspaceId, projectId, manage: false, ct);
            var passages = await (from passage in db.ChiefProjectSourcePassages.AsNoTracking()
                                  join source in db.ChiefSources.AsNoTracking() on passage.SourceId equals source.Id
                                  where passage.WorkspaceId == workspaceId && passage.ProjectId == projectId &&
                                      passage.DeletedAt == null && source.DeletedAt == null
                                  orderby passage.CreatedAt, passage.Id
                                  select new { passage, source.OwnerAccountId }).Take(100).ToArrayAsync(ct);
            return passages.Select(x => Detail(x.passage, x.OwnerAccountId == actor.AccountId)).ToArray();
        }, ct);

    private async Task RequireGrantAsync(Guid actor, Guid workspaceId, Guid projectId,
        bool manage, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var authorized = await db.ChiefProjectGrants.AsNoTracking().AnyAsync(x =>
            x.WorkspaceId == workspaceId && x.ProjectId == projectId && x.AccountId == actor &&
            x.CanRead && (!manage || x.CanManage) && !x.Revoked &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct);
        if (!authorized) throw EditorialException.Missing();
    }

    private static ChiefProjectSourcePassageDto Detail(ChiefProjectSourcePassage x, bool canOpenSource) =>
        new(x.Id, x.WorkspaceId, x.ProjectId, x.ConversationId, x.SourceId,
            x.Text, x.StartOffset, x.Length, x.SourceSha256, x.CreatedAt, canOpenSource);
}
