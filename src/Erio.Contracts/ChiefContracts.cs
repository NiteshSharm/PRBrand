using System.Text.Json.Serialization;

namespace Erio.Contracts;

public sealed record ChiefStartRequest(string Text, bool AiProcessingConsent);
public sealed record ChiefDictationDto(string Text);
public sealed record ChiefSourceSummaryDto(Guid Id, Guid ConversationId, string FileName,
    string MediaType, string Sha256, int TextLength, DateTimeOffset CreatedAt,
    string Origin = "upload", string? ProviderResourceId = null);
public sealed record ChiefSourceDto(Guid Id, Guid ConversationId, string FileName,
    string MediaType, string Sha256, string ExtractedText, DateTimeOffset CreatedAt,
    string Origin = "upload", string? ProviderResourceId = null);
public sealed record ChiefProjectSourcePassageRequest(Guid ConversationId, Guid SourceId,
    int StartOffset, int Length, string ExpectedSourceSha256);
public sealed record ChiefProjectSourcePassageDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    Guid ConversationId, Guid SourceId, string Text, int StartOffset, int Length,
    string SourceSha256, DateTimeOffset CreatedAt, bool CanOpenSource);
public sealed record ChiefProjectWebsiteRequest(string Url, bool FetchConsent);
public sealed record ChiefProjectWebsiteReviewRequest(int ExpectedVersion, bool Accept);
public sealed record ChiefProjectWebsiteDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    string Url, string Title, string Summary, string Publisher, string[] Warnings,
    string Status, string? ErrorCode, int Version, DateTimeOffset RequestedAt,
    DateTimeOffset? FetchedAt, DateTimeOffset? ReviewedAt);
public sealed record ChiefResearchSourceRequest(Guid Id, int Version);
public sealed record ChiefResearchRunRequest(int ExpectedProjectVersion, string Question, int TimeLimitMinutes,
    ChiefResearchSourceRequest[] Sources);
public sealed record ChiefResearchReviewRequest(int ExpectedVersion, bool Accept);
public sealed record ChiefResearchRetryRequest(int ExpectedVersion);
public sealed record ChiefResearchCancelRequest(int ExpectedVersion);
public sealed record ChiefResearchCitationDto(string Claim, Guid SourceId, int SourceVersion, string Quote);
public sealed record ChiefResearchArtifactDto(Guid Id, int Attempt, string Answer,
    ChiefResearchCitationDto[] Citations, string[] Gaps, string Provider, string Model,
    string PromptVersion, string ContentHash, DateTimeOffset CreatedAt);
public sealed record ChiefResearchFindingDto(Guid SourceId, int SourceVersion, string Url,
    string Title, string Publisher, string Claim, string SupportingText,
    string Status, string? ErrorCode);
public sealed record ChiefResearchRunDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    string Question, int TimeLimitMinutes, DateTimeOffset DeadlineAt, string Status,
    int Version, int Attempts, string ReviewStatus,
    ChiefResearchFindingDto[] Findings, DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt,
    DateTimeOffset? ReviewedAt, string? ErrorCode, ChiefResearchArtifactDto? Artifact);
public sealed record ChiefDiscoveryRequest(int ExpectedProjectVersion, string Query,
    int MaxCandidates, bool SearchConsent, ChiefFundingSelectionRequest? Funding = null);
public sealed record ChiefFundingSelectionRequest(Guid SourceRunId, int ExpectedSourceRunVersion,
    string Url, string? PublicProjectFacts = null);
public sealed record ChiefFundingFindingDto(string Section, string Text, string SourceUrl, string SourceTitle);
public sealed record ChiefFundingChecklistItemDto(int Number, string Requirement, bool Conditional,
    string Status, Guid? PassageId, string? EvidencePreview);
public sealed record ChiefFundingChecklistDto(string SourceUrl, string PublisherPageUrl, string Status,
    DateTimeOffset? RetrievedAt, string? SourceSha256, int PassagesChecked,
    ChiefFundingChecklistItemDto[] Items);
