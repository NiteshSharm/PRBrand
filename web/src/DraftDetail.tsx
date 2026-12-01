import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import {
  ApiError,
  api,
  type ClaimDto,
  type DraftDto,
  type EvidenceCheck,
  type EvidenceDto,
  type ExecutiveCapabilitiesDto,
  type ExportDto,
  type ExportRequest,
  type ResolveClaimRequest,
  type Scope,
} from './api'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import { downloadTextFile } from './download'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  SafeSourceLink,
  StateBadge,
  TaskFeedback,
  formatDate,
  formatLabels,
} from './ui'

export function DraftDetail({
  scope,
  id,
  capabilities,
  view,
  onChanged,
}: {
  scope: Scope
  id: string
  capabilities: ExecutiveCapabilitiesDto
  view: 'editor' | 'review'
  onChanged: () => void
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.draft(scope, id, signal),
    [scope.workspaceId, scope.executiveId, id],
  )
  const { remote, reload } = useRemote(`${scope.workspaceId}:${scope.executiveId}:${id}`, load)
  if (remote.status === 'loading')
    return <Loading label="Loading the current authorized draft version…" />
  if (remote.status === 'error') return <ErrorNotice error={remote.error} retry={reload} />
  return (
    <DraftDocument
      key={`${scope.executiveId}:${id}`}
      initial={remote.data}
      scope={scope}
      capabilities={capabilities}
      view={view}
      onChanged={onChanged}
    />
  )
}

function unavailable(draft: DraftDto) {
  return draft.state === 'invalidated' || draft.text === null
}
function accessError(error: unknown) {
  return error instanceof ApiError && [401, 403, 404].includes(error.problem.status)
}
type ClaimDecision = Pick<ResolveClaimRequest, 'claimId' | 'check' | 'evidenceIds' | 'rationale'>

