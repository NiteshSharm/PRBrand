import { useCallback, useRef, useState } from 'react'
import {
  ApiError,
  api,
  type ChiefProjectDto,
  type ChiefProjectWebsiteDto,
  type ChiefWebsiteWatchCheckDto,
  type ChiefWebsiteWatchDto,
} from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink, TaskFeedback } from './ui'
import './ChiefWebsiteWatches.css'

function dateTime(value: string | null) {
  return value ? new Date(value).toLocaleString() : 'Not scheduled'
}

function Check({
  check,
  watch,
  website,
  canManage,
  busy,
  onReview,
}: {
  check: ChiefWebsiteWatchCheckDto
  watch: ChiefWebsiteWatchDto
  website: ChiefProjectWebsiteDto | undefined
  canManage: boolean
  busy: boolean
  onReview: (check: ChiefWebsiteWatchCheckDto, accept: boolean) => void
}) {
  const pending = check.status === 'pendingReview'
  const current = website?.status === 'accepted' && website.version === check.websiteVersion
  const reviewable = pending && watch.status === 'active'
  return (
    <li className="chief-watch-check">
      <div className="chief-watch-line">
        <strong>{check.title || 'Website check'}</strong>
        <span className="chief-watch-state">{check.status}</span>
      </div>
      <p className="subtle">
        Check slot {dateTime(check.slotAt)} · website version {check.websiteVersion} ·{' '}
        {check.publisher || 'Publisher unknown'} ·{' '}
        <SafeSourceLink url={check.url}>Source citation</SafeSourceLink>
      </p>
      {check.status === 'failed' && (
        <p className="subtle">Check failed: {check.errorCode || 'unknown error'}.</p>
      )}
      {check.status === 'invalidated' && (
        <p className="subtle">The source changed. This check cannot be accepted.</p>
      )}
      {(pending || check.status === 'accepted' || check.status === 'dismissed') && (
        <>
          {current && (
            <div className="chief-watch-comparison">
              <div>
                <strong>Current accepted project text</strong>
                <blockquote>{website.summary}</blockquote>
              </div>
              <div>
                <strong>Fetched candidate text</strong>
                <blockquote>{check.summary}</blockquote>
              </div>
            </div>
          )}
          {!current && check.summary && (
            <blockquote aria-label="Fetched candidate text">{check.summary}</blockquote>
          )}
          <p className="subtle">
            External website text · unverified. Review it before treating any claim as current
            project knowledge. No plan or public asset changes automatically.
          </p>
          {check.warnings.length > 0 && (
            <p className="subtle">Review flags: {check.warnings.join(', ')}</p>
          )}
        </>
      )}
      {reviewable && canManage && (
        <div className="actions">
          <button
            type="button"
            className="button secondary"
            disabled={busy || !current}
            onClick={() => onReview(check, true)}
          >
            Accept as internal website update
          </button>
          <button
            type="button"
            className="button secondary"
            disabled={busy || !current}
            onClick={() => onReview(check, false)}
          >
            Dismiss check
          </button>
        </div>
      )}
      {reviewable && !current && canManage && (
        <p className="subtle">
          The accepted website version changed. Refresh sources before review.
        </p>
      )}
      {check.status === 'accepted' && (
        <p className="subtle">Accepted for this project only. This did not publish or replan.</p>
      )}
      <span className="sr-only">Watch {watch.id}</span>
    </li>
  )
}

