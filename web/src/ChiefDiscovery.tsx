import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type ChiefProjectDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink, TaskFeedback } from './ui'
import './ChiefDiscovery.css'

function researchFailure(code: string | null) {
  switch (code) {
    case 'discoveryNoUsableCandidates':
      return 'Researcher found no usable sources. Try a more specific query.'
    case 'discoveryNotConfigured':
    case 'discoveryWebSearchUnavailable':
    case 'discoveryAuthenticationFailed':
      return 'Public search is unavailable in this environment. Your project is saved.'
    case 'discoveryTimedOut':
    case 'discoveryRateLimited':
      return 'Public search could not finish this time. Try again when ready.'
    default:
      return 'Researcher could not finish this search. Your project is saved.'
  }
}

export function ChiefDiscovery({
  project,
  onChooseWebsite,
}: {
  project: ChiefProjectDto
  onChooseWebsite: (url: string, title: string) => void
}) {
  const [query, setQuery] = useState('')
  const [consent, setConsent] = useState(false)
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)
  const key = useRef<string | null>(null)
  const task = useTask()
  const load = useCallback(
    (signal: AbortSignal) => api.chiefDiscoveryRuns(project.workspaceId, project.id, signal),
    [project.workspaceId, project.id],
  )
  const { remote, reload } = useRemote(`chief-discovery-${project.workspaceId}-${project.id}`, load)
  const active =
    remote.status === 'ready' &&
    remote.data.some((run) => run.status === 'queued' || run.status === 'running')
  useEffect(() => {
    if (!active) return
    const timer = window.setTimeout(reload, 4000)
    return () => window.clearTimeout(timer)
  }, [active, reload, remote])

  return (
    <section className="chief-discovery" aria-label="Researcher options">
      <h3>Researcher options</h3>
      {project.canManage && project.canExecute && (
        <details>
          <summary>Run another public search</summary>
          <form
            className="chief-discovery-form"
            onSubmit={(event) => {
              event.preventDefault()
              const idempotencyKey = key.current ?? crypto.randomUUID()
              key.current = idempotencyKey
              void task.run(
                () =>
                  api.startChiefDiscoveryRun(
                    project.workspaceId,
                    project.id,
                    {
                      expectedProjectVersion: project.version,
                      query: query.trim(),
                      maxCandidates: 5,
                      searchConsent: consent,
                    },
                    idempotencyKey,
                  ),
                () => {
                  key.current = null
                  setConsent(false)
                  reload()
                },
              )
            }}
          >
            <label htmlFor={`discovery-query-${project.id}`}>What should we find?</label>
            <div className="chief-discovery-query">
              <input
                id={`discovery-query-${project.id}`}
                value={query}
                minLength={10}
                maxLength={300}
                required
                onChange={(event) => {
                  key.current = null
                  setQuery(event.target.value)
                }}
                placeholder="Investors in waste-to-energy infrastructure"
              />
              <button
                className="button"
                type="submit"
                disabled={task.busy || active || !consent || query.trim().length < 10}
              >
                Find sources
              </button>
            </div>
            <label className="checkbox-row">
              <input
                type="checkbox"
                checked={consent}
                onChange={(e) => setConsent(e.target.checked)}
              />
              Send this query for public web search
            </label>
          </form>
        </details>
      )}
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      {remote.status === 'loading' && <Loading label="Loading public searches…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No public research has started for this project.</p>
      )}
      {remote.status === 'ready' &&
        remote.data.map((run) => (
          <section className="chief-discovery-run" key={run.id} aria-label={`Search: ${run.query}`}>
            <div className="chief-discovery-run-head">
              <strong>{run.query}</strong>
              <span className="chief-discovery-state">
                {run.status === 'completed' ? `${run.candidates.length} options` : run.status}
              </span>
            </div>
            {(run.status === 'queued' || run.status === 'running') && (
              <p className="subtle">Searching public websites…</p>
            )}
            {run.status === 'failed' && (
              <p className="subtle">{researchFailure(run.errorCode ?? null)}</p>
            )}
            {run.status === 'invalidated' && (
              <p className="subtle">
                This search is no longer available with the current project access.
              </p>
            )}
            {run.status === 'completed' && run.candidates.length === 0 && (
              <p className="subtle">No usable website was found. Try a more specific query.</p>
            )}
            {run.candidates.length > 0 && (
              <ul className="chief-discovery-candidates">
                {run.candidates.map((candidate) => (
                  <li key={candidate.url}>
                    <div>
                      <strong>{candidate.title}</strong>
                      {candidate.researchNote && <p>{candidate.researchNote}</p>}
                      <p>
                        <SafeSourceLink url={candidate.url}>{candidate.url}</SafeSourceLink>
                      </p>
                      <small>
                        {candidate.researchNote
                          ? 'Preliminary AI research · source review pending'
                          : 'Unverified search result'}
                      </small>
                    </div>
                    {candidate.fetchAvailable ? (
                      <button
                        className="button secondary"
                        type="button"
                        onClick={() => onChooseWebsite(candidate.url, candidate.title)}
                      >
                        Investigate this option
                      </button>
                    ) : (
                      <small>This URL cannot be fetched safely</small>
                    )}
                  </li>
                ))}
              </ul>
            )}
            {(run.status === 'queued' || run.status === 'running') && project.canManage && (
              <button
                className="button secondary"
                type="button"
                disabled={task.busy}
                onClick={() =>
                  void task.run(
                    () =>
                      api.cancelChiefDiscoveryRun(project.workspaceId, project.id, run.id, {
                        expectedVersion: run.version,
                      }),
                    reload,
                  )
                }
              >
                Stop search
              </button>
            )}
            {run.status === 'failed' &&
              run.attempts < 2 &&
              project.canManage &&
              project.canExecute && (
                <button
                  className="button secondary"
                  type="button"
                  disabled={task.busy}
                  onClick={() =>
                    void task.run(
                      () =>
                        api.retryChiefDiscoveryRun(project.workspaceId, project.id, run.id, {
                          expectedVersion: run.version,
                        }),
                      reload,
                    )
                  }
                >
                  Retry search
                </button>
              )}
            {project.canManage && (
              <div className="chief-discovery-actions">
                {confirmDeleteId === run.id ? (
                  <>
                    <button
                      className="button secondary"
                      type="button"
                      disabled={task.busy}
                      onClick={() =>
                        void task.run(
                          () =>
                            api.deleteChiefDiscoveryRun(
                              project.workspaceId,
                              project.id,
                              run.id,
                              run.version,
                            ),
                          () => {
                            setConfirmDeleteId(null)
                            reload()
                          },
                        )
                      }
                    >
                      Confirm delete search history
                    </button>
                    <button
                      className="button secondary"
                      type="button"
                      onClick={() => setConfirmDeleteId(null)}
                    >
                      Keep search
                    </button>
                  </>
                ) : (
                  <button
                    className="button secondary"
                    type="button"
                    onClick={() => setConfirmDeleteId(run.id)}
                  >
                    Delete search history
                  </button>
                )}
              </div>
            )}
          </section>
        ))}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <button className="button secondary" type="button" onClick={reload}>
          Refresh searches
        </button>
      )}
    </section>
  )
}