function DraftDocument({
  initial,
  scope,
  capabilities,
  view,
  onChanged,
}: {
  initial: DraftDto
  scope: Scope
  capabilities: ExecutiveCapabilitiesDto
  view: 'editor' | 'review'
  onChanged: () => void
}) {
  const [draft, setDraft] = useState(initial)
  const [text, setText] = useState(unavailable(initial) ? '' : (initial.text ?? ''))
  const [editBase, setEditBase] = useState(initial.currentVersionId)
  const [revisionInstruction, setRevisionInstruction] = useState('')
  const [note, setNote] = useState('')
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const [accessDenied, setAccessDenied] = useState<unknown>(null)
  const [exportError, setExportError] = useState<unknown>(null)
  const [conflict, setConflict] = useState(false)
  const [historyOpen, setHistoryOpen] = useState(false)
  const task = useTask()
  const refreshTask = useTask()
  const dirty = !unavailable(draft) && text !== draft.text
  useUnsavedWarning(dirty)
  const blocked =
    task.busy || refreshTask.busy || dirty || conflict || needsRefresh || unavailable(draft)
  const requiredIssues = draft.claims.filter(
    (claim) =>
      claim.required &&
      (claim.check !== 'supported' ||
        !claim.rationale.trim() ||
        claim.evidenceIds.length === 0 ||
        claim.evidenceIds.some(
          (id) => !draft.evidence.some((evidence) => evidence.id === id && evidence.eligible),
        )),
  ).length
  const ineligibleEvidence = draft.evidence.some((evidence) => !evidence.eligible)
  const internal = draft.format === 'internalMemo'

  function apply(next: DraftDto, preserveEdits = false) {
    if (unavailable(next)) {
      // Privacy overrides unsaved retention: remove locally held text after server invalidation.
      setText('')
      setRevisionInstruction('')
      setConflict(false)
      setEditBase(next.currentVersionId)
    } else if (preserveEdits && dirty) {
      setConflict(editBase !== next.currentVersionId)
    } else {
      setText(next.text ?? '')
      setEditBase(next.currentVersionId)
      setConflict(false)
      setRevisionInstruction('')
    }
    setDraft(next)
    setNeedsRefresh(false)
  }
  function handleFailure(error: unknown) {
    if (accessError(error)) setAccessDenied(error)
    if (error instanceof ApiError && error.problem.status === 409) setNeedsRefresh(true)
  }
  async function guarded(action: () => Promise<DraftDto>) {
    try {
      return await action()
    } catch (error) {
      handleFailure(error)
      throw error
    }
  }
  function refresh(quiet = false) {
    void refreshTask.run(
      () => guarded(() => api.draft(scope, draft.id)),
      (next) => {
        setAccessDenied(null)
        apply(next, true)
        onChanged()
        if (!quiet)
          refreshTask.setMessage(
            'Current server state loaded. Review any changes before continuing.',
          )
      },
    )
  }
  const focusRefresh = useRef<() => void>(() => undefined)
  focusRefresh.current = () => {
    if (!task.busy && !refreshTask.busy && document.visibilityState === 'visible') refresh(true)
  }
  useEffect(() => {
    const revalidate = () => focusRefresh.current()
    window.addEventListener('focus', revalidate)
    document.addEventListener('visibilitychange', revalidate)
    return () => {
      window.removeEventListener('focus', revalidate)
      document.removeEventListener('visibilitychange', revalidate)
    }
  }, [])

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      () =>
        guarded(() =>
          api.editDraft(scope, draft.id, {
            expectedVersion: draft.version,
            versionId: draft.currentVersionId,
            text,
            revisionInstruction,
          }),
        ),
      (next) => {
        apply(next)
        onChanged()
        task.setMessage(
          `Saved immutable content version ${next.currentVersionNumber}. Any previous approval no longer applies.`,
        )
      },
    )
  }
  function command(action: 'submit' | 'request-changes' | 'approve') {
    if (action === 'request-changes' && !note.trim()) {
      task.setError(new Error('Add a specific revision request in the review note.'))
      return
    }
    void task.run(
      () =>
        guarded(() =>
          api.command(scope, draft.id, action, {
            expectedVersion: draft.version,
            versionId: draft.currentVersionId,
            note,
          }),
        ),
      (next) => {
        apply(next)
        setNote('')
        onChanged()
        task.setMessage(
          action === 'approve'
            ? `Server confirmed approval of exact content version ${next.currentVersionNumber}.`
            : action === 'submit'
              ? 'Server confirmed submission for review.'
              : 'Server recorded the revision request. Fresh approval will be required.',
        )
      },
    )
  }
  function checkClaim(decision: ClaimDecision) {
    void task.run(
      () =>
        guarded(() =>
          api.checkClaim(scope, draft.id, {
            ...decision,
            expectedVersion: draft.version,
            versionId: draft.currentVersionId,
          }),
        ),
      (next) => {
        // Each check returns a NEW immutable content version, not only a row
        // revision. Adopt the entire DTO before the next check or review command.
        apply(next, true)
        onChanged()
        task.setMessage(
          `Human evidence decision saved as content version ${next.currentVersionNumber}. Further checks and approval use this returned version.`,
        )
      },
    )
  }
  if (accessDenied)
    return (
      <section className="paper">
        <ErrorNotice error={accessDenied} />
        <p>Previously loaded draft content is hidden until access is confirmed again.</p>
        <button
          className="button secondary"
          type="button"
          disabled={refreshTask.busy}
          onClick={() => refresh()}
        >
          Recheck access
        </button>
        <ErrorNotice error={refreshTask.error} />
      </section>
    )

  return (
    <article
      className="paper draft-document"
      aria-label={`Current draft: ${draft.title}`}
      data-testid="draft-document"
    >
      <header className="paper-heading">
        <div className="section-topline">
          <span className="eyebrow">
            {formatLabels[draft.format]} /{' '}
            {view === 'review' ? 'EXACT-VERSION REVIEW' : 'THE WORKING MANUSCRIPT'}
          </span>
          <StateBadge state={draft.state} />
        </div>
        <h2>{draft.title}</h2>
        <div className="version-line">
          <strong>Saved version {draft.currentVersionNumber}</strong>
          <span>Concurrency revision {draft.version}</span>
        </div>
        <p className="meta identifier" data-testid="current-version-id">
          Content version ID: {draft.currentVersionId}
        </p>
        <p className="meta">
          Audience: {draft.audience} · Tone: {draft.tone}
        </p>
        <p className="meta">
          Provider: {draft.provider} · Prompt: {draft.promptVersion}
        </p>
        <button
          className="text-button"
          type="button"
          disabled={task.busy || refreshTask.busy}
          onClick={() => refresh()}
        >
          Reload current server state
        </button>
      </header>
      {internal && (
        <Notice tone="warning">
          <strong>Internal memo — not public content.</strong>
          <p>
            The dedicated internal workflow is outside this slice. No public copy, download, or
            external handoff is available here.
          </p>
        </Notice>
      )}
      {draft.hadExternalTransfer && (
        <Notice tone="warning">
          <strong>Earlier external transfer recorded.</strong>
          <p>
            Copies may already exist outside this workspace. Revocation or later edits cannot recall
            them.
          </p>
        </Notice>
      )}
      <TaskFeedback {...task} />
      {refreshTask.busy && <Loading label="Rechecking current version, access, and evidence…" />}
      <ErrorNotice error={refreshTask.error} />
      {refreshTask.message && (
        <p role="status" className="subtle">
          {refreshTask.message}
        </p>
      )}
      {needsRefresh && (
        <Notice tone="warning">
          The server rejected a stale operation. Reload current server state before retrying. Your
          unsaved text is still here unless its evidence has been invalidated.
        </Notice>
      )}
      {unavailable(draft) ? (
        <>
          <ErrorNotice error={exportError} />
          <Notice tone="danger">
            <strong>Draft invalidated — content is unavailable.</strong>
            <p>
              {draft.contentUnavailableReason ??
                'The server has withheld this text because its evidence is no longer eligible.'}
            </p>
            <p>
              New export and approval are blocked. Start a new draft using currently eligible
              evidence; do not reuse an earlier external copy.
            </p>
          </Notice>
        </>
      ) : (
        <>
          {dirty && (
            <Notice tone="warning">
              <strong>Unsaved changes are not approved.</strong>
              <p>
                Saving creates a new immutable content version and requires fresh approval. Review,
                approval, and export are blocked while these edits are unsaved.
              </p>
            </Notice>
          )}
          {conflict && (
            <Notice tone="warning">
              <strong>The saved content version changed.</strong>
              <p>
                Your unsaved text has been kept. Compare it with the current stored text before
                rebasing your revision.
              </p>
              <details>
                <summary>Compare current stored text</summary>
                <pre className="draft-text">{draft.text}</pre>
              </details>
              <button
                type="button"
                className="button secondary"
                onClick={() => {
                  setEditBase(draft.currentVersionId)
                  setConflict(false)
                }}
              >
                I reviewed the current version; keep my edits
              </button>
            </Notice>
          )}
          {capabilities.draft && view === 'editor' && !internal ? (
            <form className="stack manuscript-form" onSubmit={save} aria-label="Edit current draft">
              <Field label="Draft text">
                {(id) => (
                  <textarea
                    id={id}
                    className="manuscript"
                    rows={12}
                    value={text}
                    onChange={(event) => setText(event.target.value)}
                    required
                  />
                )}
              </Field>
              <Field
                label="Revision instruction / what changed"
                hint="Recorded with the new immutable version. This edits the saved text; it does not pretend to run a separate AI revision service."
              >
                {(id) => (
                  <textarea
                    id={id}
                    rows={2}
                    value={revisionInstruction}
                    onChange={(event) => setRevisionInstruction(event.target.value)}
                    required
                  />
                )}
              </Field>
              <button
                type="submit"
                className="button primary"
                disabled={!dirty || task.busy || refreshTask.busy || conflict || needsRefresh}
              >
                {task.busy ? 'Saving…' : 'Save new version — require fresh approval'}
              </button>
            </form>
          ) : (
            <section aria-label="Exact saved draft text" className="manuscript-readonly">
              <pre className="draft-text">{draft.text}</pre>
            </section>
          )}

          <section className="evidence-section" aria-labelledby="evidence-heading">
            <div className="section-heading">
              <div>
                <p className="eyebrow">PROVENANCE, NOT DECORATION</p>
                <h3 id="evidence-heading">Selected evidence</h3>
              </div>
              <span className="badge">{draft.evidence.length} item(s)</span>
            </div>
            {draft.evidence.length === 0 ? (
              <Empty title="No evidence returned">
                Do not treat this draft as fact-checked. Required claims still need support.
              </Empty>
            ) : (
              <ol className="evidence-list">
                {draft.evidence.map((evidence) => (
                  <li key={evidence.id}>
                    <EvidenceItem evidence={evidence} />
                  </li>
                ))}
              </ol>
            )}
          </section>
          <section className="claims-section" aria-labelledby="claims-heading">
            <div className="section-heading">
              <div>
                <p className="eyebrow">HUMAN EVIDENCE REVIEW</p>
                <h3 id="claims-heading">What does this draft claim?</h3>
              </div>
              <span className={`badge ${requiredIssues ? 'badge-warning' : 'badge-green'}`}>
                {requiredIssues} required check(s) unresolved
              </span>
            </div>
            <p className="subtle">
              External facts need source support. Executive opinions and anecdotes are attributed
              perspectives, not independent proof. A URL alone is never a support decision.
            </p>
            <p className="subtle">
              Each saved check creates a new immutable content version. In this local workflow,
              every passage selected for a Supported decision must contain the claim wording after
              whitespace normalization. A wording match is not independent verification of truth.
            </p>
            {draft.claims.length === 0 ? (
              <Notice>
                No claim checks were returned by the provider. Read the full text for unsupported
                factual claims before sign-off; a blank list is not proof of accuracy.
              </Notice>
            ) : (
              draft.claims.map((claim, index) => (
                <ClaimReview
                  key={`${claim.id}:${draft.version}`}
                  claim={claim}
                  index={index}
                  evidence={draft.evidence}
                  canCheck={capabilities.draft || capabilities.approve}
                  disabled={blocked || internal}
                  onSave={checkClaim}
                />
              ))
            )}
          </section>
          <section className="review-section" aria-labelledby="review-actions-heading">
            <p className="eyebrow">AN EXPLICIT EDITORIAL DECISION</p>
            <h3 id="review-actions-heading">Review & exact-version approval</h3>
            {draft.approval && (
              <Notice tone="success">
                <strong>Saved version approved by {draft.approval.approverName}</strong>
                <p>
                  {formatDate(draft.approval.approvedAt)} · version{' '}
                  <span className="identifier">{draft.approval.versionId}</span>
                </p>
                <p className="meta identifier">
                  Approved content hash: {draft.approval.contentHash}
                </p>
                {dirty && (
                  <p>This approval covers only the saved server text, not your unsaved edits.</p>
                )}
              </Notice>
            )}
            {requiredIssues > 0 && (
              <Notice tone="warning">
                Approval is blocked until every required claim has a supported decision, selected
                eligible evidence, and a rationale. Unsupported, stale, contradictory, and
                unreviewed required claims cannot be signed off.
              </Notice>
            )}
            {ineligibleEvidence && (
              <Notice tone="danger">
                Some selected evidence is ineligible. Fresh eligible material and review are
                required.
              </Notice>
            )}
            <Field label="Review note / revision request">
              {(id) => (
                <textarea
                  id={id}
                  rows={3}
                  value={note}
                  onChange={(event) => setNote(event.target.value)}
                  placeholder="Be specific about the change or decision…"
                />
              )}
            </Field>
            <p className="meta">
              Commands bind saved content version {draft.currentVersionNumber}, not a previous
              approval or unsaved text. The server validates every transition.
            </p>
            <div className="actions review-actions">
              {capabilities.draft && (
                <button
                  type="button"
                  className="button secondary"
                  disabled={
                    blocked || internal || !['draft', 'changesRequested'].includes(draft.state)
                  }
                  onClick={() => command('submit')}
                >
                  Submit for review
                </button>
              )}
              {capabilities.approve && (
                <>
                  <button
                    type="button"
                    className="button secondary"
                    disabled={
                      blocked || internal || !['inReview', 'approved'].includes(draft.state)
                    }
                    onClick={() => command('request-changes')}
                  >
                    Request changes
                  </button>
                  <button
                    type="button"
                    className="button primary"
                    disabled={
                      blocked ||
                      internal ||
                      draft.state !== 'inReview' ||
                      requiredIssues > 0 ||
                      ineligibleEvidence
                    }
                    onClick={() => command('approve')}
                  >
                    Approve saved version {draft.currentVersionNumber}
                  </button>
                </>
              )}
            </div>
          </section>
          {capabilities.draft && !internal && (
            <ExportPanel
              scope={scope}
              draft={draft}
              disabled={blocked || ineligibleEvidence}
              onFailure={(error) => {
                setExportError(error)
                handleFailure(error)
                if (error instanceof ApiError && error.problem.status === 409) refresh(true)
              }}
              onExported={() => {
                setExportError(null)
                onChanged()
                refresh(true)
              }}
            />
          )}
        </>
      )}
      <section className="version-history">
        <button
          type="button"
          className="text-button"
          aria-expanded={historyOpen}
          onClick={() => setHistoryOpen((value) => !value)}
        >
          {historyOpen ? 'Hide version metadata' : 'View immutable version metadata'}
        </button>
        {historyOpen && <VersionHistory scope={scope} draft={draft} />}
      </section>
    </article>
  )
}

