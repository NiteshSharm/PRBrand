namespace Erio.Application.Persistence;

// Capture is deliberately separate from the knowledge library. Completion is
// reviewable; only the explicit, single-use acceptance command creates an insight.
public sealed class Interview
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public string Status { get; set; } = "active";
    public int CurrentQuestionIndex { get; set; }
    public string QuestionsJson { get; set; } = "[]";
    public string TurnsJson { get; set; } = "[]";
    public string Transcript { get; set; } = "";
    public string? SuggestedInsight { get; set; }
    public string? SuggestedPositioning { get; set; }
    public string? SuggestionJson { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string PromptVersion { get; set; } = "interview-followup-v1/profile-extraction-v1";
    public Guid? AcceptedInsightId { get; set; }
    public DateTimeOffset ConsentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Recording
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string Status { get; set; } = "uploading";
    public string? Transcript { get; set; }
    public bool TranscriptReviewed { get; set; }
    public string Provider { get; set; } = "";
    public string? ErrorCode { get; set; }
    public Guid? AcceptedInsightId { get; set; }
    public bool AudioPurgePending { get; set; }
    public DateTimeOffset ConsentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}
