import { useCallback, useEffect, useRef, useState } from 'react'
import {
  ApiError,
  api,
  type ChiefProjectDto,
  type ChiefResearchFindingDto,
  type ChiefResearchRunDto,
} from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink, TaskFeedback } from './ui'
import './ChiefResearch.css'

const MAX_SOURCES = 3

function dateTime(value: string) {
  return new Date(value).toLocaleString()
}

function Finding({ finding }: { finding: ChiefResearchFindingDto }) {
  const unavailable = finding.status === 'invalidated'
  return (
    <li className="chief-research-finding">
      <strong>{unavailable ? 'Source changed or removed' : finding.title || finding.url}</strong>
      <span className="chief-research-state">{finding.status}</span>
      {finding.status === 'unverified' && (
        <>
          <p>{finding.claim}</p>
          <blockquote>{finding.supportingText}</blockquote>
          <p className="subtle">
            External, unverified claim · {finding.publisher || 'Publisher unknown'} ·{' '}
            <SafeSourceLink url={finding.url}>Source citation</SafeSourceLink> · source version{' '}
            {finding.sourceVersion}
          </p>
        </>
      )}
      {finding.status === 'unknown' && (
        <p className="subtle">
          No supporting passage was found in this accepted source. Treat this as unknown.
        </p>
      )}
      {finding.status === 'failed' && (
        <p className="subtle">This source failed: {finding.errorCode || 'unknown error'}.</p>
      )}
      {unavailable && (
        <p className="subtle">Earlier findings from this source are unavailable for review.</p>
      )}
    </li>
  )
}