function EvidenceItem({ evidence }: { evidence: EvidenceDto }) {
  const kind = evidence.kind.toLowerCase()
  const label =
    kind.includes('signal') || kind.includes('external')
      ? 'External source passage'
      : kind.includes('excerpt') || kind.includes('executive')
        ? 'Cleared executive perspective'
        : `Evidence · ${evidence.kind}`
  return (
    <div className="evidence-item">
      <div className="section-topline">
        <strong>{label}</strong>
        <span className={`badge ${evidence.eligible ? 'badge-green' : 'badge-warning'}`}>
          {evidence.eligible ? 'Eligible' : 'Ineligible'} · revision {evidence.revision}
        </span>
      </div>
      <blockquote>{evidence.text}</blockquote>
      <p className="meta">
        <SafeSourceLink url={evidence.sourceUrl}>{evidence.attribution}</SafeSourceLink> ·{' '}
        {formatDate(evidence.sourceDate)}
      </p>
      <small className="identifier">Evidence ID: {evidence.id}</small>
    </div>
  )
}

const claimLabels = {
  externalFact: 'External factual claim',
  executiveOpinion: 'Executive opinion',
  anecdote: 'Executive anecdote',
  unclassified: 'Unclassified — review carefully',
} as const
const checks: { value: EvidenceCheck; label: string }[] = [
  { value: 'unreviewed', label: 'Unreviewed' },
  { value: 'supported', label: 'Supported by selected evidence' },
  { value: 'unsupported', label: 'Unsupported — needs work' },
  { value: 'stale', label: 'Stale evidence' },
  { value: 'contradictory', label: 'Contradictory evidence' },
]
function isCheck(value: string): value is EvidenceCheck {
  return checks.some((check) => check.value === value)
}
function passageContainsClaim(passage: string, claim: string) {
  const normalize = (value: string) => value.replace(/\s+/g, ' ').trim()
  const wording = normalize(claim)
  return wording.length > 0 && normalize(passage).includes(wording)
}

