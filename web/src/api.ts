import type { components, paths } from './generated/api-types'

// Lead/backend owns contracts/openapi.json. `npm run api:check` checks the generated
// file; these aliases ensure application DTO usage is checked by TypeScript too.
type Schema<Name extends keyof components['schemas']> = components['schemas'][Name]
export type AcceptInterviewRequest = Schema<'AcceptInterviewRequest'>
export type AcceptRecordingRequest = Schema<'AcceptRecordingRequest'>
export type CorrectTranscriptRequest = Schema<'CorrectTranscriptRequest'>
export type CreateInterviewRequest = Schema<'CreateInterviewRequest'>
export type InterviewDto = Schema<'InterviewDto'>
export type InternalAnswerDto = Schema<'InternalAnswerDto'>
export type InternalQueryRequest = Schema<'InternalQueryRequest'>
export type InterviewStateRequest = Schema<'InterviewStateRequest'>
export type InterviewTurnDto = Schema<'InterviewTurnDto'>
export type InterviewTurnRequest = Schema<'InterviewTurnRequest'>
export type JobDto = Schema<'JobDto'>
export type RecordingDto = Schema<'RecordingDto'>
export type CreateInternalDraftRequest = Schema<'CreateInternalDraftRequest'>
export type ReviseDraftRequest = Schema<'ReviseDraftRequest'>
export type SourceDto = Schema<'SourceDto'>
export type CreateSourceRequest = Schema<'CreateSourceRequest'>
export type UpdateSourceRequest = Schema<'UpdateSourceRequest'>
export type OpportunityDto = Schema<'OpportunityDto'>
export type OpportunityActionRequest = Schema<'OpportunityActionRequest'>
export type EditorialQueueDto = Schema<'EditorialQueueDto'>
export type MetricsDto = Schema<'MetricsDto'>
export type PilotMetricDto = Schema<'PilotMetricDto'>
export type UpdatePilotMetricRequest = Schema<'UpdatePilotMetricRequest'>
export type WorkspaceRole = Schema<'WorkspaceRole'>
export type DraftState = Schema<'DraftState'>
export type ClaimKind = Schema<'ClaimKind'>
export type EvidenceCheck = Schema<'EvidenceCheck'>
export type ContentFormat = Schema<'ContentFormat'>
export type AccountDto = Schema<'AccountDto'>
export type DemoPersonaDto = Schema<'DemoPersonaDto'>
export type DemoLoginRequest = Schema<'DemoLoginRequest'>
export type ProviderDto = Schema<'ProviderDto'>
export type SessionDto = Schema<'SessionDto'>
export type WorkspaceDto = Schema<'WorkspaceDto'>
export type ExecutiveCapabilitiesDto = Schema<'ExecutiveCapabilitiesDto'>
export type ExecutiveDto = Schema<'ExecutiveDto'>
export type CreateExecutiveRequest = Schema<'CreateExecutiveRequest'>
export type UpdateExecutiveRequest = Schema<'UpdateExecutiveRequest'>
export type ProfileDictationDto = Schema<'ProfileDictationDto'>
export type OrganizationDto = Schema<'OrganizationDto'>
export type CreateOrganizationRequest = Schema<'CreateOrganizationRequest'>
export type CreateWorkspaceRequest = Schema<'CreateWorkspaceRequest'>
export type MemberDto = Schema<'MemberDto'>
export type ScopedRoleGrantDto = Schema<'ScopedRoleGrantDto'>
export type ScopedRoleGrantRequest = Schema<'ScopedRoleGrantRequest'>
export type UpdateMemberRequest = Schema<'UpdateMemberRequest'>
export type InvitationDto = Schema<'InvitationDto'>
export type CreateInvitationRequest = Schema<'CreateInvitationRequest'>
export type CreatedInvitationDto = Schema<'CreatedInvitationDto'>
export type AcceptInvitationRequest = Schema<'AcceptInvitationRequest'>
export type PrivateAccessDto = Schema<'PrivateAccessDto'>
export type SetPrivateAccessRequest = Schema<'SetPrivateAccessRequest'>
export type InsightDto = Schema<'InsightDto'>
export type CreateInsightRequest = Schema<'CreateInsightRequest'>
export type CorrectInsightRequest = Schema<'CorrectInsightRequest'>
export type CreateExcerptRequest = Schema<'CreateExcerptRequest'>
export type ExcerptDto = Schema<'ExcerptDto'>
export type PublicExcerptDto = Schema<'PublicExcerptDto'>
export type ClearanceRequest = Schema<'ClearanceRequest'>
export type ClearanceEventDto = Schema<'ClearanceEventDto'>
export type VersionRequest = Schema<'VersionRequest'>
export type SignalDto = Schema<'SignalDto'>
export type CreateSignalRequest = Schema<'CreateSignalRequest'>
export type UpdateSignalRequest = Schema<'UpdateSignalRequest'>
export type CreateDraftRequest = Schema<'CreateDraftRequest'>
export type EditDraftRequest = Schema<'EditDraftRequest'>
export type DraftCommandRequest = Schema<'DraftCommandRequest'>
export type ResolveClaimRequest = Schema<'ResolveClaimRequest'>
export type EvidenceDto = Schema<'EvidenceDto'>
export type ClaimDto = Schema<'ClaimDto'>
export type ApprovalDto = Schema<'ApprovalDto'>
export type DraftDto = Schema<'DraftDto'>
export type DraftVersionSummaryDto = Schema<'DraftVersionSummaryDto'>
export type ExportRequest = Schema<'ExportRequest'>
export type ExportDto = Schema<'ExportDto'>
export type AuditEventDto = Schema<'AuditEventDto'>
export type ChiefStartRequest = Schema<'ChiefStartRequest'>
export type ChiefDictationDto = Schema<'ChiefDictationDto'>
export type ChiefSourceSummaryDto = Schema<'ChiefSourceSummaryDto'>
export type ChiefSourceDto = Schema<'ChiefSourceDto'>
export type ChiefPlanningPassageRequest = Schema<'ChiefPlanningPassageRequest'>
export type ChiefPlanningPassageDto = Schema<'ChiefPlanningPassageDto'>
export type ChiefAvailabilitySelectionRequest = Schema<'ChiefAvailabilitySelectionRequest'>
export type ChiefAvailabilitySelectionDto = Schema<'ChiefAvailabilitySelectionDto'>
export type ChiefProjectSourcePassageRequest = Schema<'ChiefProjectSourcePassageRequest'>
export type ChiefProjectSourcePassageDto = Schema<'ChiefProjectSourcePassageDto'>
export type ChiefProjectWebsiteDto = Schema<'ChiefProjectWebsiteDto'>
export type ChiefProjectWebsiteRequest = Schema<'ChiefProjectWebsiteRequest'>
export type ChiefProjectWebsiteReviewRequest = Schema<'ChiefProjectWebsiteReviewRequest'>
export type ChiefResearchRunDto = Schema<'ChiefResearchRunDto'>
export type ChiefDiscoveryRunDto = Schema<'ChiefDiscoveryRunDto'>
export type ChiefDiscoveryRequest = Schema<'ChiefDiscoveryRequest'>
export type ChiefDiscoveryVersionRequest = Schema<'ChiefDiscoveryVersionRequest'>
export type ChiefScoutStartRequest = Schema<'ChiefScoutStartRequest'>
export type ChiefScoutVersionRequest = Schema<'ChiefScoutVersionRequest'>
export type ChiefScoutPageReviewRequest = Schema<'ChiefScoutPageReviewRequest'>
export type ChiefScoutRunDto = Schema<'ChiefScoutRunDto'>
export type ChiefScoutPageDto = Schema<'ChiefScoutPageDto'>
export type ChiefScoutCardDto = Schema<'ChiefScoutCardDto'>
export type ChiefResearchFindingDto = Schema<'ChiefResearchFindingDto'>
export type ChiefResearchRunRequest = Schema<'ChiefResearchRunRequest'>
export type ChiefResearchReviewRequest = Schema<'ChiefResearchReviewRequest'>
export type ChiefResearchRetryRequest = Schema<'ChiefResearchRetryRequest'>
export type ChiefResearchCancelRequest = Schema<'ChiefResearchCancelRequest'>
export type ChiefWebsiteWatchCreateRequest = Schema<'ChiefWebsiteWatchCreateRequest'>
export type ChiefWebsiteWatchVersionRequest = Schema<'ChiefWebsiteWatchVersionRequest'>
export type ChiefWebsiteWatchResumeRequest = Schema<'ChiefWebsiteWatchResumeRequest'>
export type ChiefWebsiteWatchCheckReviewRequest = Schema<'ChiefWebsiteWatchCheckReviewRequest'>
export type ChiefWebsiteWatchDto = Schema<'ChiefWebsiteWatchDto'>
export type ChiefWebsiteWatchCheckDto = Schema<'ChiefWebsiteWatchCheckDto'>
export type ChiefConversationWebsiteDto = Schema<'ChiefConversationWebsiteDto'>
export type ChiefConversationWebsiteRequest = Schema<'ChiefConversationWebsiteRequest'>
export type ChiefConversationWebsiteReviewRequest = Schema<'ChiefConversationWebsiteReviewRequest'>
export type ChiefGoogleConnectDto = Schema<'ChiefGoogleConnectDto'>
export type ChiefGoogleConnectionDto = Schema<'ChiefGoogleConnectionDto'>
export type ChiefGoogleCapabilityConnectionDto = Schema<'ChiefGoogleCapabilityConnectionDto'>
export type ChiefGoogleDisconnectDto = Schema<'ChiefGoogleDisconnectDto'>
export type ChiefGmailSearchRequest = Schema<'ChiefGmailSearchRequest'>
export type ChiefGmailSearchDto = Schema<'ChiefGmailSearchDto'>
export type ChiefGmailMessageRequest = Schema<'ChiefGmailMessageRequest'>
export type ChiefGmailPreviewDto = Schema<'ChiefGmailPreviewDto'>
export type ChiefGmailImportRequest = Schema<'ChiefGmailImportRequest'>
export type ChiefCalendarFreeBusyRequest = Schema<'ChiefCalendarFreeBusyRequest'>
export type ChiefCalendarFreeBusyDto = Schema<'ChiefCalendarFreeBusyDto'>
export type ChiefGoogleDriveSelectionDto = Schema<'ChiefGoogleDriveSelectionDto'>
export type ChiefTurnRequest = Schema<'ChiefTurnRequest'>
export type ChiefPlanRequest = Schema<'ChiefPlanRequest'>
export type ChiefCandidateDto = Schema<'ChiefCandidateDto'>
export type ChiefDecisionSuggestionDto = Schema<'ChiefDecisionSuggestionDto'>
export type ChiefDecisionDto = Schema<'ChiefDecisionDto'>
export type ChiefDecisionResolveRequest = Schema<'ChiefDecisionResolveRequest'>
export type ChiefProposalDto = Schema<'ChiefProposalDto'>
export type ChiefConversationDto = Schema<'ChiefConversationDto'>
export type ChiefProposalCorrectionRequest = Schema<'ChiefProposalCorrectionRequest'>
export type ChiefCommitRequest = Schema<'ChiefCommitRequest'>
export type ChiefCommitDto = Schema<'ChiefCommitDto'>
export type ChiefProjectDto = Schema<'ChiefProjectDto'>
export type ChiefAssignmentDto = Schema<'ChiefAssignmentDto'>
export type ChiefTodayDto = Schema<'ChiefTodayDto'>
export type ChiefAssignmentCompleteRequest = Schema<'ChiefAssignmentCompleteRequest'>
export type ChiefDelegationCandidateDto = Schema<'ChiefDelegationCandidateDto'>
export type ChiefProjectGrantDto = Schema<'ChiefProjectGrantDto'>
export type ChiefDelegationRequest = Schema<'ChiefDelegationRequest'>
export type ChiefAssignmentReviewRequest = Schema<'ChiefAssignmentReviewRequest'>
type LogoutResult =
  paths['/api/auth/logout']['post']['responses'][200]['content']['application/json']['data']
