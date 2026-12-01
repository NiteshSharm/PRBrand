namespace Erio.Application.Persistence;

public sealed class Source
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string UrlHash { get; set; } = "";
    public int Quality { get; set; }
    public string TopicsJson { get; set; } = "[]";
    public int FrequencyMinutes { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastScheduledSlot { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string? LastErrorCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Opportunity
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid SignalId { get; set; }
    public int SignalVersion { get; set; }
    public Guid ExcerptId { get; set; }
    public int ExcerptVersion { get; set; }
    public string Title { get; set; } = "";
    public string Connection { get; set; } = "";
    public string Stakeholder { get; set; } = "";
    public string QuestionsJson { get; set; } = "[]";
    public string Status { get; set; } = "new";
    public DateTimeOffset? DeferredUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int Version { get; set; } = 1;
}
