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
  method?: 'GET' | 'POST' | 'PUT'
  body?: object | FormData
  signal?: AbortSignal | undefined
  idempotencyKey?: string
}

export class EditorialApi {
  private csrfToken = ''

  private async request<T>(path: string, options: RequestOptions = {}): Promise<T> {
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