type DeleteInsightResult =
  paths['/api/workspaces/{workspaceId}/executives/{executiveId}/insights/{id}/delete']['post']['responses'][200]['content']['application/json']['data']
type WireProblemDetails =
  paths['/api/session']['get']['responses'][400]['content']['application/problem+json']

export interface Scope {
  workspaceId: string
  executiveId: string
}
// Normalized UI errors, not a second wire DTO. Validation `errors` are documented
// HTTP extensions and are parsed from unknown data rather than trusted casts.
export interface ProblemDetails extends Pick<
  WireProblemDetails,
  'status' | 'title' | 'detail' | 'code' | 'traceId'
> {
  errors: Record<string, string[]>
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function problemFrom(value: unknown, status: number): ProblemDetails {
  const data = isRecord(value) ? value : {}
  const errors: Record<string, string[]> = {}
  if (isRecord(data['errors'])) {
    for (const [field, messages] of Object.entries(data['errors'])) {
      if (Array.isArray(messages)) {
        errors[field] = messages.filter((message): message is string => typeof message === 'string')
      }
    }
  }
  return {
    status,
    title: typeof data['title'] === 'string' ? data['title'] : 'Request could not be completed',
    detail:
      typeof data['detail'] === 'string'
        ? data['detail']
        : `The API returned HTTP ${status}. Retry or contact your workspace administrator.`,
    code: typeof data['code'] === 'string' ? data['code'] : 'requestFailed',
    traceId: typeof data['traceId'] === 'string' ? data['traceId'] : '',
    errors,
  }
}

export class ApiError extends Error {
  readonly problem: ProblemDetails
  constructor(problem: ProblemDetails) {
    super(problem.detail)
    this.name = 'ApiError'
    this.problem = problem
  }
}

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  body?: object | FormData
  signal?: AbortSignal | undefined
  idempotencyKey?: string
}

