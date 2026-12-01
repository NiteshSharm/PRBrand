namespace Erio.Application.Persistence;

// Deliberate user-entered effort, not inferred from elapsed time or audit text.
public sealed class ActiveTime
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid DraftId { get; set; }
    public Guid ActorId { get; set; }
    public int Minutes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class PilotMetric
{
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public string Key { get; set; } = "";
    public decimal? Target { get; set; }
    public decimal? Observed { get; set; }
    public string Note { get; set; } = "";
    public Guid ActorId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int Version { get; set; } = 1;
}