function ResearchRun({
  run,
  project,
  busy,
  expanded,
  onExpandedChange,
  onReview,
  onRetry,
  onDelete,
  onCancel,
}: {
  run: ChiefResearchRunDto
  project: ChiefProjectDto
  busy: boolean
  expanded: boolean
  onExpandedChange: (expanded: boolean) => void
  onReview: (run: ChiefResearchRunDto, accept: boolean) => void
  onRetry: (run: ChiefResearchRunDto) => void
  onDelete: (run: ChiefResearchRunDto) => void
  onCancel: (run: ChiefResearchRunDto) => void
}) {
  const [confirmDelete, setConfirmDelete] = useState(false)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const artifact = run.artifact
  const showArtifact =
    (run.status === 'completed' || run.status === 'partial') &&
    artifact &&
    !run.findings.some((finding) => finding.status === 'invalidated') &&
    artifact.citations.every((citation) =>
      run.findings.some(
        (finding) =>
          finding.sourceId === citation.sourceId &&
          finding.sourceVersion === citation.sourceVersion &&
          (finding.status === 'unverified' || finding.status === 'unknown'),
      ),
    )
  const reviewable =
    project.canManage &&
    run.reviewStatus === 'pending' &&
    (run.status === 'completed' || run.status === 'partial')
  const canAccept = run.findings.some((finding) => finding.status === 'unverified')
  const retryable =
    project.canManage &&
    project.canExecute &&
    run.reviewStatus === 'pending' &&
    (run.status === 'partial' || run.status === 'failed') &&
    run.attempts < 2 &&
    run.findings.some(
      (finding) => finding.status === 'failed' && finding.errorCode === 'researchDeadlineExceeded',
    )
  return (
    <li>
      <details
        className="chief-research-run"
        open={expanded}
        onToggle={(event) => onExpandedChange(event.currentTarget.open)}
      >
        <summary>
          <span>{run.question}</span>
          <span className="chief-research-state">{run.status}</span>
        </summary>
        <div className="chief-research-run-body">
          <p className="subtle">
            Deadline {dateTime(run.deadlineAt)} · attempt {run.attempts}/2 · review{' '}
            {run.reviewStatus}
          </p>
          {run.status === 'queued' && (
            <p className="subtle">Waiting to start. Refresh runs to check progress.</p>
          )}
          {run.status === 'running' && (
            <p className="subtle">Research is in progress. Refresh runs to check progress.</p>
          )}
          {run.status === 'invalidated' && (
            <p className="subtle">
              A selected website changed or is no longer available. Start new research with current
              sources.
            </p>
          )}
          {run.status === 'failed' && (
            <p className="subtle">The run failed: {run.errorCode || 'reason unavailable'}.</p>
          )}
          {run.status === 'cancelled' && (
            <p className="subtle">This research was stopped. No completed result is available.</p>
          )}
          {run.status === 'partial' && (
            <p className="subtle">
              This result is partial. Some selected sources failed or did not support the question;
              review those gaps before marking the findings reviewed.
            </p>
          )}
          {showArtifact && (
            <section aria-label="Researcher result">
              <h5>Answer</h5>
              <p>{artifact.answer}</p>
              <h5>Citations</h5>
              {artifact.citations.length === 0 && <p>No citations were returned.</p>}
              <ul>
                {artifact.citations.map((citation, index) => {
                  const finding = run.findings.find(
                    (item) =>
                      item.sourceId === citation.sourceId &&
                      item.sourceVersion === citation.sourceVersion &&
                      (item.status === 'unverified' || item.status === 'unknown'),
                  )
                  return (
                    <li key={`${citation.sourceId}:${citation.sourceVersion}:${index}`}>
                      <p>{citation.claim}</p>
                      <blockquote>{citation.quote}</blockquote>
                      <p className="subtle">
                        Source {citation.sourceId} · version {citation.sourceVersion}
                        {finding && (
                          <>
                            {' '}
                            · <SafeSourceLink url={finding.url}>Source citation</SafeSourceLink>
                          </>
                        )}
                      </p>
                    </li>
                  )
                })}
              </ul>
              <h5>Gaps and unknowns</h5>
              {artifact.gaps.length ? (
                <ul>
                  {artifact.gaps.map((gap, index) => (
                    <li key={index}>{gap}</li>
                  ))}
                </ul>
              ) : (
                <p>No gaps were reported. Check the evidence before relying on this answer.</p>
              )}
              <p className="subtle">External claims remain unverified and require review.</p>
            </section>
          )}
          {artifact &&
            (run.status === 'completed' || run.status === 'partial') &&
            !showArtifact && (
              <p>
                Result unavailable because a cited source is no longer current. Start new research
                with current sources.
              </p>
            )}
          {!artifact && run.status === 'completed' && (
            <p>No Researcher answer is available for this run. Review the source findings below.</p>
          )}
          {run.findings.length > 0 && (
            <ul className="chief-research-findings">
              {run.findings.map((finding) => (
                <Finding key={finding.sourceId} finding={finding} />
              ))}
            </ul>
          )}
          {reviewable && (
            <div className="actions">
              <button
                type="button"
                className="button secondary"
                disabled={busy || !canAccept}
                onClick={() => onReview(run, true)}
              >
                Mark findings reviewed
              </button>
              <button
                type="button"
                className="button secondary"
                disabled={busy}
                onClick={() => onReview(run, false)}
              >
                Dismiss findings
              </button>
            </div>
          )}
          {retryable && (
            <button
              type="button"
              className="button secondary"
              disabled={busy}
              onClick={() => onRetry(run)}
            >
              Retry failed sources
            </button>
          )}
          {project.canManage && (run.status === 'queued' || run.status === 'running') && (
            <div className="stack">
              {!confirmCancel ? (
                <button
                  type="button"
                  className="button secondary"
                  disabled={busy}
                  onClick={() => setConfirmCancel(true)}
                >
                  Stop research
                </button>
              ) : (
                <div role="group" aria-label={`Stop research for ${run.question}`}>
                  <p>Ask to stop this research? Its current server status will be refreshed.</p>
                  <div className="actions">
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => setConfirmCancel(false)}
                    >
                      Keep researching
                    </button>
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => onCancel(run)}
                    >
                      Confirm stop research
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}
          {project.canManage && (
            <div className="stack">
              {!confirmDelete ? (
                <button
                  type="button"
                  className="button secondary"
                  disabled={busy}
                  onClick={() => setConfirmDelete(true)}
                >
                  Delete research history
                </button>
              ) : (
                <div role="group" aria-label={`Delete research history for ${run.question}`}>
                  <p>
                    Delete this research run and its findings from project history? This cannot be
                    undone.
                  </p>
                  <div className="actions">
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => setConfirmDelete(false)}
                    >
                      Keep history
                    </button>
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => onDelete(run)}
                    >
                      Confirm delete research history
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}
        </div>
      </details>
    </li>
  )
}

/** A deliberately started Researcher task using selected project websites. */
export function ChiefResearch({
  project,
  onAddWebsite,
  requestOpenToken = 0,
}: {
  project: ChiefProjectDto
  onAddWebsite?: () => void
  requestOpenToken?: number
}) {
  const [open, setOpen] = useState(false)
  const detailsRef = useRef<HTMLDetailsElement>(null)
  useEffect(() => {
    if (requestOpenToken < 1 || !detailsRef.current) return
    detailsRef.current.open = true
    detailsRef.current.querySelector('summary')?.focus()
  }, [requestOpenToken])
  const [expandedRunId, setExpandedRunId] = useState<string | null>(null)
  const [selectedIds, setSelectedIds] = useState<string[]>([])
  const [question, setQuestion] = useState('')
  const [timeLimitMinutes, setTimeLimitMinutes] = useState(5)
  const startKey = useRef<string | null>(null)
  const cancelKeys = useRef(new Map<string, string>())
  const task = useTask()
  const workspaceId = project.workspaceId
  const projectId = project.id
  const loadRuns = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefResearchRuns(workspaceId, projectId, signal) : Promise.resolve([]),
    [open, workspaceId, projectId],
  )
  const loadWebsites = useCallback(
    (signal: AbortSignal) =>
      open && project.canManage && project.canExecute
        ? api.chiefProjectWebsites(workspaceId, projectId, signal)
        : Promise.resolve([]),
    [open, project.canManage, project.canExecute, workspaceId, projectId],
  )
  const { remote: runs, reload: reloadRuns } = useRemote(
    `chief-research-runs-${workspaceId}-${projectId}`,
    loadRuns,
  )
  const { remote: websites, reload: reloadWebsites } = useRemote(
    `chief-research-websites-${workspaceId}-${projectId}-${requestOpenToken}`,
    loadWebsites,
  )
  const acceptedWebsites =
    websites.status === 'ready'
      ? websites.data.filter((website) => website.status === 'accepted')
      : []
  const selectedWebsites = acceptedWebsites.filter((website) => selectedIds.includes(website.id))
  const canStart =
    selectedWebsites.length >= 1 &&
    selectedWebsites.length <= MAX_SOURCES &&
    selectedWebsites.length === selectedIds.length &&
    question.trim().length >= 10 &&
    question.trim().length <= 500 &&
    !task.busy

  return (
    <details
      ref={detailsRef}
      className="chief-research"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>Research from reviewed websites</summary>
      <p className="field-hint">
        Select reviewed websites, ask a question, then review the cited result. Research never
        publishes or changes the plan.
      </p>
      {project.canManage && project.canExecute && (
        <form
          className="stack"
          onSubmit={(event) => {
            event.preventDefault()
            if (!canStart) return
            const key = startKey.current ?? crypto.randomUUID()
            startKey.current = key
            void task.run(
              () =>
                api.startChiefResearchRun(
                  workspaceId,
                  projectId,
                  {
                    expectedProjectVersion: project.version,
                    question: question.trim(),
                    timeLimitMinutes,
                    sources: selectedWebsites.map((website) => ({
                      id: website.id,
                      version: website.version,
                    })),
                  },
                  key,
                ),
              () => {
                startKey.current = null
                setSelectedIds([])
                setQuestion('')
                reloadRuns()
              },
            )
          }}
        >
          <fieldset className="chief-research-sources">
            <legend>Choose 1–3 current accepted websites</legend>
            {websites.status === 'loading' && <Loading label="Loading accepted websites…" />}
            {websites.status === 'error' && (
              <ErrorNotice error={websites.error} retry={reloadWebsites} />
            )}
            {websites.status === 'ready' && acceptedWebsites.length === 0 && (
              <div className="chief-research-onramp">
                <span aria-hidden="true">01</span>
                <div>
                  <strong>Review one source to begin</strong>
                  <p>
                    {/fundrais|investor|investment|funding|raise (money|capital)|\bcapital\b/i.test(
                      project.goal,
                    )
                      ? 'Start with your company website or an official funder mandate.'
                      : 'Choose a website that can support this research question.'}
                  </p>
                  {onAddWebsite && (
                    <button type="button" className="button secondary" onClick={onAddWebsite}>
                      Add website for review
                    </button>
                  )}
                  <button type="button" className="button secondary" onClick={reloadWebsites}>
                    Refresh reviewed sources
                  </button>
                </div>
              </div>
            )}
            {acceptedWebsites.map((website) => (
              <label className="checkbox-row" key={website.id}>
                <input
                  type="checkbox"
                  checked={selectedIds.includes(website.id)}
                  disabled={!selectedIds.includes(website.id) && selectedIds.length >= MAX_SOURCES}
                  onChange={(event) => {
                    startKey.current = null
                    setSelectedIds((ids) =>
                      event.target.checked
                        ? [...ids, website.id]
                        : ids.filter((id) => id !== website.id),
                    )
                  }}
                />
                <SafeSourceLink url={website.url}>{website.title || website.url}</SafeSourceLink>
              </label>
            ))}
          </fieldset>
          <label>
            Research question
            <textarea
              required
              minLength={10}
              maxLength={500}
              value={question}
              onChange={(event) => {
                startKey.current = null
                setQuestion(event.target.value)
              }}
              placeholder="What do these sources say about the project goal?"
            />
          </label>
          <label>
            Time limit
            <select
              value={timeLimitMinutes}
              onChange={(event) => {
                startKey.current = null
                setTimeLimitMinutes(Number(event.target.value))
              }}
            >
              <option value={5}>5 minutes</option>
              <option value={10}>10 minutes</option>
            </select>
          </label>
          <button type="submit" className="button secondary" disabled={!canStart}>
            Start research
          </button>
        </form>
      )}
      {project.canManage && !project.canExecute && (
        <p className="subtle">
          You can manage this project, but need execution permission to start or retry research.
        </p>
      )}
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      <div className="chief-research-heading">
        <h4>Research runs</h4>
        <button type="button" className="button secondary" onClick={reloadRuns}>
          Refresh runs
        </button>
      </div>
      {runs.status === 'loading' && <Loading label="Loading research runs…" />}
      {runs.status === 'error' && <ErrorNotice error={runs.error} retry={reloadRuns} />}
      {runs.status === 'ready' && runs.data.length === 0 && (
        <p className="subtle">No research runs have started for this project.</p>
      )}
      {runs.status === 'ready' && (
        <ul className="chief-research-runs">
          {runs.data.map((run) => (
            <ResearchRun
              key={`${run.id}:${run.version}`}
              run={run}
              project={project}
              busy={task.busy}
              expanded={expandedRunId === run.id}
              onExpandedChange={(expanded) =>
                setExpandedRunId((current) =>
                  expanded ? run.id : current === run.id ? null : current,
                )
              }
              onReview={(current, accept) =>
                void task.run(
                  () =>
                    api.reviewChiefResearchRun(
                      workspaceId,
                      projectId,
                      current.id,
                      { expectedVersion: current.version, accept },
                      crypto.randomUUID(),
                    ),
                  reloadRuns,
                )
              }
              onRetry={(current) =>
                void task.run(
                  () =>
                    api.retryChiefResearchRun(
                      workspaceId,
                      projectId,
                      current.id,
                      { expectedVersion: current.version },
                      crypto.randomUUID(),
                    ),
                  reloadRuns,
                )
              }
              onCancel={(current) => {
                const identity = `${current.id}:${current.version}`
                const key = cancelKeys.current.get(identity) ?? crypto.randomUUID()
                cancelKeys.current.set(identity, key)
                void task.run(async () => {
                  try {
                    const result = await api.cancelChiefResearchRun(
                      workspaceId,
                      projectId,
                      current.id,
                      { expectedVersion: current.version },
                      key,
                    )
                    cancelKeys.current.delete(identity)
                    return result
                  } finally {
                    reloadRuns()
                  }
                })
              }}
              onDelete={(current) =>
                void task.run(
                  async () => {
                    try {
                      await api.deleteChiefResearchRun(
                        workspaceId,
                        projectId,
                        current.id,
                        current.version,
                      )
                    } catch (error) {
                      if (error instanceof ApiError && error.problem.code === 'staleVersion')
                        reloadRuns()
                      throw error
                    }
                  },
                  () => {
                    setExpandedRunId(null)
                    reloadRuns()
                  },
                )
              }
            />
          ))}
        </ul>
      )}
    </details>
  )
}