function WatchRow({
  watch,
  project,
  website,
  busy,
  expanded,
  onExpandedChange,
  onPause,
  onResume,
  onStop,
  onDelete,
  onChanged,
}: {
  watch: ChiefWebsiteWatchDto
  project: ChiefProjectDto
  website: ChiefProjectWebsiteDto | undefined
  busy: boolean
  expanded: boolean
  onExpandedChange: (expanded: boolean) => void
  onPause: (watch: ChiefWebsiteWatchDto) => void
  onResume: (watch: ChiefWebsiteWatchDto, website: ChiefProjectWebsiteDto) => void
  onStop: (watch: ChiefWebsiteWatchDto) => void
  onDelete: (watch: ChiefWebsiteWatchDto) => void
  onChanged: () => void
}) {
  const [resumeConsent, setResumeConsent] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const task = useTask()
  const { workspaceId, id: projectId } = project
  const loadChecks = useCallback(
    (signal: AbortSignal) =>
      expanded
        ? api.chiefWebsiteWatchChecks(workspaceId, projectId, watch.id, signal)
        : Promise.resolve([]),
    [expanded, workspaceId, projectId, watch.id],
  )
  const { remote: checks, reload: reloadChecks } = useRemote(
    `chief-watch-checks-${workspaceId}-${projectId}-${watch.id}`,
    loadChecks,
  )
  const currentWebsite = website?.status === 'accepted' && website.version === watch.websiteVersion
  return (
    <li>
      <details
        className="chief-watch-row"
        open={expanded}
        onToggle={(event) => onExpandedChange(event.currentTarget.open)}
      >
        <summary>
          <span>{website?.title || `Website ${watch.websiteId.slice(0, 8)}`}</span>
          <span className="chief-watch-state">{watch.status}</span>
        </summary>
        <div className="chief-watch-body">
          <p className="subtle">
            Every {watch.frequencyMinutes} minutes · next {dateTime(watch.nextCheckAt)} · expires{' '}
            {dateTime(watch.expiresAt)}
          </p>
          {watch.lastCheckAt && (
            <p className="subtle">Last checked {dateTime(watch.lastCheckAt)}</p>
          )}
          {watch.lastErrorCode && (
            <p className="subtle">Latest check error: {watch.lastErrorCode}.</p>
          )}
          {project.canManage && watch.status === 'active' && (
            <div className="actions">
              <button
                type="button"
                className="button secondary"
                disabled={busy}
                onClick={() => onPause(watch)}
              >
                Pause watch
              </button>
              <button
                type="button"
                className="button secondary"
                disabled={busy}
                onClick={() => onStop(watch)}
              >
                Stop watch
              </button>
            </div>
          )}
          {project.canManage && watch.status === 'paused' && (
            <div className="stack">
              <label className="checkbox-row">
                <input
                  type="checkbox"
                  checked={resumeConsent}
                  onChange={(event) => setResumeConsent(event.target.checked)}
                />
                Resume fetching this current accepted website
              </label>
              {!currentWebsite && (
                <p className="subtle">The accepted website changed. Review it before resuming.</p>
              )}
              <div className="actions">
                <button
                  type="button"
                  className="button secondary"
                  disabled={busy || !resumeConsent || !currentWebsite}
                  onClick={() => {
                    if (website && currentWebsite) {
                      onResume(watch, website)
                      setResumeConsent(false)
                    }
                  }}
                >
                  Resume watch
                </button>
                <button
                  type="button"
                  className="button secondary"
                  disabled={busy}
                  onClick={() => onStop(watch)}
                >
                  Stop watch
                </button>
              </div>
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
                  Delete watch history
                </button>
              ) : (
                <div role="group" aria-label="Delete watch history confirmation">
                  <p>
                    Delete this watch and all its checks from project history? This also stops
                    future checks and cannot be undone.
                  </p>
                  <div className="actions">
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => setConfirmDelete(false)}
                    >
                      Keep watch history
                    </button>
                    <button
                      type="button"
                      className="button secondary"
                      disabled={busy}
                      onClick={() => onDelete(watch)}
                    >
                      Confirm delete watch history
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}
          <div className="chief-watch-heading">
            <h4>Checks</h4>
            <button
              type="button"
              className="button secondary"
              onClick={() => {
                reloadChecks()
                onChanged()
              }}
            >
              Refresh checks
            </button>
          </div>
          <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
          {checks.status === 'loading' && <Loading label="Loading website checks…" />}
          {checks.status === 'error' && <ErrorNotice error={checks.error} retry={reloadChecks} />}
          {checks.status === 'ready' && checks.data.length === 0 && (
            <p className="subtle">No checks have completed for this watch.</p>
          )}
          {checks.status === 'ready' && (
            <ul className="chief-watch-checks">
              {checks.data.map((check) => (
                <Check
                  key={check.id}
                  check={check}
                  watch={watch}
                  website={website}
                  canManage={project.canManage}
                  busy={task.busy}
                  onReview={(current, accept) =>
                    void task.run(
                      () =>
                        api.reviewChiefWebsiteWatchCheck(
                          workspaceId,
                          projectId,
                          watch.id,
                          current.id,
                          {
                            expectedVersion: current.version,
                            expectedWebsiteVersion: current.websiteVersion,
                            accept,
                          },
                          crypto.randomUUID(),
                        ),
                      () => {
                        reloadChecks()
                        onChanged()
                      },
                    )
                  }
                />
              ))}
            </ul>
          )}
        </div>
      </details>
    </li>
  )
}