function ClaimReview({
  claim,
  index,
  evidence,
  canCheck,
  disabled,
  onSave,
}: {
  claim: ClaimDto
  index: number
  evidence: EvidenceDto[]
  canCheck: boolean
  disabled: boolean
  onSave: (decision: ClaimDecision) => void
}) {
  const [check, setCheck] = useState(claim.check)
  const [evidenceIds, setEvidenceIds] = useState(claim.evidenceIds)
  const [rationale, setRationale] = useState(claim.rationale)
  const [error, setError] = useState<unknown>(null)
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError(null)
    if (check === 'supported' && evidenceIds.length === 0) {
      setError(
        new Error('Select at least one eligible evidence item to mark this claim supported.'),
      )
      return
    }
    if (
      check === 'supported' &&
      evidenceIds.some(
        (id) =>
          !evidence.some(
            (item) =>
              item.id === id && item.eligible && passageContainsClaim(item.text, claim.text),
          ),
      )
    ) {
      setError(
        new Error(
          'Every selected evidence passage must be eligible and contain this claim’s wording after whitespace normalization. Remove unrelated passages or choose a non-supported decision.',
        ),
      )
      return
    }
    onSave({ claimId: claim.id, check, evidenceIds, rationale })
  }
  return (
    <fieldset className="claim-card" data-testid="claim-card" data-claim-id={claim.id}>
      <legend>Claim review {index + 1}</legend>
      <div className="section-topline">
        <strong>{claimLabels[claim.kind]}</strong>
        <span className={`badge ${claim.check === 'supported' ? 'badge-green' : 'badge-warning'}`}>
          {claim.required ? 'Required' : 'Optional'} · {claim.check}
        </span>
      </div>
      <blockquote>{claim.text}</blockquote>
      <p className="meta">
        Text range: {claim.start}–{Number(claim.start) + Number(claim.length)} (UTF-16)
      </p>
      {canCheck ? (
        <form className="stack" onSubmit={submit}>
          <Field label="Evidence decision">
            {(id) => (
              <select
                id={id}
                value={check}
                disabled={disabled}
                onChange={(event) => {
                  if (isCheck(event.target.value)) setCheck(event.target.value)
                }}
              >
                {checks.map((item) => (
                  <option value={item.value} key={item.value}>
                    {item.label}
                  </option>
                ))}
              </select>
            )}
          </Field>
          <fieldset className="claim-evidence">
            <legend>Evidence supporting this decision</legend>
            {evidence.length === 0 && <p className="subtle">No selected evidence is available.</p>}
            {evidence.map((item) => (
              <label key={item.id} className="check-label">
                <input
                  type="checkbox"
                  data-evidence-id={item.id}
                  checked={evidenceIds.includes(item.id)}
                  disabled={disabled || !item.eligible}
                  onChange={(event) =>
                    setEvidenceIds((current) =>
                      event.target.checked
                        ? [...current, item.id]
                        : current.filter((id) => id !== item.id),
                    )
                  }
                />
                <span>
                  {item.attribution} — {item.text.slice(0, 110)}
                  {item.text.length > 110 ? '…' : ''}
                  {!item.eligible
                    ? ' (ineligible)'
                    : passageContainsClaim(item.text, claim.text)
                      ? ' (claim wording present; review required)'
                      : ' (claim wording not present)'}
                </span>
              </label>
            ))}
          </fieldset>
          <Field
            label="Support rationale"
            hint="Explain how the chosen passage supports—or fails to support—this specific claim."
          >
            {(id) => (
              <textarea
                id={id}
                value={rationale}
                rows={2}
                disabled={disabled}
                onChange={(event) => setRationale(event.target.value)}
                required
              />
            )}
          </Field>
          <button type="submit" className="button secondary" disabled={disabled}>
            Save evidence decision
          </button>
          <ErrorNotice error={error} />
        </form>
      ) : (
        <p>{claim.rationale || 'No human rationale recorded.'}</p>
      )}
    </fieldset>
  )
}

