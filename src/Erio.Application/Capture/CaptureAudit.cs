using Erio.Application.Persistence;

namespace Erio.Application.Capture;

internal static class CaptureAudit
{
    public static void Add(EditorialDbContext db, EditorialActor actor, Guid w, Guid e, string action, string type, Guid id) =>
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
