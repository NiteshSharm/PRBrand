namespace Erio.Application;

public sealed partial class EditorialService
{
    internal Task InvalidateEvidenceUnderGuardAsync(
        EditorialActor actor, Guid workspaceId, Guid executiveId,
        Guid[] sourceIds, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Evidence invalidation requires an authorized workspace transaction.");
        return InvalidateAsync(actor, workspaceId, executiveId, sourceIds, cancellationToken);
    }
}
