using Erio.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Intelligence;

internal static class IntelligenceData
{
    public static IQueryable<Excerpt> EligibleExcerpts(EditorialDbContext db, Guid w, Guid e) =>
        db.Excerpts.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Cleared && !x.Superseded &&
            db.Insights.Any(i => i.WorkspaceId == w && i.ExecutiveId == e && i.Id == x.InsightId &&
                i.Status != "deleted" && i.Version == x.InsightVersion));

    public static IQueryable<Opportunity> EligibleOpportunities(EditorialDbContext db, Guid w, Guid e) =>
        db.Opportunities.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            db.Signals.Any(s => s.WorkspaceId == w && s.ExecutiveId == e && s.Id == x.SignalId && s.Version == x.SignalVersion) &&
            EligibleExcerpts(db, w, e).Any(ex => ex.Id == x.ExcerptId && ex.Version == x.ExcerptVersion));

    public static void Audit(EditorialDbContext db, EditorialActor actor, Guid w, Guid e, string action, string type, Guid id) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            WorkspaceId = w,
            ExecutiveId = e,
            ActorId = actor.AccountId,
            Action = action,
            ResourceType = type,
            ResourceId = id,
            At = DateTimeOffset.UtcNow,
            CorrelationId = actor.CorrelationId[..Math.Min(actor.CorrelationId.Length, 100)]
        });
}
