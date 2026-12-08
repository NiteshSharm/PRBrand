using Erio.Contracts;

namespace Erio.Application.Persistence;

public sealed class Account
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public bool EmailVerified { get; set; }
    public string? OidcIssuer { get; set; }
    public string? OidcSubject { get; set; }
    public byte[]? OidcIdentityKey { get; private set; }
    public bool Active { get; set; } = true;
}

public sealed class Organization
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    // Legacy organizations have no inferred owner. Ownership is not workspace access.
    public Guid? OwnerAccountId { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Workspace
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public string Name { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class Membership
{
    public Guid WorkspaceId { get; set; }
    public Guid AccountId { get; set; }
    public bool Active { get; set; } = true;
    public bool Admin { get; set; }
    public int InvitationFloor { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Executive
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid OwnerAccountId { get; set; }
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Positioning { get; set; } = "";
    public string SensitiveTopics { get; set; } = "";
    public string Examples { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ExecutiveGrant
{
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid AccountId { get; set; }
    public bool Executive { get; set; }
    public bool Editor { get; set; }
    public bool Approver { get; set; }
    public bool InternalReference { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Insight
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public string Text { get; set; } = "";
    public string Speaker { get; set; } = "";
    public string Context { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTimeOffset SourceDate { get; set; }
    public string Topic { get; set; } = "";
    public string Status { get; set; } = "private";
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Excerpt
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid InsightId { get; set; }
    public int InsightVersion { get; set; }
    public int Revision { get; set; } = 1;
    public string Text { get; set; } = "";
    public string Speaker { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTimeOffset SourceDate { get; set; }
    public string Topic { get; set; } = "";
    public string PublicContext { get; set; } = "";
    public bool Cleared { get; set; }
    public bool Superseded { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ClearanceEvent
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExcerptId { get; set; }
    public int Revision { get; set; }
    public string Action { get; set; } = "";
    public Guid ActorId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class Signal
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string Publisher { get; set; } = "";
    public DateTimeOffset? PublishedAt { get; set; }
    public string? CanonicalUrlHash { get; set; }
    public string? OriginalUrl { get; set; }
    public Guid? SourceId { get; set; }
    public string SupportingPassage { get; set; } = "";
    public string Topic { get; set; } = "";
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Draft
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public string Title { get; set; } = "";
    public ContentFormat Format { get; set; }
    public string Audience { get; set; } = "";
    public string Tone { get; set; } = "";
    public string Angle { get; set; } = "";
    public DraftState State { get; set; }
    public int Version { get; set; } = 1;
    public Guid CurrentVersionId { get; set; }
    public int CurrentVersionNumber { get; set; }
    public Guid? CurrentApprovalId { get; set; }
    public bool HadExternalTransfer { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

// Content and review snapshots are append-only, including claim decisions.
public sealed class DraftVersion
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid DraftId { get; set; }
    public int Number { get; set; }
    public string Text { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public string ClaimsJson { get; set; } = "[]";
    public string EvidenceJson { get; set; } = "[]";
    public string RevisionInstruction { get; set; } = "";
    public string Provider { get; set; } = "deterministic-local";
    public string PromptVersion { get; set; } = "selected-passages-v1";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class DraftEvidence
{
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid DraftId { get; set; }
    public Guid VersionId { get; set; }
    public Guid SourceId { get; set; }
    public string Kind { get; set; } = "";
    public int Revision { get; set; }
    public int SourceVersion { get; set; }
}

public sealed class Approval
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid DraftId { get; set; }
    public Guid VersionId { get; set; }
    public Guid ApproverId { get; set; }
    public string ApproverName { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; set; }
}

// A receipt stores hashes and identifiers, not a second cached copy of the text.
public sealed class ExportReceipt
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ExecutiveId { get; set; }
    public Guid DraftId { get; set; }
    public Guid VersionId { get; set; }
    public Guid ApprovalId { get; set; }
    public Guid ActorId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestFingerprint { get; set; } = "";
    public string BodyHash { get; set; } = "";
    public DateTimeOffset ExportedAt { get; set; }
}

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid? ExecutiveId { get; set; }
    public Guid ActorId { get; set; }
    public Guid? SubjectAccountId { get; set; }
    public string Action { get; set; } = "";
    public string ResourceType { get; set; } = "";
    public Guid ResourceId { get; set; }
    public DateTimeOffset At { get; set; }
    public string CorrelationId { get; set; } = "";
}
