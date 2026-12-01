namespace Erio.Application.Persistence;

public sealed class Invitation
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public bool Admin { get; set; }
    public bool Executive { get; set; }
    public bool Editor { get; set; }
    public bool Approver { get; set; }
    public string Status { get; set; } = "pending";
    public int IssuedWorkspaceVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid? AcceptedByAccountId { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class InvitationExecutive
{
    public Guid WorkspaceId { get; set; }
    public Guid InvitationId { get; set; }
    public Guid ExecutiveId { get; set; }
    public bool Executive { get; set; }
    public bool Editor { get; set; }
    public bool Approver { get; set; }
}
