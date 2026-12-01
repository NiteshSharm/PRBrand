using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    public Task<InsightDto[]> InsightsAsync(EditorialActor actor, Guid w, Guid e, string? search, string? topic, string? status, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Private, async _ =>
        {
            if (search is not null) Validation.Text(search, "search", 200, false);
            if (topic is not null) Validation.Text(topic, "topic", 100, false);
            if (status is not null && status != "private") throw EditorialException.Invalid("The supported insight status is private.");
            var q = db.Insights.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Status != "deleted");
            if (!string.IsNullOrEmpty(search)) q = q.Where(x => x.Text.Contains(search) || x.Context.Contains(search));
            if (!string.IsNullOrEmpty(topic)) q = q.Where(x => x.Topic == topic);
            return (await q.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(InsightDto).ToArray();
        }, ct);

    public Task<InsightDto> CreateInsightAsync(EditorialActor actor, Guid w, Guid e, CreateInsightRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, _ =>
        {
            ValidateInsight(r.Text, r.Context, r.Topic);
            Validation.Text(r.Speaker, "speaker", 200); Validation.Text(r.Source, "source", 500);
            Validation.Date(r.SourceDate);
            var insight = new Insight
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                Text = r.Text,
                Speaker = r.Speaker,
                Context = r.Context,
                Source = r.Source,
                SourceDate = r.SourceDate.ToUniversalTime(),
                Topic = r.Topic,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Insights.Add(insight);
            Audit(actor, w, e, "insight.created.private", "insight", insight.Id);
            return Task.FromResult(InsightDto(insight));
        }, ct);

    public Task<InsightDto> CorrectInsightAsync(EditorialActor actor, Guid w, Guid e, Guid id, CorrectInsightRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var insight = await FindInsightAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, insight.Version);
            ValidateInsight(r.Text, r.Context, r.Topic);
            insight.Text = r.Text; insight.Context = r.Context; insight.Topic = r.Topic; insight.Version++;
            await SupersedeAsync(actor, w, e, id, false, ct);
            Audit(actor, w, e, "insight.corrected", "insight", id);
            return InsightDto(insight);
        }, ct);

    public async Task<bool> DeleteInsightAsync(EditorialActor actor, Guid w, Guid e, Guid id, VersionRequest r, CancellationToken ct)
    {
        await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var insight = await FindInsightAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, insight.Version);
            insight.Status = "deleted"; insight.Text = ""; insight.Context = ""; insight.Speaker = ""; insight.Source = ""; insight.Topic = "";
            insight.Version++;
            await SupersedeAsync(actor, w, e, id, true, ct);
            await captureErasure.TombstoneAcceptedInsightAsync(w, e, id, ct);
            Audit(actor, w, e, "insight.deleted", "insight", id);
            return true;
        }, ct);
        if (!await captureErasure.PurgeAcceptedInsightAudioAsync(w, e, id, ct))
            throw new EditorialException(503, "audioPurgePending",
                "The insight and related capture are tombstoned. Physical audio deletion is pending worker retry; external retention may apply.");
        return true;
    }

    public Task<ExcerptDto[]> ExcerptsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Private, async _ =>
            (await db.Excerpts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                db.Insights.Any(i => i.WorkspaceId == w && i.ExecutiveId == e && i.Id == x.InsightId && i.Status != "deleted"))
                .OrderBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(ExcerptDto).ToArray(), ct);

    public Task<ExcerptDto> CreateExcerptAsync(EditorialActor actor, Guid w, Guid e, CreateExcerptRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var insight = await FindInsightAsync(w, e, r.InsightId, ct);
            Validation.Version(r.InsightVersion, insight.Version);
            Validation.Text(r.PublicContext, "publicContext", 1000, false);
            if (r.Start < 0 || r.Length < 1 || r.Length > 8000 || r.Start > insight.Text.Length - r.Length)
                throw EditorialException.Invalid("start/length must select 1–8000 UTF-16 characters within the selected insight revision.");
            var text = insight.Text.Substring(r.Start, r.Length);
            if (!Validation.ValidUtf16(text)) throw EditorialException.Invalid("Excerpt boundaries cannot split a Unicode surrogate pair.");
            var excerpt = new Excerpt
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                InsightId = insight.Id,
                InsightVersion = insight.Version,
                Text = text,
                Speaker = insight.Speaker,
                Source = insight.Source,
                SourceDate = insight.SourceDate,
                Topic = insight.Topic,
                PublicContext = r.PublicContext
            };
            db.Excerpts.Add(excerpt);
            Audit(actor, w, e, "excerpt.created.private", "excerpt", excerpt.Id);
            return ExcerptDto(excerpt);
        }, ct);

    public Task<PublicExcerptDto[]> EligibleExcerptsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
            (await EligibleExcerpts(w, e).OrderBy(x => x.Id).Take(100).ToArrayAsync(ct))
                .Select(x => new PublicExcerptDto(x.Id, x.ExecutiveId, x.Revision, x.Text, x.Speaker, x.Source, x.SourceDate, x.Topic, x.PublicContext))
                .ToArray(), ct);

    public Task<ExcerptDto> ClearanceAsync(EditorialActor actor, Guid w, Guid e, Guid id, ClearanceRequest r, bool clear, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Clear, async _ =>
        {
            var excerpt = await db.Excerpts.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id, ct)
                ?? throw EditorialException.Missing();
            Validation.Version(r.ExpectedVersion, excerpt.Version);
            Validation.Text(r.Reason, "reason", 1000);
            var insight = await FindInsightAsync(w, e, excerpt.InsightId, ct);
            if (clear && (excerpt.Superseded || excerpt.InsightVersion != insight.Version))
                throw EditorialException.Conflict("supersededExcerpt", "Create and review a new exact excerpt from the current insight.");
            if (excerpt.Cleared == clear)
                throw EditorialException.Conflict("invalidTransition", clear ? "This excerpt is already cleared." : "This excerpt is not currently cleared.");
            excerpt.Cleared = clear; excerpt.Version++;
            db.ClearanceEvents.Add(new ClearanceEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExcerptId = id,
                Revision = excerpt.Revision,
                Action = clear ? "cleared" : "revoked",
                ActorId = actor.AccountId,
                Reason = r.Reason,
                At = DateTimeOffset.UtcNow
            });
            if (!clear) await InvalidateAsync(actor, w, e, [id], ct);
            Audit(actor, w, e, clear ? "excerpt.cleared.public" : "excerpt.revoked.externalCopiesMayExist", "excerpt", id);
            return ExcerptDto(excerpt);
        }, ct);

    public Task<ClearanceEventDto[]> ClearanceHistoryAsync(EditorialActor actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Private, async _ =>
        {
            if (!await db.Excerpts.AnyAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id, ct))
                throw EditorialException.Missing();
            return await db.ClearanceEvents.Where(x => x.WorkspaceId == w && x.ExcerptId == id)
                .OrderByDescending(x => x.At).Take(100)
                .Select(x => new ClearanceEventDto(x.Id, x.ExcerptId, x.Revision, x.Action, x.ActorId, x.Reason, x.At)).ToArrayAsync(ct);
        }, ct);

    private IQueryable<Excerpt> EligibleExcerpts(Guid w, Guid e) =>
        db.Excerpts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Cleared && !x.Superseded &&
            db.Insights.Any(i => i.WorkspaceId == w && i.ExecutiveId == e && i.Id == x.InsightId && i.Status != "deleted" && i.Version == x.InsightVersion));

    private async Task<Insight> FindInsightAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.Insights.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id && x.Status != "deleted", ct)
            ?? throw EditorialException.Missing();

    private async Task SupersedeAsync(EditorialActor actor, Guid w, Guid e, Guid insightId, bool delete, CancellationToken ct)
    {
        var excerpts = await db.Excerpts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.InsightId == insightId).ToArrayAsync(ct);
        foreach (var x in excerpts)
        {
            x.Cleared = false; x.Superseded = true; x.Version++;
            if (delete) { x.Text = ""; x.PublicContext = ""; x.Source = ""; x.Speaker = ""; x.Topic = ""; }
            db.ClearanceEvents.Add(new ClearanceEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExcerptId = x.Id,
                Revision = x.Revision,
                ActorId = actor.AccountId,
                Action = delete ? "deleted" : "superseded",
                Reason = "The source insight changed; clearance is no longer valid.",
                At = DateTimeOffset.UtcNow
            });
            Audit(actor, w, e, "excerpt.clearanceInvalidated", "excerpt", x.Id);
        }
        var sources = excerpts.Select(x => x.Id).Append(insightId).ToArray();
        await InvalidateAsync(actor, w, e, sources, ct);
        if (delete) await EraseDerivedPayloadsUnderGuardAsync(actor, w, e, sources, ct);
    }

    private static void ValidateInsight(string text, string context, string topic)
    {
        Validation.Text(text, "text", 50000); Validation.Text(context, "context", 4000, false); Validation.Text(topic, "topic", 100, false);
    }
    private static InsightDto InsightDto(Insight x) => new(x.Id, x.ExecutiveId, x.Text, x.Speaker, x.Context, x.Source, x.SourceDate, x.Topic, x.Status, x.Version, x.CreatedAt);
    private static ExcerptDto ExcerptDto(Excerpt x) => new(x.Id, x.ExecutiveId, x.InsightId, x.Revision, x.Text, x.Speaker, x.Source, x.SourceDate, x.Topic, x.PublicContext, x.Cleared, x.Superseded, x.Version);
}