export class EditorialApi {
  private csrfToken = ''

  private async request<T>(
    path: string,
    options: RequestOptions = {},
    expectNoContent = false,
  ): Promise<T> {
    const method = options.method ?? 'GET'
    const headers: Record<string, string> = { Accept: 'application/json' }
    if (method !== 'GET') {
      if (!this.csrfToken) {
        throw new Error(
          'The session security token is missing. Reload the session before trying again.',
        )
      }
      headers['X-CSRF-TOKEN'] = this.csrfToken
    }
    const multipart = options.body instanceof FormData
    // Let the browser supply the multipart boundary. Antiforgery and same-origin
    // credentials still apply; never send client-supplied identity headers.
    if (options.body !== undefined && !multipart) headers['Content-Type'] = 'application/json'
    if (options.idempotencyKey) headers['Idempotency-Key'] = options.idempotencyKey
    let response: Response
    try {
      response = await fetch(path, {
        method,
        headers,
        credentials: 'same-origin',
        cache: 'no-store',
        ...(options.body !== undefined
          ? {
              body: options.body instanceof FormData ? options.body : JSON.stringify(options.body),
            }
          : {}),
        ...(options.signal ? { signal: options.signal } : {}),
      })
    } catch (error) {
      if (error instanceof DOMException && error.name === 'AbortError') throw error
      throw new Error(
        'The API could not be reached. Check the local backend on port 5180. The outcome is unconfirmed; your form text is kept. Reload current server state before retrying.',
      )
    }
    if (response.status === 204) {
      if (!expectNoContent) {
        throw new Error(
          'The API returned no data where a result was required. Reload server state before retrying.',
        )
      }
      return undefined as T
    }
    if (expectNoContent && response.ok) {
      throw new Error(
        'The API returned an unexpected response. Reload server state before retrying.',
      )
    }
    let payload: unknown
    try {
      payload = await response.json()
    } catch {
      if (!response.ok) throw new ApiError(problemFrom(null, response.status))
      throw new Error(
        'The API returned an unreadable response. No operation has been confirmed; reload the current server state before retrying.',
      )
    }
    if (!response.ok) throw new ApiError(problemFrom(payload, response.status))
    if (!isRecord(payload) || !('data' in payload) || payload['data'] === null) {
      throw new Error(
        'The API response did not match the agreed data envelope. No success has been confirmed.',
      )
    }
    // Transport boundary only: DTOs are the shared server contract, not client-created fallback data.
    return payload['data'] as T
  }