function WebsiteWatchPanel({ project }: { project: ChiefProjectDto }) {
  const [open, setOpen] = useState(false)
  const [expandedWatchId, setExpandedWatchId] = useState<string | null>(null)
  const [websiteId, setWebsiteId] = useState('')
  const [frequencyMinutes, setFrequencyMinutes] = useState(1440)
  const [expiryDays, setExpiryDays] = useState(7)
  const [consent, setConsent] = useState(false)
  const createRequest = useRef<{ key: string; expiresAt: string } | null>(null)
  const task = useTask()
  const { workspaceId, id: projectId } = project
  const loadWatches = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefWebsiteWatches(workspaceId, projectId, signal) : Promise.resolve([]),
    [open, workspaceId, projectId],
  )
  const loadWebsites = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefProjectWebsites(workspaceId, projectId, signal) : Promise.resolve([]),
    [open, workspaceId, projectId],
  )
  const { remote: watches, reload: reloadWatches } = useRemote(
    `chief-website-watches-${workspaceId}-${projectId}`,
    loadWatches,
  )
  const { remote: websites, reload: reloadWebsites } = useRemote(
    `chief-watch-websites-${workspaceId}-${projectId}`,
    loadWebsites,
  )
  const acceptedWebsites =
    websites.status === 'ready'
      ? websites.data.filter((website) => website.status === 'accepted')
      : []
  const selectedWebsite = acceptedWebsites.find((website) => website.id === websiteId)
  const canCreate =
    Boolean(selectedWebsite) &&
    Number.isInteger(frequencyMinutes) &&
    frequencyMinutes >= 60 &&
    frequencyMinutes <= 10080 &&
    consent &&
    !task.busy
  const websiteFor = (id: string) =>
    websites.status === 'ready' ? websites.data.find((item) => item.id === id) : undefined
  async function changeWatchState(
    current: ChiefWebsiteWatchDto,
    action: (version: number) => Promise<ChiefWebsiteWatchDto>,
  ) {
    try {
      return await action(current.version)
    } catch (error) {
      if (!(error instanceof ApiError) || error.problem.code !== 'staleVersion') throw error
      const latest = await api.chiefWebsiteWatch(workspaceId, projectId, current.id)
      if (
        latest.status !== current.status ||
        latest.websiteId !== current.websiteId ||
        latest.websiteVersion !== current.websiteVersion ||
        latest.frequencyMinutes !== current.frequencyMinutes
      ) {
        throw error
      }
      return action(latest.version)
    }
  }
  return (
    <details className="chief-watches" onToggle={(event) => setOpen(event.currentTarget.open)}>
      <summary>Recurring website watches</summary>
      <p className="field-hint">
        Watch a reviewed website for a limited time. Each check is attributed, private project
        context until you review it. Checks do not replan work or publish content automatically.
      </p>
      {websites.status === 'loading' && <Loading label="Loading project websites…" />}
      {websites.status === 'error' && <ErrorNotice error={websites.error} retry={reloadWebsites} />}
      {project.canManage && websites.status === 'ready' && (
        <form
          className="stack"
          onSubmit={(event) => {
            event.preventDefault()
            if (!canCreate || !selectedWebsite) return
            const request = createRequest.current ?? {
              key: crypto.randomUUID(),
              expiresAt: new Date(
                Date.now() +
                  expiryDays * 86400000 +
                  (expiryDays === 1 ? 60000 : expiryDays === 30 ? -60000 : 0),
              ).toISOString(),
            }
            createRequest.current = request
            void task.run(
              () =>
                api.createChiefWebsiteWatch(
                  workspaceId,
                  projectId,
                  {
                    expectedProjectVersion: project.version,
                    websiteId: selectedWebsite.id,
                    expectedWebsiteVersion: selectedWebsite.version,
                    frequencyMinutes,
                    expiresAt: request.expiresAt,
                    fetchConsent: true,
                  },
                  request.key,
                ),
              () => {
                createRequest.current = null
                setWebsiteId('')
                setConsent(false)
                reloadWatches()
              },
            )
          }}
        >
          <label>
            Accepted website
            <select
              required
              value={websiteId}
              onChange={(event) => {
                createRequest.current = null
                setWebsiteId(event.target.value)
              }}
            >
              <option value="">Choose a website</option>
              {acceptedWebsites.map((website) => (
                <option key={website.id} value={website.id}>
                  {website.title || website.url}
                </option>
              ))}
            </select>
          </label>
          {acceptedWebsites.length === 0 && (
            <p className="subtle">Accept a project website before creating a watch.</p>
          )}
          <label>
            Check frequency in minutes
            <input
              type="number"
              min={60}
              max={10080}
              step={1}
              required
              value={frequencyMinutes}
              onChange={(event) => {
                createRequest.current = null
                setFrequencyMinutes(Number(event.target.value))
              }}
            />
          </label>
          <label>
            Stop after
            <select
              value={expiryDays}
              onChange={(event) => {
                createRequest.current = null
                setExpiryDays(Number(event.target.value))
              }}
            >
              <option value={1}>About 1 day</option>
              <option value={7}>7 days</option>
              <option value={30}>About 30 days</option>
            </select>
          </label>
          <label className="checkbox-row">
            <input
              type="checkbox"
              checked={consent}
              onChange={(event) => {
                createRequest.current = null
                setConsent(event.target.checked)
              }}
            />
            I consent to recurring fetches of this website until the watch expires or stops
          </label>
          <button type="submit" className="button secondary" disabled={!canCreate}>
            Start website watch
          </button>
        </form>
      )}
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      <div className="chief-watch-heading">
        <h4>Watches</h4>
        <button type="button" className="button secondary" onClick={reloadWatches}>
          Refresh watches
        </button>
      </div>
      {watches.status === 'loading' && <Loading label="Loading website watches…" />}
      {watches.status === 'error' && <ErrorNotice error={watches.error} retry={reloadWatches} />}
      {watches.status === 'ready' && watches.data.length === 0 && (
        <p className="subtle">No website watches have started for this project.</p>
      )}
      {watches.status === 'ready' && (
        <ul className="chief-watch-list">
          {watches.data.map((watch) => (
            <WatchRow
              key={`${watch.id}:${watch.version}`}
              watch={watch}
              project={project}
              website={websiteFor(watch.websiteId)}
              busy={task.busy}
              expanded={expandedWatchId === watch.id}
              onExpandedChange={(expanded) =>
                setExpandedWatchId((current) =>
                  expanded ? watch.id : current === watch.id ? null : current,
                )
              }
              onChanged={() => {
                reloadWatches()
                reloadWebsites()
              }}
              onPause={(current) =>
                void task.run(
                  () =>
                    changeWatchState(current, (version) =>
                      api.pauseChiefWebsiteWatch(workspaceId, projectId, current.id, {
                        expectedVersion: version,
                      }),
                    ),
                  reloadWatches,
                )
              }
              onResume={(current, currentWebsite) =>
                void task.run(
                  () =>
                    api.resumeChiefWebsiteWatch(workspaceId, projectId, current.id, {
                      expectedVersion: current.version,
                      expectedWebsiteVersion: currentWebsite.version,
                      fetchConsent: true,
                    }),
                  reloadWatches,
                )
              }
              onStop={(current) =>
                void task.run(
                  () =>
                    changeWatchState(current, (version) =>
                      api.stopChiefWebsiteWatch(workspaceId, projectId, current.id, {
                        expectedVersion: version,
                      }),
                    ),
                  reloadWatches,
                )
              }
              onDelete={(current) =>
                void task.run(
                  async () => {
                    try {
                      await api.deleteChiefWebsiteWatch(
                        workspaceId,
                        projectId,
                        current.id,
                        current.version,
                      )
                    } catch (error) {
                      if (error instanceof ApiError && error.problem.code === 'staleVersion')
                        reloadWatches()
                      throw error
                    }
                  },
                  () => {
                    setExpandedWatchId(null)
                    reloadWatches()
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

/** State is reset synchronously when switching projects or workspaces. */
export function ChiefWebsiteWatches({ project }: { project: ChiefProjectDto }) {
  return <WebsiteWatchPanel key={`${project.workspaceId}:${project.id}`} project={project} />
}
