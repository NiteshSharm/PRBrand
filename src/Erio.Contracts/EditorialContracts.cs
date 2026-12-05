using System.Text.Json.Serialization;

namespace Erio.Contracts;

public sealed record ApiResponse<T>(T Data);

public enum WorkspaceRole { Admin, Executive, Editor, Approver }
public enum DraftState { Draft, InReview, ChangesRequested, Approved, Invalidated }
public enum ClaimKind { ExternalFact, ExecutiveOpinion, Anecdote, Unclassified }
public enum EvidenceCheck { Unreviewed, Supported, Unsupported, Stale, Contradictory }
public enum ContentFormat
{
    [JsonStringEnumMemberName("linkedin")] LinkedIn,
    [JsonStringEnumMemberName("x")] X,
    [JsonStringEnumMemberName("newsletter")] Newsletter,
    [JsonStringEnumMemberName("internalMemo")] InternalMemo
}

public sealed record AccountDto(Guid Id, string Name, string Email);
public sealed record DemoPersonaDto(Guid Id, string Label);
public sealed record ProviderDto(string Name, string Mode, string Status, string Detail);
public sealed record SessionDto(
    bool Authenticated, bool DemoEnabled, bool OidcConfigured, string CsrfToken,
    AccountDto? User, IReadOnlyList<DemoPersonaDto> Personas,
    IReadOnlyList<WorkspaceDto> Workspaces, IReadOnlyList<ProviderDto> Providers);
public sealed record DemoLoginRequest(Guid PersonaId);
public sealed record WorkspaceDto(
    Guid Id, Guid OrganizationId, string OrganizationName, string Name,
    IReadOnlyList<WorkspaceRole> Roles, IReadOnlyList<Guid> ExecutiveIds, int Version);
public sealed record ExecutiveCapabilitiesDto(
    bool ReadPrivate, bool ManageKnowledge, bool Clear, bool Draft, bool Approve,
    bool InternalReference);
public sealed record ExecutiveDto(
    Guid Id, Guid WorkspaceId, Guid OwnerAccountId, string Name, string Title,
    string Audience, string Positioning, string SensitiveTopics, string Examples,
    int Version, ExecutiveCapabilitiesDto Capabilities);
public sealed record CreateExecutiveRequest(
    string Name, string Title, string Audience, string Positioning,
    string SensitiveTopics, string Examples, Guid OwnerAccountId);
public sealed record UpdateExecutiveRequest(
    int ExpectedVersion, string Name, string Title, string Audience,
    string Positioning, string SensitiveTopics, string Examples);
public sealed record ProfileDictationDto(string Transcript);

public sealed record InsightDto(
    Guid Id, Guid ExecutiveId, string Text, string Speaker, string Context,
    string Source, DateTimeOffset SourceDate, string Topic, string Status,
    int Version, DateTimeOffset CreatedAt);
public sealed record CreateInsightRequest(
    string Text, string Speaker, string Context, string Source,
    DateTimeOffset SourceDate, string Topic);
public sealed record CorrectInsightRequest(
    int ExpectedVersion, string Text, string Context, string Topic);
public sealed record CreateExcerptRequest(
    Guid InsightId, int InsightVersion, int Start, int Length, string PublicContext);
public sealed record ExcerptDto(
    Guid Id, Guid ExecutiveId, Guid InsightId, int Revision, string Text,
    string Speaker, string Source, DateTimeOffset SourceDate, string Topic,
    string PublicContext, bool Cleared, bool Superseded, int Version);
public sealed record PublicExcerptDto(
    Guid Id, Guid ExecutiveId, int Revision, string Text, string Speaker,
    string Source, DateTimeOffset SourceDate, string Topic, string PublicContext);
public sealed record ClearanceRequest(int ExpectedVersion, string Reason);
public sealed record ClearanceEventDto(
    Guid Id, Guid ExcerptId, int Revision, string Action, Guid ActorId,
    string Reason, DateTimeOffset At);
public sealed record VersionRequest(int ExpectedVersion);

public sealed record SignalDto(
    Guid Id, Guid ExecutiveId, string Title, string Summary, string SourceUrl,
    string Publisher, DateTimeOffset? PublishedAt, string SupportingPassage,
    string Topic, int Version, DateTimeOffset CreatedAt);