function ExportPanel({
  scope,
  draft,
  disabled,
  onFailure,
  onExported,
}: {
  scope: Scope
  draft: DraftDto
  disabled: boolean
  onFailure: (error: unknown) => void
  onExported: () => void
}) {
  const task = useTask()
  const operation = useRef<{ signature: string; key: string } | null>(null)
  const [receipt, setReceipt] = useState<Pick<
    ExportDto,
    'receiptId' | 'versionId' | 'contentHash'
  > | null>(null)
  const approved =
    draft.state === 'approved' &&
    draft.approval !== null &&
    draft.approval.versionId === draft.currentVersionId
  const latestAuthorization = useRef({ allowed: false, signature: '' })
  latestAuthorization.current = {
    allowed: approved && !disabled && draft.format !== 'internalMemo',
    signature: JSON.stringify({
      expectedVersion: draft.version,
      versionId: draft.currentVersionId,
      approvalId: draft.approval?.id,
    }),
  }
  const enabled = approved && !disabled && !task.busy && draft.format !== 'internalMemo'
  useEffect(() => {
    setReceipt(null)
  }, [draft.version, draft.currentVersionId, draft.approval?.id, disabled])
  function transfer(mode: 'copy' | 'download') {
    void task.run(
      async () => {
        if (!approved || !draft.approval || disabled)
          throw new Error('Only the current server-approved, eligible version can be exported.')
        if (mode === 'copy' && !navigator.clipboard?.writeText)
          throw new Error(
            'Clipboard access is unavailable in this browser. Use the approved download action instead.',
          )
        const request: ExportRequest = {
          expectedVersion: draft.version,
          versionId: draft.currentVersionId,
          approvalId: draft.approval.id,
        }
        const signature = `${mode}:${JSON.stringify(request)}`
        if (operation.current?.signature !== signature)
          operation.current = { signature, key: crypto.randomUUID() }
        let exported: ExportDto
        try {
          exported = await api.exportDraft(scope, draft.id, request, operation.current.key)
        } catch (error) {
          setReceipt(null)
          onFailure(error)
          throw error
        }
        if (
          exported.draftId !== draft.id ||
          exported.versionId !== request.versionId ||
          exported.approvalId !== request.approvalId
        ) {
          throw new Error(
            'The export receipt did not match the requested exact approved version. Nothing was copied or downloaded.',
          )
        }
        if (!task.isActive())
          throw new Error('The export view was closed. No clipboard or download action was taken.')
        if (
          !latestAuthorization.current.allowed ||
          latestAuthorization.current.signature !== JSON.stringify(request)
        ) {
          throw new Error(
            'The draft or its evidence changed while export was being checked. Nothing was copied or downloaded. Review the current version first.',
          )
        }
        // Never use draft.text, textarea content, or a previous receipt for transfer.
        if (mode === 'copy') await navigator.clipboard.writeText(exported.text)
        else downloadTextFile(exported.text, exported.fileName)
        operation.current = null
        return { exported, mode }
      },
      ({ exported, mode: completedMode }) => {
        setReceipt({
          receiptId: exported.receiptId,
          versionId: exported.versionId,
          contentHash: exported.contentHash,
        })
        task.setMessage(
          completedMode === 'copy'
            ? 'Copied exact server-approved text.'
            : 'Download requested with exact server-approved text.',
        )
        onExported()
      },
    )
  }
  return (
    <section className="export-panel" aria-labelledby="export-heading">
      <p className="eyebrow">DELIBERATE HANDOFF</p>
      <h3 id="export-heading">Only the approved words leave.</h3>
      <p>
        Each click asks the server to recheck the current approval and evidence. Only the exact
        returned text is copied or downloaded. No client text is sent.
      </p>
      {!approved && (
        <p className="subtle">Export is unavailable until this current version is approved.</p>
      )}
      <div className="actions">
        <button
          type="button"
          className="button primary"
          disabled={!enabled}
          onClick={() => transfer('copy')}
        >
          {task.busy ? 'Checking authorization…' : 'Copy approved text'}
        </button>
        <button
          type="button"
          className="button secondary"
          disabled={!enabled}
          onClick={() => transfer('download')}
        >
          Download approved text
        </button>
      </div>
      <TaskFeedback {...task} />
      {task.error ? (
        <p className="subtle">
          No copy or download is confirmed. A retry of the same failed operation reuses its
          idempotency key; the server must reauthorize it.
        </p>
      ) : null}
      {receipt && (
        <p className="meta identifier">
          Receipt {receipt.receiptId} · version {receipt.versionId} · hash {receipt.contentHash}
        </p>
      )}
      <p className="meta">
        Manual handoff only. Buffer is optional and is not connected in this slice. Nothing
        publishes automatically.
      </p>
    </section>
  )
}

function VersionHistory({ scope, draft }: { scope: Scope; draft: DraftDto }) {
  const load = useCallback(
    (signal: AbortSignal) => api.versions(scope, draft.id, signal),
    [scope.workspaceId, scope.executiveId, draft.id],
  )
  const { remote, reload } = useRemote(`${draft.id}:${draft.version}`, load)
  if (remote.status === 'loading') return <Loading label="Loading immutable version metadata…" />
  if (remote.status === 'error') return <ErrorNotice error={remote.error} retry={reload} />
  if (remote.data.length === 0) return <p className="subtle">No version metadata was returned.</p>
  return (
    <>
      <p className="subtle">
        Metadata only. Historical content is not fetched or used to bypass current evidence
        eligibility.
      </p>
      <ol className="version-list">
        {remote.data.map((version) => (
          <li key={version.id}>
            <strong>
              Version {version.number}
              {version.current ? ' · current' : ''}
            </strong>
            <span className="meta">{formatDate(version.createdAt)}</span>
            <p>{version.revisionInstruction || 'Initial generation'}</p>
            <small className="identifier">
              ID {version.id} · hash {version.contentHash}
            </small>
          </li>
        ))}
      </ol>
    </>
  )
}