public sealed record ChiefFundingInvestorRouteDto(string Investor, string AskFor, string Role, string RoleUrl,
    string OfficialInbox, string ContactUrl);
public sealed record ChiefFundingReadinessDto(ChiefFundingChecklistDto Checklist, ChiefFundingInvestorRouteDto[] InvestorRoutes);
public sealed record ChiefFundingDiligenceDto(string TargetName, string TargetUrl,
    ChiefFundingFindingDto[] Findings, ChiefFundingChecklistDto? Checklist = null,
    ChiefFundingInvestorRouteDto[]? InvestorRoutes = null);
public sealed record ChiefDiscoveryVersionRequest(int ExpectedVersion);
public sealed record ChiefDiscoveryCandidateDto(string Url, string Title, DateTimeOffset FoundAt,
    bool FetchAvailable, string? ResearchNote = null);
public sealed record ChiefDiscoveryRunDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    string Query, int MaxCandidates, string Status, int Version, int Attempts,
    ChiefDiscoveryCandidateDto[] Candidates, string? ErrorCode,
    DateTimeOffset RequestedAt, DateTimeOffset? FinishedAt, ChiefFundingDiligenceDto? Funding = null);
public sealed record ChiefScoutStartRequest(int ExpectedProjectVersion, string TargetName,
    string SeedUrl, int MaxPages, bool FetchConsent);
public sealed record ChiefScoutVersionRequest(int ExpectedVersion);
public sealed record ChiefScoutPageReviewRequest(int ExpectedVersion, bool Accept);
public sealed record ChiefScoutContactDto(string Kind, string Value, string Label,
    Guid PageId, int PageVersion, string PageSha256, string PageUrl);
public sealed record ChiefScoutPageDto(Guid Id, string Url, string Title, string Text,
    string Sha256, string Status, int Version, string? ErrorCode,
    DateTimeOffset? FetchedAt, ChiefScoutContactDto[] ContactLinks);
public sealed record ChiefScoutCardDto(string TargetName, string Host,
    string? ActivityQuote, Guid? ActivityPageId, ChiefScoutContactDto[] Routes,
    string[] Unknowns);
public sealed record ChiefScoutRunDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    string TargetName, string SeedUrl, string Host, string Status, int Version,
    int Attempts, int MaxPages, ChiefScoutPageDto[] Pages, ChiefScoutCardDto? Card,
    string? ErrorCode, DateTimeOffset RequestedAt, DateTimeOffset? FinishedAt);
public sealed record ChiefWebsiteWatchCreateRequest(int ExpectedProjectVersion, Guid WebsiteId,
    int ExpectedWebsiteVersion, int FrequencyMinutes, DateTimeOffset ExpiresAt, bool FetchConsent);
public sealed record ChiefWebsiteWatchVersionRequest(int ExpectedVersion);
public sealed record ChiefWebsiteWatchResumeRequest(int ExpectedVersion,
    int ExpectedWebsiteVersion, bool FetchConsent);
public sealed record ChiefWebsiteWatchCheckReviewRequest(int ExpectedVersion,
    int ExpectedWebsiteVersion, bool Accept);
public sealed record ChiefWebsiteWatchDto(Guid Id, Guid WorkspaceId, Guid ProjectId,
    Guid WebsiteId, int WebsiteVersion, int FrequencyMinutes, DateTimeOffset ExpiresAt,
    string Status, int Version, DateTimeOffset? NextCheckAt, DateTimeOffset? LastCheckAt,
    string? LastErrorCode, DateTimeOffset CreatedAt);
public sealed record ChiefWebsiteWatchCheckDto(Guid Id, Guid WatchId, int WebsiteVersion,
    DateTimeOffset SlotAt, string Status, int Version, string Url, string Title,
    string Summary, string Publisher, string[] Warnings, string? ErrorCode,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? ReviewedAt);
public sealed record ChiefConversationWebsiteRequest(string Url, bool FetchConsent);
public sealed record ChiefConversationWebsiteReviewRequest(int ExpectedVersion, bool Accept);
public sealed record ChiefConversationWebsiteDto(Guid Id, Guid ConversationId, string Url,
    string Title, string Text, string[] Warnings, string Status, string? ErrorCode,
    Guid? SourceId, int Version, DateTimeOffset RequestedAt);