public sealed record CreateSignalRequest(
    string Title, string Summary, string SourceUrl, string Publisher,
    DateTimeOffset? PublishedAt, string SupportingPassage, string Topic);
public sealed record UpdateSignalRequest(
    int ExpectedVersion, string Title, string Summary, string SupportingPassage,
    string Topic);

public sealed record CreateDraftRequest(
    string Title, ContentFormat Format, string Audience, string Tone, string Angle,
    IReadOnlyList<Guid> ExcerptIds, IReadOnlyList<Guid> SignalIds);
public sealed record EditDraftRequest(
    int ExpectedVersion, Guid VersionId, string Text, string RevisionInstruction);
public sealed record DraftCommandRequest(
    int ExpectedVersion, Guid VersionId, string Note);
public sealed record ResolveClaimRequest(
    int ExpectedVersion, Guid VersionId, Guid ClaimId, EvidenceCheck Check,
    IReadOnlyList<Guid> EvidenceIds, string Rationale)
{
    public IReadOnlyList<ClaimSupportDto>? Supports { get; init; }
}
public sealed record ClaimSupportDto(
    Guid EvidenceId, int EvidenceRevision, int Start, int Length, string SupportingPassage);
public sealed record EvidenceDto(
    Guid Id, string Kind, int Revision, string Text, string Attribution,
    string? SourceUrl, DateTimeOffset? SourceDate, bool Eligible);
public sealed record ClaimDto(
    Guid Id, string Text, int Start, int Length, ClaimKind Kind,
    IReadOnlyList<Guid> EvidenceIds, EvidenceCheck Check, string Rationale,
    bool Required)
{
    public IReadOnlyList<ClaimSupportDto> Supports { get; init; } = [];
    public Guid? ReviewedBy { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
}
public sealed record ApprovalDto(
    Guid Id, Guid VersionId, Guid ApproverId, string ApproverName,
    string ContentHash, DateTimeOffset ApprovedAt);
public sealed record DraftDto(
    Guid Id, Guid WorkspaceId, Guid ExecutiveId, string Title, ContentFormat Format,
    string Audience, string Tone, string Angle, DraftState State, int Version,
    Guid CurrentVersionId, int CurrentVersionNumber, string? Text,
    string? ContentUnavailableReason, IReadOnlyList<ClaimDto> Claims,
    IReadOnlyList<EvidenceDto> Evidence, ApprovalDto? Approval,
    string Provider, string PromptVersion, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, bool HadExternalTransfer);
public sealed record DraftVersionSummaryDto(
    Guid Id, int Number, string ContentHash, DateTimeOffset CreatedAt,
    string RevisionInstruction, bool Current);
public sealed record ExportRequest(int ExpectedVersion, Guid VersionId, Guid ApprovalId);
public sealed record ExportDto(
    Guid ReceiptId, Guid DraftId, Guid VersionId, Guid ApprovalId, string Text,
    string ContentHash, string FileName, DateTimeOffset ExportedAt);
public sealed record AuditEventDto(
    Guid Id, Guid WorkspaceId, Guid? ExecutiveId, Guid ActorId, string Action,
    string ResourceType, Guid ResourceId, DateTimeOffset At, string CorrelationId);

public static class DemoIds
{
    public static readonly Guid Organization = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid Workspace = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public static readonly Guid OtherWorkspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    public static readonly Guid Executive = Guid.Parse("30000000-0000-0000-0000-000000000001");
    public static readonly Guid OtherExecutive = Guid.Parse("30000000-0000-0000-0000-000000000002");
    public static readonly Guid ForeignExecutive = Guid.Parse("30000000-0000-0000-0000-000000000003");
    public static readonly Guid Owner = Guid.Parse("40000000-0000-0000-0000-000000000001");
    public static readonly Guid Editor = Guid.Parse("40000000-0000-0000-0000-000000000002");
    public static readonly Guid Approver = Guid.Parse("40000000-0000-0000-0000-000000000003");
    public static readonly Guid Admin = Guid.Parse("40000000-0000-0000-0000-000000000004");
    public static readonly Guid Outsider = Guid.Parse("40000000-0000-0000-0000-000000000005");
}
