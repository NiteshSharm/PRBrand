using System.Text.Json.Serialization;

namespace Erio.Contracts;

public sealed record OrganizationDto(Guid Id, string Name, int Version);
public sealed record CreateOrganizationRequest(string Name);
public sealed record CreateWorkspaceRequest(Guid OrganizationId, string Name);
public sealed record MemberDto(
    AccountDto Account, IReadOnlyList<WorkspaceRole> Roles,
    IReadOnlyList<Guid> ExecutiveIds, int Version)
{
    [JsonRequired]
    public IReadOnlyList<ScopedRoleGrantDto> ScopedGrants { get; init; } = [];
    [JsonRequired]
    public bool Active { get; init; } = true;
}
public sealed record ScopedRoleGrantDto(
    Guid ExecutiveId, IReadOnlyList<WorkspaceRole> Roles, bool PrivateReference);
public sealed record ScopedRoleGrantRequest(
    Guid ExecutiveId, IReadOnlyList<WorkspaceRole> Roles);
public sealed record UpdateMemberRequest(
    int ExpectedVersion, IReadOnlyList<WorkspaceRole> Roles,
    IReadOnlyList<Guid> ExecutiveIds)
{
    public IReadOnlyList<ScopedRoleGrantRequest>? ScopedGrants { get; init; }
    public bool? Active { get; init; }
}
public sealed record InvitationDto(
    Guid Id, string Email, IReadOnlyList<WorkspaceRole> Roles,
    IReadOnlyList<Guid> ExecutiveIds, DateTimeOffset ExpiresAt,
    string Status, int Version)
{
    [JsonRequired]
    public IReadOnlyList<ScopedRoleGrantRequest> ScopedGrants { get; init; } = [];
}
public sealed record CreateInvitationRequest(
    string Email, IReadOnlyList<WorkspaceRole> Roles,
    IReadOnlyList<Guid> ExecutiveIds, DateTimeOffset ExpiresAt)
{
    public IReadOnlyList<ScopedRoleGrantRequest>? ScopedGrants { get; init; }
}
public sealed record CreatedInvitationDto(InvitationDto Invitation, string Token);
public sealed record AcceptInvitationRequest(string Token);
public sealed record PrivateAccessDto(Guid AccountId, bool Granted, int Version);
public sealed record SetPrivateAccessRequest(Guid AccountId, bool Granted, int ExpectedVersion);

public sealed record InterviewTurnDto(int QuestionIndex, string Question, string Answer);
public sealed record InterviewDto(
    Guid Id, Guid ExecutiveId, string Status, int CurrentQuestionIndex,
    IReadOnlyList<string> Questions, IReadOnlyList<InterviewTurnDto> Turns,
    string Transcript, string? SuggestedInsight, string? SuggestedPositioning,
    string Provider, int Version);
public sealed record CreateInterviewRequest(bool ConsentToProcessing);
public sealed record InterviewTurnRequest(int ExpectedVersion, int QuestionIndex, string Answer);
public sealed record InterviewStateRequest(int ExpectedVersion, string Action);
public sealed record AcceptInterviewRequest(
    int ExpectedVersion, string CorrectedTranscript, string Topic, string Context);
public sealed record RecordingDto(
    Guid Id, Guid ExecutiveId, string FileName, string ContentType, long Size,
    string Status, string? Transcript, string Provider, string? ErrorCode,
    int Version, DateTimeOffset CreatedAt)
{
    public string Purpose { get; init; } = "insight";
}
public sealed record CorrectTranscriptRequest(int ExpectedVersion, string Transcript);
public sealed record AcceptRecordingRequest(
    int ExpectedVersion, string Topic, string Context, DateTimeOffset SourceDate);
public sealed record JobDto(
    Guid Id, Guid ExecutiveId, string Kind, Guid ResourceId, string Status,
    int Attempts, int MaxAttempts, DateTimeOffset? NextAttemptAt,
    string? ErrorCode, string Provider, int Version, DateTimeOffset CreatedAt)
{
    public Guid? ResultVersionId { get; init; }
}
public sealed record InternalQueryRequest(string Question);
public sealed record InternalCitationDto(Guid InsightId, string Text, string Source, string Speaker);
public sealed record InternalAnswerDto(string Answer, IReadOnlyList<InternalCitationDto> Citations);
public sealed record CreateInternalDraftRequest(
    string Title, string Audience, string Tone, string Angle,
    IReadOnlyList<Guid> InsightIds, IReadOnlyList<Guid> ExcerptIds,
    IReadOnlyList<Guid> SignalIds);
public sealed record ReviseDraftRequest(
    int ExpectedVersion, Guid VersionId, string Instruction);

public sealed record SourceDto(
    Guid Id, Guid ExecutiveId, string Name, string Url, int Quality,
    IReadOnlyList<string> Topics, int FrequencyMinutes, bool Enabled, bool Approved,
    DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt,
    string? LastErrorCode, int Version);
public sealed record CreateSourceRequest(
    string Name, string Url, int Quality, IReadOnlyList<string> Topics,
    int FrequencyMinutes);
public sealed record UpdateSourceRequest(
    int ExpectedVersion, string Name, int Quality, IReadOnlyList<string> Topics,
    int FrequencyMinutes, bool Enabled);
public sealed record OpportunityDto(
    Guid Id, Guid SignalId, Guid ExcerptId, string Title, string Connection,
    string Stakeholder, IReadOnlyList<string> VerificationQuestions,
    string Status, DateTimeOffset? DeferredUntil, int Version);
public sealed record OpportunityActionRequest(
    int ExpectedVersion, string Action, DateTimeOffset? DeferredUntil);
public sealed record OpportunityDraftRequest(
    int ExpectedVersion, string Title, ContentFormat Format, string Audience, string Tone);

public sealed record QueueItemDto(
    Guid Id, string Kind, string Title, string Status, DateTimeOffset UpdatedAt);
public sealed record EditorialQueueDto(
    int Opportunities, int AwaitingReview, int Approved, int FailedJobs,
    IReadOnlyList<QueueItemDto> Items);
public sealed record MetricsDto(
    int Captures, int Drafts, int Approved, int ChangesRequested, int Exports,
    int Handoffs, decimal? MedianActiveMinutes, decimal? MedianElapsedHours,
    decimal? VersionsPerDraft, decimal? AcceptancePercent,
    decimal? EvidenceCoveragePercent, bool Synthetic);
public sealed record ActiveTimeRequest(Guid DraftId, int Minutes);
public sealed record PilotMetricDto(
    string Key, string Label, string Unit, decimal? Target, decimal? Observed,
    string ObservationSource, string Note, int Version);
public sealed record UpdatePilotMetricRequest(
    int ExpectedVersion, decimal? Target, decimal? Observed, string Note);
public sealed record BufferDestinationDto(string Id, string Name, string Service);
public sealed record BufferConnectionDto(
    string Mode, bool Configured, bool Connected, string Status,
    IReadOnlyList<BufferDestinationDto> Destinations, int Version);
public sealed record BufferAuthorizationDto(string AuthorizationUrl);
public sealed record TransferRequest(
    int ExpectedVersion, Guid VersionId, Guid ApprovalId,
    string DestinationId, bool ExplicitConsent);
public sealed record TransferDto(
    Guid Id, Guid DraftId, Guid VersionId, string Provider, string DestinationId,
    string Status, string? ExternalId, string? ErrorCode, int Version,
    DateTimeOffset CreatedAt, DateTimeOffset? DispatchedAt, DateTimeOffset? FinishedAt);
public sealed record ReconcileTransferRequest(
    int ExpectedVersion, string Resolution, string? ExternalId, string Note);