public sealed record ChiefGoogleConnectRequest(Guid ConversationId);
public sealed record ChiefGoogleConnectDto(string AuthorizationUrl);
public sealed record ChiefGoogleConnectionDto(bool Connected, string[] GrantedScopes,
    DateTimeOffset? ConnectedAt);
public sealed record ChiefGoogleDisconnectDto(bool Disconnected, bool ProviderRevocationConfirmed);
public sealed record ChiefGoogleCapabilityConnectionDto(string Capability, bool Connected,
    string[] GrantedScopes, DateTimeOffset? ConnectedAt);
public sealed record ChiefGmailSearchRequest(string Query);
public sealed record ChiefGmailSearchDto(string[] MessageIds);
public sealed record ChiefGmailMessageRequest(string MessageId);
public sealed record ChiefGmailPreviewDto(string Id, string From, string Date, string Subject);
public sealed record ChiefGmailImportRequest(string MessageId, bool ImportConsent);
public sealed record ChiefCalendarFreeBusyRequest(DateTimeOffset TimeMin, DateTimeOffset TimeMax,
    bool ReadConsent);
public sealed record ChiefCalendarBusyDto(DateTimeOffset Start, DateTimeOffset End);
public sealed record ChiefCalendarFreeBusyDto(DateTimeOffset CheckedAt, ChiefCalendarBusyDto[] Busy,
    Guid? CheckId = null);
public sealed record ChiefPlanningPassageRequest(int ExpectedVersion, Guid SourceId, int StartOffset,
    int Length, string ExpectedSourceSha256, bool UseInPlanConsent);
public sealed record ChiefPlanningPassageDto(Guid Id, Guid ConversationId, Guid SourceId, string Text,
    int StartOffset, int Length, string SourceSha256, DateTimeOffset SelectedAt,
    string SourceOrigin = "unknown");
public sealed record ChiefAvailabilitySelectionRequest(int ExpectedVersion, string Kind,
    DateTimeOffset StartUtc, DateTimeOffset EndUtc, Guid? CalendarCheckId, bool UseInPlanConsent,
    bool CalendarReadConsent = false);
public sealed record ChiefAvailabilitySelectionDto(Guid Id, Guid ConversationId, string Kind,
    DateTimeOffset StartUtc, DateTimeOffset EndUtc, DateTimeOffset? CheckedAt, DateTimeOffset SelectedAt);
public sealed record ChiefPlanningInputManifestDto(Guid[] PassageIds, Guid[] AvailabilitySelectionIds);
public sealed record ChiefGoogleDriveSelectRequest(string FileId);
public sealed record ChiefGoogleDriveSelectionDto(string FileId, string Name,
    string MediaType, bool CanDownload, DateTimeOffset SelectedAt);
public sealed record ChiefTurnRequest(int ExpectedVersion, string Text);
public sealed record ChiefPlanRequest(bool AiProcessingConsent);
public sealed record ChiefTurnDto(Guid Id, int Number, string Role, string Text, DateTimeOffset At);
public sealed record ChiefContextDto(string Text, string Provenance, int? UserTurnNumber,
    Guid? PlanningPassageId = null);
public sealed record ChiefCandidateDto(Guid Id, string Title, string Goal, string Outcome, string FirstDayPlan,
    string WorkspaceSuggestion, string FirstAssignment, string FirstAssignmentOutcome,
    int TimeLimitMinutes, ChiefContextDto[] Context, DateTimeOffset? DueAtUtc = null,
    string DueBasis = "unset", string PriorityReason = "", string FirstActionOwner = "founder",
    ChiefDecisionSuggestionDto? Decision = null, string? PublicSearchQuery = null);
public sealed record ChiefDecisionOptionDto(string Id, string Label);
public sealed record ChiefDecisionSuggestionDto(string Question, ChiefDecisionOptionDto[] Options);
public sealed record ChiefProposalDto(int Revision, string FirstDayPlan, ChiefCandidateDto[] Candidates,
    ChiefPlanningInputManifestDto? InputManifest = null);
