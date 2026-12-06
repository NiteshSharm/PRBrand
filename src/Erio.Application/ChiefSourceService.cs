using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefSourceService(EditorialDbContext db, ChiefService chief, TimeProvider clock)
{
    public async Task<ChiefSourceDto> ImportAsync(EditorialActor actor, Guid conversationId,
        Guid key, string fileName, string mediaType, byte[] bytes, CancellationToken ct,
        string origin = "upload", string? providerResourceId = null)
    {
        Validation.Id(key, "Idempotency-Key");
        if (origin is not ("upload" or "googleDrive") ||
            origin == "googleDrive" && string.IsNullOrWhiteSpace(providerResourceId) ||
            origin == "upload" && providerResourceId is not null)
            throw EditorialException.Invalid("Choose a valid source origin.");
        await chief.GetAsync(actor, conversationId, ct);
        if (bytes.Length is < 1 or > ChiefDocumentExtractor.MaximumBytes)
            throw EditorialException.Invalid("Choose one document no larger than 2 MiB.");
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var requestHash = Validation.Hash($"{conversationId:D}\n{origin}\n{providerResourceId}\n{fileName}\n{mediaType}\n{digest}");
        var extracted = ChiefDocumentExtractor.Extract(fileName, mediaType, bytes);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {actor.AccountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        if (origin == "googleDrive" &&
            (!await db.ChiefGoogleConnections.AnyAsync(x => x.AccountId == actor.AccountId, ct) ||
             !await db.ChiefGoogleDriveSelections.AnyAsync(x => x.AccountId == actor.AccountId &&
                 x.ConversationId == conversationId && x.FileId == providerResourceId, ct)))
            throw EditorialException.Missing();
        var prior = await db.ChiefSources.AsNoTracking().SingleOrDefaultAsync(
            x => x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.DeletedAt is not null)
                throw EditorialException.Conflict("sourceDeleted", "A deleted source cannot be restored by retrying its upload.");
            if (prior.RequestHash != requestHash)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            await tx.CommitAsync(ct);
            return Detail(prior);
        }
        if (await db.ChiefSources.CountAsync(x => x.ConversationId == conversationId &&
            x.OwnerAccountId == actor.AccountId && x.DeletedAt == null, ct) >= 50)
            throw EditorialException.Conflict("sourceLimit", "A conversation can hold at most 50 active private sources. Delete one before uploading another.");
        var source = new ChiefSource
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            OwnerAccountId = actor.AccountId,
            IdempotencyKey = key,
            RequestHash = requestHash,
            FileName = extracted.FileName,
            MediaType = extracted.MediaType,
            Sha256 = digest,
            Origin = origin,
            ProviderResourceId = providerResourceId,
            ExtractedText = extracted.Text,
            CreatedAt = clock.GetUtcNow()
        };
        db.ChiefSources.Add(source);
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor.AccountId,
            ConversationId = conversationId,
            Action = "chief.source.imported.private",
            At = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Detail(source);
    }

    public async Task<ChiefSourceSummaryDto[]> ListAsync(EditorialActor actor, Guid conversationId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerScopeAsync(actor.AccountId, conversationId, ct);
        var result = await db.ChiefSources.AsNoTracking()
            .Where(x => x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt).Take(50)
            .Select(x => new ChiefSourceSummaryDto(x.Id, x.ConversationId, x.FileName,
                x.MediaType, x.Sha256, x.ExtractedText.Length, x.CreatedAt,
                x.Origin, x.ProviderResourceId)).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<ChiefSourceDto> GetAsync(EditorialActor actor, Guid conversationId, Guid sourceId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerScopeAsync(actor.AccountId, conversationId, ct);
        var source = await db.ChiefSources.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == sourceId && x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId &&
            x.DeletedAt == null, ct) ?? throw EditorialException.Missing();
        await tx.CommitAsync(ct);
        return Detail(source);
    }

    public async Task DeleteAsync(EditorialActor actor, Guid conversationId, Guid sourceId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {actor.AccountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        var conversation = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        var source = await db.ChiefSources.SingleOrDefaultAsync(x => x.Id == sourceId &&
            x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId && x.DeletedAt == null, ct)
            ?? throw EditorialException.Missing();
        var planningPassages = await db.ChiefPlanningPassages.Where(x =>
            x.SourceId == sourceId && x.ConversationId == conversationId && x.RevokedAt == null).ToArrayAsync(ct);
        // Project reads lock their workspace. Lock every affected workspace in a
        // stable order before erasing passages, so deletion cannot overtake a read.
        var directWorkspaceIds = await db.ChiefProjectSourcePassages.AsNoTracking()
            .Where(x => x.SourceId == sourceId && x.DeletedAt == null)
            .Select(x => x.WorkspaceId).Distinct().ToArrayAsync(ct);
        var planningWorkspaceIds = await db.ChiefProjectPlanningLineages.AsNoTracking()
            .Where(x => x.SourceId == sourceId).Select(x => x.WorkspaceId).Distinct().ToArrayAsync(ct);
        foreach (var workspaceId in directWorkspaceIds.Concat(planningWorkspaceIds).Distinct().Order())
            _ = await db.Workspaces.FromSqlInterpolated(
                $"SELECT * FROM [Workspaces] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {workspaceId}")
                .SingleAsync(ct);
        var passages = await db.ChiefProjectSourcePassages.Where(x =>
            x.SourceId == sourceId && x.DeletedAt == null).ToArrayAsync(ct);
        foreach (var passage in passages)
        {
            passage.Text = "";
            passage.SourceSha256 = "";
            passage.DeletedAt = clock.GetUtcNow();
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = passage.WorkspaceId,
                ActorId = actor.AccountId,
                Action = "chief.source.passage.revoked",
                ResourceType = "chiefProjectPassage",
                ResourceId = passage.Id,
                At = clock.GetUtcNow(),
                CorrelationId = actor.CorrelationId
            });
        }
        if (planningPassages.Length > 0)
        {
            await ChiefPlanningSelectionService.BlockDependentProjectsAsync(db, actor, sourceId,
                null, clock.GetUtcNow(), ct);
            foreach (var selected in planningPassages)
            {
                selected.Text = "";
                selected.SourceSha256 = "";
                selected.RevokedAt = clock.GetUtcNow();
            }
            conversation.Version++;
            conversation.UpdatedAt = clock.GetUtcNow();
            conversation.Status = conversation.Status == "committed" ? "sourceRevoked" : "plannerFailed";
            conversation.Question = null;
            var proposals = await db.ChiefProposals.Where(x => x.ConversationId == conversationId).ToArrayAsync(ct);
            foreach (var proposal in proposals) proposal.Json = "{}";
            var receipt = await db.ChiefCommitReceipts.SingleOrDefaultAsync(x => x.ConversationId == conversationId, ct);
            if (receipt is not null)
            {
                var previous = JsonSerializer.Deserialize<ChiefCommitDto>(receipt.ResultJson,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (previous is not null)
                {
                    var dependent = await db.ChiefProjectPlanningLineages.AsNoTracking()
                        .Where(x => x.SourceId == sourceId).Select(x => x.ProjectId).Distinct().ToArrayAsync(ct);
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
                    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                }
            }
        }
        source.ExtractedText = "";
        source.FileName = "";
        source.MediaType = "";
        source.Sha256 = "";
        source.RequestHash = "";
        source.ProviderResourceId = null;
        source.DeletedAt = clock.GetUtcNow();
        var websiteFetches = await db.ChiefConversationWebsites.Where(x =>
            x.ConversationId == conversationId && x.SourceId == sourceId).ToArrayAsync(ct);
        foreach (var website in websiteFetches)
        {
            website.Url = "";
            website.Title = "";
            website.Text = "";
            website.WarningsJson = "[]";
            website.Status = "sourceDeleted";
            website.Version++;
        }
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor.AccountId,
            ConversationId = conversationId,
            Action = "chief.source.deleted.private",
            At = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static ChiefSourceDto Detail(ChiefSource source) =>
        new(source.Id, source.ConversationId, source.FileName, source.MediaType,
            source.Sha256, source.ExtractedText, source.CreatedAt,
            source.Origin, source.ProviderResourceId);

    private async Task LockOwnerScopeAsync(Guid accountId, Guid conversationId, CancellationToken ct)
    {
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {accountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {accountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
    }
}
