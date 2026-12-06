using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed class ChiefConversationWebsiteService(
    EditorialDbContext db, IntelligenceRuntime runtime, ICuratedFeedReader reader,
    TimeProvider clock)
{
    public async Task<ChiefConversationWebsiteDto> FetchAsync(EditorialActor actor,
        Guid conversationId, ChiefConversationWebsiteRequest request, Guid key,
        CancellationToken ct)
    {
        Validation.Id(conversationId, "conversationId");
        Validation.Id(key, "Idempotency-Key");
        if (string.IsNullOrWhiteSpace(request.Url) || request.Url.Length > 2000 ||
            !Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
            throw EditorialException.Invalid("Enter a valid website URL.");
        var url = uri.AbsoluteUri;
        var hash = Validation.Hash($"chiefConversationWebsite|{conversationId:D}|{url}");
        ChiefConversationWebsite website;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockOwnerAsync(actor, conversationId, ct);
            if (!request.FetchConsent)
                throw EditorialException.Invalid("Confirm this conversation's website fetch before continuing.");
            runtime.Require();
            if (!runtime.Approved(url))
                throw EditorialException.Invalid("Enter an HTTPS website on the operator-approved host list, without credentials or a fragment.");
            var prior = await db.ChiefConversationWebsites.SingleOrDefaultAsync(x =>
                x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != hash)
                    throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different website request.");
                await tx.CommitAsync(ct);
                return Dto(prior);
            }
            if (await db.ChiefConversationWebsites.CountAsync(x =>
                x.ConversationId == conversationId && x.Status != "dismissed", ct) >= 50)
                throw EditorialException.Conflict("websiteLimit", "This conversation can hold at most 50 website reviews.");
            website = new ChiefConversationWebsite
            {
                Id = Guid.NewGuid(),
                ConversationId = conversationId,
                OwnerAccountId = actor.AccountId,
                IdempotencyKey = key,
                RequestHash = hash,
                Url = url,
                RequestedAt = clock.GetUtcNow()
            };
            db.ChiefConversationWebsites.Add(website);
            Audit(actor, conversationId, "chief.website.conversation.fetch.requested");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        FeedResult? result = null;
        string? failure = null;
        try
        {
            result = await reader.ReadAsync(uri, uri.Host, ct);
            if (result?.Articles is not { Count: 1 } || result.Warnings is null ||
                result.Articles[0] is not { } article ||
                string.IsNullOrWhiteSpace(article.Title) || article.Title.Length > 300 ||
                string.IsNullOrWhiteSpace(article.Summary) || article.Summary.Length > 4000 ||
                !Validation.ValidUtf16(article.Title) || !Validation.ValidUtf16(article.Summary) ||
                article.CanonicalUrl.Length > 2000 ||
                JsonSerializer.Serialize(result.Warnings).Length > 1000 ||
                !result.Warnings.Contains("websitePageRequiresReview", StringComparer.Ordinal) ||
                !runtime.Approved(article.CanonicalUrl))
                failure = "websitePageRequired";
        }
        catch (ProviderFailureException ex) { failure = ex.Code; }
        catch (ProviderOutputException ex) { failure = ex.Code; }

        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockOwnerAsync(actor, conversationId, ct);
            website = await db.ChiefConversationWebsites.SingleAsync(x =>
                x.Id == website.Id && x.ConversationId == conversationId, ct);
            if (website.Status == "fetching")
            {
                if (failure is null && result is { Articles.Count: 1 })
                {
                    website.Url = result.Articles[0].CanonicalUrl;
                    website.Title = result.Articles[0].Title;
                    website.Text = result.Articles[0].Summary;
                    website.WarningsJson = JsonSerializer.Serialize(result.Warnings);
                    website.Status = "pendingReview";
                    Audit(actor, conversationId, "chief.website.conversation.reviewReady");
                }
                else
                {
                    website.Status = "failed";
                    website.ErrorCode = failure ?? "websiteReadFailed";
                    Audit(actor, conversationId, "chief.website.conversation.fetch.failed");
                }
                website.Version++;
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        return Dto(website);
    }

    public async Task<ChiefConversationWebsiteDto[]> ListAsync(EditorialActor actor,
        Guid conversationId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerAsync(actor, conversationId, ct);
        var rows = await db.ChiefConversationWebsites.AsNoTracking().Where(x =>
            x.ConversationId == conversationId && x.OwnerAccountId == actor.AccountId)
            .OrderByDescending(x => x.RequestedAt).Take(50).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return rows.Select(Dto).ToArray();
    }

    public async Task<ChiefConversationWebsiteDto> ReviewAsync(EditorialActor actor,
        Guid conversationId, Guid websiteId, ChiefConversationWebsiteReviewRequest request,
        Guid key, CancellationToken ct)
    {
        Validation.Id(websiteId, "websiteId");
        Validation.Id(key, "Idempotency-Key");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockOwnerAsync(actor, conversationId, ct);
        var website = await db.ChiefConversationWebsites.SingleOrDefaultAsync(x =>
            x.Id == websiteId && x.ConversationId == conversationId &&
            x.OwnerAccountId == actor.AccountId, ct) ?? throw EditorialException.Missing();
        if (website.ReviewKey == key)
        {
            if (website.ReviewAccepted != request.Accept)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for a different review.");
            await tx.CommitAsync(ct);
            return Dto(website);
        }
        Validation.Version(request.ExpectedVersion, website.Version);
        if (website.Status != "pendingReview")
            throw EditorialException.Conflict("websiteState", "Only a fetched page awaiting review can be accepted or dismissed.");
        if (request.Accept)
        {
            runtime.Require();
            if (!runtime.Approved(website.Url))
                throw EditorialException.Conflict("websiteNotApproved", "The website host is no longer approved; fetch a current source.");
            if (await db.ChiefSources.CountAsync(x => x.ConversationId == conversationId &&
                x.OwnerAccountId == actor.AccountId && x.DeletedAt == null, ct) >= 50)
                throw EditorialException.Conflict("sourceLimit", "Delete a private source before accepting another website.");
            var bytes = Encoding.UTF8.GetBytes(website.Text);
            var title = website.Title.Length <= 200 ? website.Title : website.Title[..200];
            if (!Validation.ValidUtf16(title)) title = title[..^1];
            var source = new ChiefSource
            {
                Id = Guid.NewGuid(),
                ConversationId = conversationId,
                OwnerAccountId = actor.AccountId,
                IdempotencyKey = Guid.NewGuid(),
                RequestHash = website.RequestHash,
                FileName = title,
                MediaType = "text/plain",
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                Origin = "website",
                ProviderResourceId = website.Url,
                ExtractedText = website.Text,
                CreatedAt = clock.GetUtcNow()
            };
            db.ChiefSources.Add(source);
            website.SourceId = source.Id;
            website.Status = "accepted";
            website.Text = "";
            Audit(actor, conversationId, "chief.website.conversation.accepted.private");
        }
        else
        {
            website.Text = "";
            website.Status = "dismissed";
            Audit(actor, conversationId, "chief.website.conversation.dismissed");
        }
        website.ReviewKey = key;
        website.ReviewAccepted = request.Accept;
        website.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Dto(website);
    }

    private async Task LockOwnerAsync(EditorialActor actor, Guid conversationId, CancellationToken ct)
    {
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {actor.AccountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
    }

    private void Audit(EditorialActor actor, Guid conversationId, string action) =>
        db.ChiefAccountAudits.Add(new ChiefAccountAudit
        {
            Id = Guid.NewGuid(),
            AccountId = actor.AccountId,
            ConversationId = conversationId,
            Action = action,
            At = clock.GetUtcNow()
        });

    private static ChiefConversationWebsiteDto Dto(ChiefConversationWebsite website) =>
        new(website.Id, website.ConversationId, website.Url, website.Title,
            website.Text, JsonSerializer.Deserialize<string[]>(website.WarningsJson) ?? [],
            website.Status, website.ErrorCode, website.SourceId, website.Version,
            website.RequestedAt);
}