public sealed record ChiefConversationDto(Guid Id, int Version, string Status, string? Question,
    ChiefTurnDto[] Turns, ChiefProposalDto? Proposal, string Planner, string PromptVersion,
    DateTimeOffset UpdatedAt);
public sealed record ChiefProposalCorrectionRequest(int ExpectedVersion, int ExpectedProposalRevision,
    ChiefProposalDto Proposal);
public sealed record ChiefProjectMappingDto(Guid CandidateId, Guid WorkspaceId,
    Guid[]? AcknowledgedPlanningPassageIds = null,
    Guid[]? AcknowledgedAvailabilitySelectionIds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublicSearchQuery = null);
public sealed record ChiefCommitRequest(int ExpectedVersion, int ProposalRevision, ChiefProjectMappingDto[] Projects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AllowPartialSelection = null);
public sealed record ChiefGoalDto(Guid Id, Guid WorkspaceId, Guid ProjectId, string Text);
public sealed record ChiefAssignmentDto(Guid Id, Guid WorkspaceId, Guid ProjectId, string Title,
    string ExpectedOutcome, Guid? OwnerAccountId, string Status, int TimeLimitMinutes,
    string? Result, int Version, string? ReviewNote = null, Guid? ReviewedByAccountId = null,
    DateTimeOffset? ReviewedAt = null, bool IsDelegated = false);
public sealed record ChiefDelegationCandidateDto(Guid AccountId, string Name);
public sealed record ChiefProjectGrantDto(Guid AccountId, string Name, bool CanRead,
    bool CanExecute, bool CanManage, bool Revoked, int Version);
public sealed record ChiefDelegationRequest(int ExpectedProjectVersion, Guid OwnerAccountId,
    string Title, string ExpectedOutcome, int TimeLimitMinutes);
public sealed record ChiefAssignmentReviewRequest(int ExpectedVersion, bool Approve, string Note);
public sealed record ChiefDecisionDto(Guid Id, Guid WorkspaceId, Guid ProjectId, string Question,
    ChiefDecisionOptionDto[] Options, string Status, int Version,
    string? ResolvedOptionId, DateTimeOffset? ResolvedAt);
public sealed record ChiefDecisionResolveRequest(int ExpectedVersion, string OptionId);
public sealed record ChiefProjectDto(Guid Id, Guid WorkspaceId, Guid SourceConversationId, string Title, string Goal,
    string Outcome, string FirstDayPlan, string Status, int Version, ChiefAssignmentDto[] Assignments,
    DateTimeOffset? DueAtUtc = null, string DueBasis = "unset", string PriorityReason = "",
    ChiefDecisionDto? Decision = null, bool CanManage = false, bool CanExecute = false);
public sealed record ChiefCommitDto(Guid ConversationId, ChiefProjectDto[] Projects);
public sealed record ChiefAssignmentCompleteRequest(int ExpectedVersion, string Result);
public sealed record ChiefTodayResearchDto(Guid WorkspaceId, Guid ProjectId, Guid RunId,
    string Status, string ReviewStatus, int Attempts, DateTimeOffset UpdatedAt,
    string? AnswerPreview);
public sealed record ChiefTodayScoutDto(Guid WorkspaceId, Guid ProjectId, Guid RunId,
    string Status, string? TargetName, int PagesFetched, int PagesToReview,
    int PagesAccepted, int Attempts, DateTimeOffset UpdatedAt, string? ErrorCode);
public sealed record ChiefTodayDiscoveryDto(Guid WorkspaceId, Guid ProjectId, string Status, int OptionsFound);
public sealed record ChiefTodayDto(DateTimeOffset GeneratedAt, ChiefProjectDto[] Projects,
    ChiefTodayResearchDto[] ResearchRuns, ChiefTodayScoutDto[] ScoutRuns,
    ChiefTodayDiscoveryDto[] DiscoveryRuns);
