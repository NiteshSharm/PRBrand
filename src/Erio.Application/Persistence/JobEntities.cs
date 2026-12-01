namespace Erio.Application.Persistence;

// SQL is the authoritative queue and result ledger. Payloads are private, never
// queue messages or DTOs. Tombstoning erases payloads but retains deduplication.
public sealed class BackgroundJob
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public string Kind { get; set; } = "";
    public Guid ResourceId { get; set; }
    public int ResourceVersion { get; set; }
    public string? InputPayload { get; set; }
    public string Status { get; set; } = "queued";
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public bool Recoverable { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? ErrorCode { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public Guid? LeaseToken { get; set; }
    public long LeaseEpoch { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? PurgedAt { get; set; }
    public Guid? ResultVersionId { get; set; }
    public bool NotificationPending { get; set; }
    public int NotificationAttempts { get; set; }
    public string? NotificationErrorCode { get; set; }
    public DateTimeOffset? NotificationNextAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class JobCommandReceipt
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public Guid JobId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string Operation { get; set; } = "";
    public string Fingerprint { get; set; } = "";
}