  async session(signal?: AbortSignal): Promise<SessionDto> {
    const session = await this.request<SessionDto>('/api/session', { signal })
    this.csrfToken = session.csrfToken
    return session
  }
  async login(personaId: string): Promise<SessionDto> {
    await this.request<AccountDto>('/api/auth/demo', {
      method: 'POST',
      body: { personaId } satisfies DemoLoginRequest,
    })
    this.csrfToken = ''
    return this.session()
  }
  async logout(): Promise<SessionDto> {
    await this.request<LogoutResult>('/api/auth/logout', { method: 'POST' })
    this.csrfToken = ''
    return this.session()
  }
  chiefConversations(signal?: AbortSignal) {
    return this.request<ChiefConversationDto[]>('/api/chief/conversations', { signal })
  }
  chiefConversation(id: string, signal?: AbortSignal) {
    return this.request<ChiefConversationDto>(
      `/api/chief/conversations/${encodeURIComponent(id)}`,
      { signal },
    )
  }
  startChiefConversation(body: ChiefStartRequest, idempotencyKey: string) {
    return this.request<ChiefConversationDto>('/api/chief/conversations', {
      method: 'POST',
      body,
      idempotencyKey,
    })
  }
  chiefDictation(file: File, locale: string, conversationId?: string) {
    const body = new FormData()
    body.append('file', file)
    body.append('locale', locale)
    body.append('consentToProcessing', 'true')
    const path = conversationId
      ? `/api/chief/conversations/${encodeURIComponent(conversationId)}/dictation`
      : '/api/chief/dictation'
    return this.request<ChiefDictationDto>(path, { method: 'POST', body })
  }
  chiefSources(conversationId: string, signal?: AbortSignal) {
    return this.request<ChiefSourceSummaryDto[]>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/sources`,
      { signal },
    )
  }
  chiefSource(conversationId: string, sourceId: string) {
    return this.request<ChiefSourceDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/sources/${encodeURIComponent(sourceId)}`,
    )
  }
  uploadChiefSource(conversationId: string, file: File, idempotencyKey: string) {
    const body = new FormData()
    body.append('file', file)
    return this.request<ChiefSourceDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/sources`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  deleteChiefSource(conversationId: string, sourceId: string) {
    return this.request<{ deleted: boolean }>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/sources/${encodeURIComponent(sourceId)}`,
      { method: 'DELETE' },
    )
  }
  chiefConversationWebsites(conversationId: string, signal?: AbortSignal) {
    return this.request<ChiefConversationWebsiteDto[]>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/websites`,
      { signal },
    )
  }
  fetchChiefConversationWebsite(
    conversationId: string,
    body: ChiefConversationWebsiteRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefConversationWebsiteDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/websites`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  reviewChiefConversationWebsite(
    conversationId: string,
    websiteId: string,
    body: ChiefConversationWebsiteReviewRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefConversationWebsiteDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/websites/${encodeURIComponent(websiteId)}/review`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  chiefPlanningPassages(conversationId: string, signal?: AbortSignal) {
    return this.request<ChiefPlanningPassageDto[]>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/planning-passages`,
      { signal },
    )
  }
  selectChiefPlanningPassage(
    conversationId: string,
    body: ChiefPlanningPassageRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefPlanningPassageDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/planning-passages`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  removeChiefPlanningPassage(
    conversationId: string,
    passageId: string,
    expectedVersion: number,
    idempotencyKey: string,
  ) {
    return this.request<void>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/planning-passages/${encodeURIComponent(passageId)}?expectedVersion=${expectedVersion}`,
      { method: 'DELETE', idempotencyKey },
      true,
    )
  }
  chiefAvailabilitySelections(conversationId: string, signal?: AbortSignal) {
    return this.request<ChiefAvailabilitySelectionDto[]>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/availability-selections`,
      { signal },
    )
  }
  selectChiefAvailability(
    conversationId: string,
    body: ChiefAvailabilitySelectionRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefAvailabilitySelectionDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/availability-selections`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  removeChiefAvailability(
    conversationId: string,
    selectionId: string,
    expectedVersion: number,
    idempotencyKey: string,
  ) {
    return this.request<void>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/availability-selections/${encodeURIComponent(selectionId)}?expectedVersion=${expectedVersion}`,
      { method: 'DELETE', idempotencyKey },
      true,
    )
  }
  chiefGoogleConnection(signal?: AbortSignal) {
    return this.request<ChiefGoogleConnectionDto>('/api/chief/google/connection', { signal })
  }
  chiefGoogleConnections(signal?: AbortSignal) {
    return this.request<ChiefGoogleCapabilityConnectionDto[]>('/api/chief/google/connections', {
      signal,
    })
  }
  connectChiefGoogle(conversationId: string) {
    return this.request<ChiefGoogleConnectDto>('/api/chief/google/connect', {
      method: 'POST',
      body: { conversationId },
    })
  }
  connectChiefGoogleCapability(conversationId: string, capability: 'gmail' | 'calendar') {
    return this.request<ChiefGoogleConnectDto>(
      `/api/chief/google/capabilities/${capability}/connect`,
      { method: 'POST', body: { conversationId } },
    )
  }
  disconnectChiefGoogle() {
    return this.request<ChiefGoogleDisconnectDto>('/api/chief/google/connection', {
      method: 'DELETE',
    })
  }
  chiefDriveSelections(conversationId: string, signal?: AbortSignal) {
    return this.request<ChiefGoogleDriveSelectionDto[]>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/drive-selections`,
      { signal },
    )
  }
  selectChiefDriveFile(conversationId: string, fileId: string) {
    return this.request<ChiefGoogleDriveSelectionDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/drive-selections`,
      { method: 'POST', body: { fileId } },
    )
  }
  removeChiefDriveFile(conversationId: string, fileId: string) {
    return this.request<{ removed: boolean }>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/drive-selections/${encodeURIComponent(fileId)}`,
      { method: 'DELETE' },
    )
  }
  importChiefDriveFile(conversationId: string, fileId: string, idempotencyKey: string) {
    return this.request<ChiefSourceDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/drive-selections/${encodeURIComponent(fileId)}/import`,
      { method: 'POST', idempotencyKey },
    )
  }
  searchChiefGmail(conversationId: string, query: string) {
    return this.request<ChiefGmailSearchDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/gmail/search`,
      { method: 'POST', body: { query } satisfies ChiefGmailSearchRequest },
    )
  }
  previewChiefGmail(conversationId: string, messageId: string) {
    return this.request<ChiefGmailPreviewDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/gmail/preview`,
      { method: 'POST', body: { messageId } satisfies ChiefGmailMessageRequest },
    )
  }
  importChiefGmail(conversationId: string, messageId: string, idempotencyKey: string) {
    return this.request<ChiefSourceDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/gmail/import`,
      {
        method: 'POST',
        body: { messageId, importConsent: true } satisfies ChiefGmailImportRequest,
        idempotencyKey,
      },
    )
  }
  chiefCalendarFreeBusy(conversationId: string, timeMin: string, timeMax: string) {
    return this.request<ChiefCalendarFreeBusyDto>(
      `/api/chief/conversations/${encodeURIComponent(conversationId)}/google/calendar/freebusy`,
      {
        method: 'POST',
        body: { timeMin, timeMax, readConsent: true } satisfies ChiefCalendarFreeBusyRequest,
      },
    )
  }
  appendChiefTurn(id: string, body: ChiefTurnRequest, idempotencyKey: string) {
    return this.request<ChiefConversationDto>(
      `/api/chief/conversations/${encodeURIComponent(id)}/turns`,
      {
        method: 'POST',
        body,
        idempotencyKey,
      },
    )
  }
  retryChiefPlan(id: string, body: ChiefPlanRequest) {
    return this.request<ChiefConversationDto>(
      `/api/chief/conversations/${encodeURIComponent(id)}/plan`,
      {
        method: 'POST',
        body,
      },
    )
  }
  correctChiefProposal(id: string, body: ChiefProposalCorrectionRequest) {
    return this.request<ChiefConversationDto>(
      `/api/chief/conversations/${encodeURIComponent(id)}/proposal`,
      {
        method: 'PUT',
        body,
      },
    )
  }
  commitChiefConversation(id: string, body: ChiefCommitRequest, idempotencyKey: string) {
    return this.request<ChiefCommitDto>(
      `/api/chief/conversations/${encodeURIComponent(id)}/commit`,
      {
        method: 'POST',
        body,
        idempotencyKey,
      },
    )
  }
  chiefToday(signal?: AbortSignal) {
    return this.request<ChiefTodayDto>('/api/today', { signal })
  }
  chiefProjects(workspaceId: string, signal?: AbortSignal) {
    return this.request<ChiefProjectDto[]>(`${workspacePath(workspaceId)}/projects`, { signal })
  }
  chiefProject(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefProjectDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}`,
      { signal },
    )
  }
  chiefProjectPassages(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefProjectSourcePassageDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/source-passages`,
      { signal },
    )
  }
  chiefProjectWebsites(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefProjectWebsiteDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/websites`,
      { signal },
    )
  }
  chiefResearchRuns(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefResearchRunDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs`,
      { signal },
    )
  }
  chiefDiscoveryRuns(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefDiscoveryRunDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/discovery-runs`,
      { signal },
    )
  }
  chiefFundingReadiness(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<Schema<'ChiefFundingReadinessDto'>>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/funding-readiness`,
      { signal },
    )
  }
  startChiefDiscoveryRun(
    workspaceId: string,
    projectId: string,
    body: ChiefDiscoveryRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefDiscoveryRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/discovery-runs`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  cancelChiefDiscoveryRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefDiscoveryVersionRequest,
  ) {
    return this.request<ChiefDiscoveryRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/discovery-runs/${encodeURIComponent(runId)}/cancel`,
      { method: 'POST', body },
    )
  }
  retryChiefDiscoveryRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefDiscoveryVersionRequest,
  ) {
    return this.request<ChiefDiscoveryRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/discovery-runs/${encodeURIComponent(runId)}/retry`,
      { method: 'POST', body },
    )
  }
  deleteChiefDiscoveryRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    expectedVersion: number,
  ) {
    return this.request<void>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/discovery-runs/${encodeURIComponent(runId)}?expectedVersion=${encodeURIComponent(expectedVersion)}`,
      { method: 'DELETE' },
      true,
    )
  }
  chiefScoutRuns(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefScoutRunDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs`,
      { signal },
    )
  }
  chiefScoutRun(workspaceId: string, projectId: string, runId: string, signal?: AbortSignal) {
    return this.request<ChiefScoutRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs/${encodeURIComponent(runId)}`,
      { signal },
    )
  }
  startChiefScoutRun(
    workspaceId: string,
    projectId: string,
    body: ChiefScoutStartRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefScoutRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  cancelChiefScoutRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefScoutVersionRequest,
  ) {
    return this.request<ChiefScoutRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs/${encodeURIComponent(runId)}/cancel`,
      { method: 'POST', body },
    )
  }
  retryChiefScoutRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefScoutVersionRequest,
  ) {
    return this.request<ChiefScoutRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs/${encodeURIComponent(runId)}/retry`,
      { method: 'POST', body },
    )
  }
  reviewChiefScoutPage(
    workspaceId: string,
    projectId: string,
    runId: string,
    pageId: string,
    body: ChiefScoutPageReviewRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefScoutRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs/${encodeURIComponent(runId)}/pages/${encodeURIComponent(pageId)}/review`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  deleteChiefScoutRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    expectedVersion: number,
  ) {
    return this.request<void>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/scout-runs/${encodeURIComponent(runId)}?expectedVersion=${encodeURIComponent(expectedVersion)}`,
      { method: 'DELETE' },
      true,
    )
  }
  chiefResearchRun(workspaceId: string, projectId: string, runId: string, signal?: AbortSignal) {
    return this.request<ChiefResearchRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs/${encodeURIComponent(runId)}`,
      { signal },
    )
  }
  deleteChiefResearchRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    expectedVersion: number,
  ) {
    return this.request<void>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs/${encodeURIComponent(runId)}?expectedVersion=${encodeURIComponent(expectedVersion)}`,
      { method: 'DELETE' },
      true,
    )
  }
  startChiefResearchRun(
    workspaceId: string,
    projectId: string,
    body: ChiefResearchRunRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefResearchRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  reviewChiefResearchRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefResearchReviewRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefResearchRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs/${encodeURIComponent(runId)}/review`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  retryChiefResearchRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefResearchRetryRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefResearchRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs/${encodeURIComponent(runId)}/retry`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  cancelChiefResearchRun(
    workspaceId: string,
    projectId: string,
    runId: string,
    body: ChiefResearchCancelRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefResearchRunDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/research-runs/${encodeURIComponent(runId)}/cancel`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  chiefWebsiteWatches(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefWebsiteWatchDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches`,
      { signal },
    )
  }
  chiefWebsiteWatch(workspaceId: string, projectId: string, watchId: string, signal?: AbortSignal) {
    return this.request<ChiefWebsiteWatchDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}`,
      { signal },
    )
  }
  deleteChiefWebsiteWatch(
    workspaceId: string,
    projectId: string,
    watchId: string,
    expectedVersion: number,
  ) {
    return this.request<void>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}?expectedVersion=${encodeURIComponent(expectedVersion)}`,
      { method: 'DELETE' },
      true,
    )
  }
  createChiefWebsiteWatch(
    workspaceId: string,
    projectId: string,
    body: ChiefWebsiteWatchCreateRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefWebsiteWatchDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  pauseChiefWebsiteWatch(
    workspaceId: string,
    projectId: string,
    watchId: string,
    body: ChiefWebsiteWatchVersionRequest,
  ) {
    return this.request<ChiefWebsiteWatchDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}/pause`,
      { method: 'POST', body },
    )
  }
  resumeChiefWebsiteWatch(
    workspaceId: string,
    projectId: string,
    watchId: string,
    body: ChiefWebsiteWatchResumeRequest,
  ) {
    return this.request<ChiefWebsiteWatchDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}/resume`,
      { method: 'POST', body },
    )
  }
  stopChiefWebsiteWatch(
    workspaceId: string,
    projectId: string,
    watchId: string,
    body: ChiefWebsiteWatchVersionRequest,
  ) {
    return this.request<ChiefWebsiteWatchDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}/stop`,
      { method: 'POST', body },
    )
  }
  chiefWebsiteWatchChecks(
    workspaceId: string,
    projectId: string,
    watchId: string,
    signal?: AbortSignal,
  ) {
    return this.request<ChiefWebsiteWatchCheckDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}/checks`,
      { signal },
    )
  }
  reviewChiefWebsiteWatchCheck(
    workspaceId: string,
    projectId: string,
    watchId: string,
    checkId: string,
    body: ChiefWebsiteWatchCheckReviewRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefWebsiteWatchCheckDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/website-watches/${encodeURIComponent(watchId)}/checks/${encodeURIComponent(checkId)}/review`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  fetchChiefProjectWebsite(
    workspaceId: string,
    projectId: string,
    body: ChiefProjectWebsiteRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefProjectWebsiteDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/websites`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  reviewChiefProjectWebsite(
    workspaceId: string,
    projectId: string,
    websiteId: string,
    body: ChiefProjectWebsiteReviewRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefProjectWebsiteDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/websites/${encodeURIComponent(websiteId)}/review`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  removeChiefProjectWebsite(
    workspaceId: string,
    projectId: string,
    websiteId: string,
    expectedVersion: number,
  ) {
    return this.request<void>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/websites/${encodeURIComponent(websiteId)}?expectedVersion=${expectedVersion}`,
      { method: 'DELETE' },
      true,
    )
  }
  shareChiefSourcePassage(
    workspaceId: string,
    projectId: string,
    body: ChiefProjectSourcePassageRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefProjectSourcePassageDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/source-passages`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  startChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: VersionRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/start`,
      {
        method: 'POST',
        body: versioned(body),
      },
    )
  }
  claimChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: VersionRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/claim`,
      { method: 'POST', body: versioned(body), idempotencyKey },
    )
  }
  chiefDelegationCandidates(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefDelegationCandidateDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/delegation-candidates`,
      { signal },
    )
  }
  chiefProjectGrants(workspaceId: string, projectId: string, signal?: AbortSignal) {
    return this.request<ChiefProjectGrantDto[]>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/grants`,
      { signal },
    )
  }
  revokeChiefProjectGrant(
    workspaceId: string,
    projectId: string,
    accountId: string,
    body: VersionRequest,
  ) {
    return this.request<ChiefProjectGrantDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/grants/${encodeURIComponent(accountId)}/revoke`,
      { method: 'POST', body: versioned(body) },
    )
  }
  delegateChiefAssignment(
    workspaceId: string,
    projectId: string,
    body: ChiefDelegationRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  acceptChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: VersionRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/accept`,
      { method: 'POST', body: versioned(body) },
    )
  }
  declineChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: VersionRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/decline`,
      { method: 'POST', body: versioned(body) },
    )
  }
  submitChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: ChiefAssignmentCompleteRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/submit`,
      { method: 'POST', body },
    )
  }
  reviewChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: ChiefAssignmentReviewRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/review`,
      { method: 'POST', body },
    )
  }
  completeChiefAssignment(
    workspaceId: string,
    projectId: string,
    assignmentId: string,
    body: ChiefAssignmentCompleteRequest,
  ) {
    return this.request<ChiefAssignmentDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/assignments/${encodeURIComponent(assignmentId)}/complete`,
      {
        method: 'POST',
        body,
      },
    )
  }
  resolveChiefDecision(
    workspaceId: string,
    projectId: string,
    decisionId: string,
    body: ChiefDecisionResolveRequest,
    idempotencyKey: string,
  ) {
    return this.request<ChiefDecisionDto>(
      `${workspacePath(workspaceId)}/projects/${encodeURIComponent(projectId)}/decisions/${encodeURIComponent(decisionId)}/resolve`,
      { method: 'POST', body, idempotencyKey },
    )
  }
  workspaces(signal?: AbortSignal) {
    return this.request<WorkspaceDto[]>('/api/workspaces', { signal })
  }
  organizations(signal?: AbortSignal) {
    return this.request<OrganizationDto[]>('/api/organizations', { signal })
  }
  createOrganization(body: CreateOrganizationRequest) {
    return this.request<OrganizationDto>('/api/organizations', { method: 'POST', body })
  }
  createWorkspace(body: CreateWorkspaceRequest) {
    return this.request<WorkspaceDto>('/api/workspaces', { method: 'POST', body })
  }
  members(workspaceId: string, signal?: AbortSignal) {
    return this.request<MemberDto[]>(`${workspacePath(workspaceId)}/members`, { signal })
  }
  updateMember(workspaceId: string, accountId: string, body: UpdateMemberRequest) {
    return this.request<MemberDto>(
      `${workspacePath(workspaceId)}/members/${encodeURIComponent(accountId)}`,
      { method: 'PUT', body: versioned(body) },
    )
  }
  invitations(workspaceId: string, signal?: AbortSignal) {
    return this.request<InvitationDto[]>(`${workspacePath(workspaceId)}/invitations`, { signal })
  }
  createInvitation(workspaceId: string, body: CreateInvitationRequest) {
    return this.request<CreatedInvitationDto>(`${workspacePath(workspaceId)}/invitations`, {
      method: 'POST',
      body,
    })
  }
  revokeInvitation(workspaceId: string, id: string, body: VersionRequest) {
    return this.request<InvitationDto>(
      `${workspacePath(workspaceId)}/invitations/${encodeURIComponent(id)}/revoke`,
      { method: 'POST', body: versioned(body) },
    )
  }
  acceptInvitation(body: AcceptInvitationRequest) {
    return this.request<WorkspaceDto>('/api/invitations/accept', { method: 'POST', body })
  }
  privateAccess(scope: Scope, signal?: AbortSignal) {
    return this.request<PrivateAccessDto[]>(`${scopePath(scope)}/private-access`, { signal })
  }
  privateAccessCandidates(scope: Scope, signal?: AbortSignal) {
    return this.request<AccountDto[]>(`${scopePath(scope)}/private-access/candidates`, { signal })
  }
  setPrivateAccess(scope: Scope, body: SetPrivateAccessRequest) {
    return this.request<PrivateAccessDto>(`${scopePath(scope)}/private-access`, {
      method: 'PUT',
      body: versioned(body),
    })
  }
  executives(workspaceId: string, signal?: AbortSignal) {
    return this.request<ExecutiveDto[]>(`${workspacePath(workspaceId)}/executives`, { signal })
  }
  createExecutive(workspaceId: string, body: CreateExecutiveRequest) {
    return this.request<ExecutiveDto>(`${workspacePath(workspaceId)}/executives`, {
      method: 'POST',
      body,
    })
  }
  dictateProfile(workspaceId: string, file: File, locale: string, signal?: AbortSignal) {
    const body = new FormData()
    body.append('file', file)
    body.append('locale', locale)
    body.append('consentToProcessing', 'true')
    return this.request<ProfileDictationDto>(`${workspacePath(workspaceId)}/profile-dictation`, {
      method: 'POST',
      body,
      signal,
    })
  }
  updateExecutive(scope: Scope, body: UpdateExecutiveRequest) {
    return this.request<ExecutiveDto>(scopePath(scope), { method: 'PUT', body: versioned(body) })
  }
  insights(scope: Scope, search = '', signal?: AbortSignal) {
    const query = search.trim() ? `?search=${encodeURIComponent(search.trim())}` : ''
    return this.request<InsightDto[]>(`${scopePath(scope)}/insights${query}`, { signal })
  }
  createInsight(scope: Scope, body: CreateInsightRequest, signal?: AbortSignal) {
    return this.request<InsightDto>(`${scopePath(scope)}/insights`, {
      method: 'POST',
      body,
      signal,
    })
  }
  correctInsight(scope: Scope, id: string, body: CorrectInsightRequest) {
    return this.request<InsightDto>(`${scopePath(scope)}/insights/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: versioned(body),
    })
  }
  deleteInsight(scope: Scope, id: string, body: VersionRequest) {
    return this.request<DeleteInsightResult>(
      `${scopePath(scope)}/insights/${encodeURIComponent(id)}/delete`,
      { method: 'POST', body: versioned(body) },
    )
  }
  internalQuery(scope: Scope, body: InternalQueryRequest) {
    return this.request<InternalAnswerDto>(`${scopePath(scope)}/internal/query`, {
      method: 'POST',
      body,
    })
  }
  exportInternalLibrary(scope: Scope) {
    return this.request<InsightDto[]>(`${scopePath(scope)}/internal/library-export`, {
      method: 'POST',
    })
  }
  interviews(scope: Scope, signal?: AbortSignal) {
    return this.request<InterviewDto[]>(`${scopePath(scope)}/interviews`, { signal })
  }
  createInterview(scope: Scope, body: CreateInterviewRequest, signal?: AbortSignal) {
    return this.request<InterviewDto>(`${scopePath(scope)}/interviews`, {
      method: 'POST',
      body,
      signal,
    })
  }
  saveInterviewTurn(scope: Scope, id: string, body: InterviewTurnRequest, signal?: AbortSignal) {
    return this.request<InterviewDto>(
      `${scopePath(scope)}/interviews/${encodeURIComponent(id)}/turns`,
      {
        method: 'POST',
        body: { ...versioned(body), questionIndex: integer(body.questionIndex) },
        signal,
      },
    )
  }
  interviewState(scope: Scope, id: string, body: InterviewStateRequest, signal?: AbortSignal) {
    return this.request<InterviewDto>(
      `${scopePath(scope)}/interviews/${encodeURIComponent(id)}/state`,
      { method: 'POST', body: versioned(body), signal },
    )
  }
  acceptInterview(scope: Scope, id: string, body: AcceptInterviewRequest, signal?: AbortSignal) {
    return this.request<InsightDto>(
      `${scopePath(scope)}/interviews/${encodeURIComponent(id)}/accept`,
      { method: 'POST', body: versioned(body), signal },
    )
  }
  recordings(scope: Scope, signal?: AbortSignal) {
    return this.request<RecordingDto[]>(`${scopePath(scope)}/recordings`, { signal })
  }
  uploadRecording(scope: Scope, file: File, consentToProcessing: boolean, signal?: AbortSignal) {
    if (!consentToProcessing)
      throw new Error('Explicit consent is required before uploading audio for processing.')
    const body = new FormData()
    body.append('file', file, file.name)
    body.append('consentToProcessing', 'true')
    return this.request<RecordingDto>(`${scopePath(scope)}/recordings`, {
      method: 'POST',
      body,
      signal,
    })
  }
  transcribeRecording(
    scope: Scope,
    id: string,
    body: VersionRequest,
    idempotencyKey: string,
    signal?: AbortSignal,
  ) {
    return this.request<JobDto>(
      `${scopePath(scope)}/recordings/${encodeURIComponent(id)}/transcribe`,
      { method: 'POST', body: versioned(body), idempotencyKey, signal },
    )
  }
  correctTranscript(
    scope: Scope,
    id: string,
    body: CorrectTranscriptRequest,
    signal?: AbortSignal,
  ) {
    return this.request<RecordingDto>(
      `${scopePath(scope)}/recordings/${encodeURIComponent(id)}/transcript`,
      { method: 'PUT', body: versioned(body), signal },
    )
  }
  acceptRecording(scope: Scope, id: string, body: AcceptRecordingRequest, signal?: AbortSignal) {
    return this.request<InsightDto>(
      `${scopePath(scope)}/recordings/${encodeURIComponent(id)}/accept`,
      { method: 'POST', body: versioned(body), signal },
    )
  }
  deleteRecording(scope: Scope, id: string, body: VersionRequest, signal?: AbortSignal) {
    return this.request<{ deleted: boolean }>(
      `${scopePath(scope)}/recordings/${encodeURIComponent(id)}/delete`,
      { method: 'POST', body: versioned(body), signal },
    )
  }
  jobs(scope: Scope, signal?: AbortSignal) {
    return this.request<JobDto[]>(`${scopePath(scope)}/jobs`, { signal })
  }
  job(scope: Scope, id: string, signal?: AbortSignal) {
    return this.request<JobDto>(`${scopePath(scope)}/jobs/${encodeURIComponent(id)}`, { signal })
  }
  retryJob(
    scope: Scope,
    id: string,
    body: VersionRequest,
    idempotencyKey: string,
    signal?: AbortSignal,
  ) {
    return this.request<JobDto>(`${scopePath(scope)}/jobs/${encodeURIComponent(id)}/retry`, {
      method: 'POST',
      body: versioned(body),
      idempotencyKey,
      signal,
    })
  }
  generationJob(scope: Scope, body: CreateDraftRequest, key: string) {
    return this.request<JobDto>(`${scopePath(scope)}/generation-jobs`, {
      method: 'POST',
      body,
      idempotencyKey: key,
    })
  }
  internalGenerationJob(scope: Scope, body: CreateInternalDraftRequest, key: string) {
    return this.request<JobDto>(`${scopePath(scope)}/internal/generation-jobs`, {
      method: 'POST',
      body,
      idempotencyKey: key,
    })
  }
  revisionJob(scope: Scope, id: string, body: ReviseDraftRequest, key: string) {
    return this.request<JobDto>(
      `${scopePath(scope)}/drafts/${encodeURIComponent(id)}/revision-jobs`,
      { method: 'POST', body: versioned(body), idempotencyKey: key },
    )
  }
  sources(scope: Scope, signal?: AbortSignal) {
    return this.request<SourceDto[]>(`${scopePath(scope)}/sources`, { signal })
  }
  createSource(scope: Scope, body: CreateSourceRequest) {
    return this.request<SourceDto>(`${scopePath(scope)}/sources`, { method: 'POST', body })
  }
  updateSource(scope: Scope, id: string, body: UpdateSourceRequest) {
    return this.request<SourceDto>(`${scopePath(scope)}/sources/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: versioned(body),
    })
  }
  runSource(scope: Scope, id: string, expectedVersion: number, key: string) {
    return this.request<JobDto>(`${scopePath(scope)}/sources/${encodeURIComponent(id)}/run`, {
      method: 'POST',
      body: { expectedVersion },
      idempotencyKey: key,
    })
  }
  opportunities(scope: Scope, signal?: AbortSignal) {
    return this.request<OpportunityDto[]>(`${scopePath(scope)}/opportunities`, { signal })
  }
  matchOpportunities(scope: Scope) {
    return this.request<OpportunityDto[]>(`${scopePath(scope)}/opportunities/match`, {
      method: 'POST',
    })
  }
  opportunityAction(scope: Scope, id: string, body: OpportunityActionRequest) {
    return this.request<OpportunityDto>(
      `${scopePath(scope)}/opportunities/${encodeURIComponent(id)}/action`,
      { method: 'POST', body: versioned(body) },
    )
  }
  queue(scope: Scope, signal?: AbortSignal) {
    return this.request<EditorialQueueDto>(`${scopePath(scope)}/queue`, { signal })
  }
  metrics(scope: Scope, signal?: AbortSignal) {
    return this.request<MetricsDto>(`${scopePath(scope)}/metrics`, { signal })
  }
  activeTime(scope: Scope, draftId: string, minutes: number) {
    return this.request<unknown>(`${scopePath(scope)}/active-time`, {
      method: 'POST',
      body: { draftId, minutes },
    })
  }
  scorecard(scope: Scope, signal?: AbortSignal) {
    return this.request<PilotMetricDto[]>(`${scopePath(scope)}/scorecard`, { signal })
  }
  updateScorecard(scope: Scope, key: string, body: UpdatePilotMetricRequest) {
    return this.request<PilotMetricDto>(
      `${scopePath(scope)}/scorecard/${encodeURIComponent(key)}`,
      { method: 'PUT', body: versioned(body) },
    )
  }
  excerpts(scope: Scope, signal?: AbortSignal) {
    return this.request<ExcerptDto[]>(`${scopePath(scope)}/excerpts`, { signal })
  }
  eligibleExcerpts(scope: Scope, signal?: AbortSignal) {
    return this.request<PublicExcerptDto[]>(`${scopePath(scope)}/excerpts/eligible`, { signal })
  }
  createExcerpt(scope: Scope, body: CreateExcerptRequest) {
    return this.request<ExcerptDto>(`${scopePath(scope)}/excerpts`, {
      method: 'POST',
      body: {
        ...body,
        insightVersion: integer(body.insightVersion),
        start: integer(body.start),
        length: integer(body.length),
      },
    })
  }
  clearance(scope: Scope, id: string, action: 'clear' | 'revoke', body: ClearanceRequest) {
    return this.request<ExcerptDto>(
      `${scopePath(scope)}/excerpts/${encodeURIComponent(id)}/${action}`,
      { method: 'POST', body: versioned(body) },
    )
  }
  clearanceHistory(scope: Scope, id: string, signal?: AbortSignal) {
    return this.request<ClearanceEventDto[]>(
      `${scopePath(scope)}/excerpts/${encodeURIComponent(id)}/history`,
      { signal },
    )
  }
  signals(scope: Scope, signal?: AbortSignal) {
    return this.request<SignalDto[]>(`${scopePath(scope)}/signals`, { signal })
  }
  createSignal(scope: Scope, body: CreateSignalRequest) {
    return this.request<SignalDto>(`${scopePath(scope)}/signals`, { method: 'POST', body })
  }
  updateSignal(scope: Scope, id: string, body: UpdateSignalRequest) {
    return this.request<SignalDto>(`${scopePath(scope)}/signals/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: versioned(body),
    })
  }
  drafts(scope: Scope, signal?: AbortSignal) {
    return this.request<DraftDto[]>(`${scopePath(scope)}/drafts`, { signal })
  }
  draft(scope: Scope, id: string, signal?: AbortSignal) {
    return this.request<DraftDto>(`${scopePath(scope)}/drafts/${encodeURIComponent(id)}`, {
      signal,
    })
  }
  createDraft(scope: Scope, body: CreateDraftRequest) {
    return this.request<DraftDto>(`${scopePath(scope)}/drafts`, { method: 'POST', body })
  }
  editDraft(scope: Scope, id: string, body: EditDraftRequest) {
    return this.request<DraftDto>(`${scopePath(scope)}/drafts/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: versioned(body),
    })
  }
  checkClaim(scope: Scope, id: string, body: ResolveClaimRequest) {
    return this.request<DraftDto>(
      `${scopePath(scope)}/drafts/${encodeURIComponent(id)}/claims/check`,
      { method: 'POST', body: versioned(body) },
    )
  }
  command(
    scope: Scope,
    id: string,
    command: 'submit' | 'request-changes' | 'approve',
    body: DraftCommandRequest,
  ) {
    return this.request<DraftDto>(
      `${scopePath(scope)}/drafts/${encodeURIComponent(id)}/${command}`,
      { method: 'POST', body: versioned(body) },
    )
  }
  versions(scope: Scope, id: string, signal?: AbortSignal) {
    return this.request<DraftVersionSummaryDto[]>(
      `${scopePath(scope)}/drafts/${encodeURIComponent(id)}/versions`,
      { signal },
    )
  }
  exportDraft(scope: Scope, id: string, body: ExportRequest, idempotencyKey: string) {
    return this.request<ExportDto>(`${scopePath(scope)}/drafts/${encodeURIComponent(id)}/export`, {
      method: 'POST',
      body: versioned(body),
      idempotencyKey,
    })
  }
  exportInternalDraft(scope: Scope, id: string, body: ExportRequest, idempotencyKey: string) {
    return this.request<ExportDto>(
      `${scopePath(scope)}/internal/drafts/${encodeURIComponent(id)}/export`,
      { method: 'POST', body: versioned(body), idempotencyKey },
    )
  }
}

function integer(value: number | string): number {
  // OpenAPI currently permits numeric strings; the agreed HTTP wire contract is
  // integer-only. Do not silently coerce revisions or emit string commands.
  if (typeof value !== 'number' || !Number.isSafeInteger(value)) {
    throw new Error(
      'The API contract returned a non-integer revision or offset. Reload and report this contract mismatch; no command was sent.',
    )
  }
  return value
}
function versioned<T extends { expectedVersion: number | string }>(body: T) {
  return { ...body, expectedVersion: integer(body.expectedVersion) }
}

function workspacePath(id: string) {
  return `/api/workspaces/${encodeURIComponent(id)}`
}
function scopePath(scope: Scope) {
  return `${workspacePath(scope.workspaceId)}/executives/${encodeURIComponent(scope.executiveId)}`
}

export const api = new EditorialApi()
