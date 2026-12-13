import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type ChiefProjectDto, type ChiefScoutPageDto, type ChiefScoutRunDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink, TaskFeedback } from './ui'
import './ChiefSiteScout.css'

const activeStatuses = new Set(['queued', 'fetching'])

function displayTime(value?: string | null) {
  if (!value) return 'Time unavailable'
  const date = new Date(value)
  return Number.isNaN(date.valueOf()) ? 'Time unavailable' : date.toLocaleString()
}

function hostFrom(value: string) {
  try {
    const url = new URL(value)
    if (url.protocol !== 'https:' || url.username || url.password || url.port || url.hash)
      return null
    return url.hostname
  } catch {
    return null
  }
}

function runLabel(status: string) {
  switch (status) {
    case 'queued':
      return 'Waiting to read'
    case 'fetching':
      return 'Reading pages'
    case 'awaitingReview':
      return 'Pages ready for review'
    case 'partial':
      return 'Some pages could not be read'
    case 'failed':
      return 'Scout failed'
    case 'cancelled':
      return 'Scout stopped'
    case 'invalidated':
      return 'Project access changed'
    default:
      return status
  }
}

function pageLabel(status: string) {
  switch (status) {
    case 'pendingReview':
      return 'Needs review'
    case 'accepted':
      return 'Included'
    case 'dismissed':
      return 'Not included'
    case 'failed':
      return 'Could not read'
    default:
      return status
  }
}

function SourcePage({
  page,
  canReview,
  busy,
  onReview,
}: {
  page: ChiefScoutPageDto
  canReview: boolean
  busy: boolean
  onReview: (page: ChiefScoutPageDto, accept: boolean) => void
}) {
  return (
    <li className="chief-scout-page">
      <div className="chief-scout-page-head">
        <div>
          <strong>{page.title || 'Untitled page'}</strong>
          <small>
            <SafeSourceLink url={page.url}>{page.url}</SafeSourceLink>
          </small>
        </div>
        <span className="chief-scout-pill">{pageLabel(page.status)}</span>
      </div>
      {page.status === 'failed' && (
        <p className="chief-scout-small">
          The page could not be read: {page.errorCode || 'unknown error'}.
        </p>
      )}
      {page.text && page.status !== 'dismissed' && (
        <details className="chief-scout-evidence">
          <summary>View extracted text and links</summary>
          <p className="chief-scout-small">
            Captured {displayTime(page.fetchedAt)} · page version {page.version} · evidence is
            reviewed per page
          </p>
          <blockquote>{page.text}</blockquote>
          {page.contactLinks.length > 0 && (
            <div className="chief-scout-found-links">
              <strong>Possible routes on this page</strong>
              <ul>
                {page.contactLinks.map((link, index) => (
                  <li key={`${link.kind}:${link.value}:${index}`}>
                    {link.label || link.kind}: {link.value}
                  </li>
                ))}
              </ul>
              {page.status !== 'accepted' && (
                <small>Unverified until you accept this exact page.</small>
              )}
            </div>
          )}
        </details>
      )}
      {canReview && page.status === 'pendingReview' && (
        <div className="chief-scout-page-actions">
          <button
            type="button"
            className="button secondary"
            disabled={busy}
            onClick={() => onReview(page, true)}
          >
            Use this page
          </button>
          <button
            type="button"
            className="button secondary"
            disabled={busy}
            onClick={() => onReview(page, false)}
          >
            Exclude
          </button>
        </div>
      )}
    </li>
  )
}

function ScoutCard({ run }: { run: ChiefScoutRunDto }) {
  const card = run.card
  if (!card) return null
  const activityPage = run.pages.find((page) => page.id === card.activityPageId)
  const route = card.routes[0]
  return (
    <article
      className="chief-scout-card"
      aria-label={`Reviewed site findings for ${card.targetName}`}
    >
      <div className="chief-scout-card-title">
        <span className="chief-scout-pill">Reviewed source findings</span>
        <h4>{card.targetName}</h4>
        <span>{card.host}</span>
      </div>
      <dl className="chief-scout-facts">
        <div>
          <dt>What this site says</dt>
          <dd>{card.activityQuote || 'Unknown'}</dd>
          {activityPage && card.activityQuote && (
            <small>
              <SafeSourceLink url={activityPage.url}>Read supporting page</SafeSourceLink> ·
              captured {displayTime(activityPage.fetchedAt)}
            </small>
          )}
        </div>
        <div>
          <dt>Why relevant</dt>
          <dd>Needs a goal-specific evidence review</dd>
        </div>
        <div>
          <dt>Published route</dt>
          <dd>{route ? `${route.label || route.kind}: ${route.value}` : 'Unknown'}</dd>
          {route && (
            <small>
              <SafeSourceLink url={route.pageUrl}>Read supporting page</SafeSourceLink> · page
              version {route.pageVersion}
            </small>
          )}
        </div>
      </dl>
      {card.routes.length > 1 && (
        <details className="chief-scout-more-routes">
          <summary>{card.routes.length - 1} more published routes</summary>
          <ul>
            {card.routes.slice(1).map((item, index) => (
              <li key={`${item.pageId}:${item.kind}:${item.value}:${index}`}>
                {item.label || item.kind}: {item.value} ·{' '}
                <SafeSourceLink url={item.pageUrl}>Source</SafeSourceLink>
              </li>
            ))}
          </ul>
        </details>
      )}
      {card.unknowns.length > 0 && (
        <p className="chief-scout-small">Still unknown: {card.unknowns.join(' · ')}</p>
      )}
      <p className="chief-scout-small">
        These are source findings. No outreach has been drafted or sent.
      </p>
    </article>
  )
}

export function ChiefSiteScout({
  project,
  suggestedUrl,
  suggestedTargetName,
  requestOpenToken = 0,
}: {
  project: ChiefProjectDto
  suggestedUrl?: string
  suggestedTargetName?: string
  requestOpenToken?: number
}) {
  const [targetName, setTargetName] = useState('')
  const [seedUrl, setSeedUrl] = useState('')
  const [consent, setConsent] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [deleteId, setDeleteId] = useState<string | null>(null)
  const startKey = useRef<string | null>(null)
  const reviewKeys = useRef(new Map<string, string>())
  const urlInput = useRef<HTMLInputElement>(null)
  const section = useRef<HTMLElement>(null)
  const task = useTask()
  useEffect(() => {
    if (!suggestedUrl) return
    setSeedUrl(suggestedUrl)
    if (suggestedTargetName) setTargetName(suggestedTargetName)
    setConsent(false)
    startKey.current = null
    section.current?.scrollIntoView?.({ block: 'start', behavior: 'auto' })
    urlInput.current?.focus()
  }, [suggestedUrl, suggestedTargetName, requestOpenToken])
  const load = useCallback(
    (signal: AbortSignal) => api.chiefScoutRuns(project.workspaceId, project.id, signal),
    [project.workspaceId, project.id],
  )
  const { remote, reload } = useRemote(`chief-scout-${project.workspaceId}-${project.id}`, load)
  const runs = remote.status === 'ready' ? remote.data : []
  const run = runs.find((item) => item.id === selectedId) ?? runs[0]
  const active = runs.some((item) => activeStatuses.has(item.status))
  useEffect(() => {
    if (!active) return
    const timer = window.setInterval(reload, 4000)
    return () => window.clearInterval(timer)
  }, [active, reload])
  const canWrite = project.canManage && project.canExecute
  const canStart =
    canWrite && !active && !!hostFrom(seedUrl.trim()) && !!targetName.trim() && consent
  const pagesRead = run?.pages.filter((page) => page.status !== 'failed').length ?? 0
  const pagesPending = run?.pages.filter((page) => page.status === 'pendingReview').length ?? 0

  return (
    <section ref={section} className="chief-site-scout" aria-label="Website intelligence">
      <div className="chief-scout-heading">
        <div>
          <p className="eyebrow">WEBSITE INTELLIGENCE</p>
          <h3>Scout a company site</h3>
          <p>Find relevant pages and published ways to reach the team.</p>
        </div>
        <span className="chief-scout-mark" aria-hidden="true">
          ⌕
        </span>
      </div>
      {canWrite && (
        <form
          className="chief-scout-form"
          onSubmit={(event) => {
            event.preventDefault()
            if (!canStart) return
            const idempotencyKey = startKey.current ?? crypto.randomUUID()
            startKey.current = idempotencyKey
            void task.run(
              () =>
                api.startChiefScoutRun(
                  project.workspaceId,
                  project.id,
                  {
                    expectedProjectVersion: project.version,
                    targetName: targetName.trim(),
                    seedUrl: seedUrl.trim(),
                    maxPages: 5,
                    fetchConsent: consent,
                  },
                  idempotencyKey,
                ),
              (created) => {
                startKey.current = null
                setSelectedId(created.id)
                setConsent(false)
                reload()
              },
            )
          }}
        >
          <label>
            <span>Company or person</span>
            <input
              value={targetName}
              maxLength={200}
              onChange={(event) => {
                startKey.current = null
                setTargetName(event.target.value)
              }}
              placeholder="Name to research"
              required
            />
          </label>
          <label>
            <span>Official website</span>
            <input
              ref={urlInput}
              type="url"
              value={seedUrl}
              maxLength={2000}
              onChange={(event) => {
                startKey.current = null
                setSeedUrl(event.target.value)
              }}
              placeholder="https://example.com/"
              required
            />
          </label>
          <div className="chief-scout-submit">
            <label className="checkbox-row">
              <input
                type="checkbox"
                checked={consent}
                onChange={(event) => setConsent(event.target.checked)}
              />
              Read up to five public pages on {hostFrom(seedUrl.trim()) || 'this site'}
            </label>
            <button type="submit" className="button primary" disabled={!canStart || task.busy}>
              Scout this site
            </button>
          </div>
        </form>
      )}
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      {remote.status === 'loading' && <Loading label="Loading saved scouts…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && runs.length === 0 && (
        <p className="chief-scout-empty">
          No site scouted yet. Choose a company and its official website.
        </p>
      )}
      {remote.status === 'ready' && runs.length > 1 && (
        <label className="chief-scout-selector">
          <span>Saved site scouts</span>
          <select value={run?.id ?? ''} onChange={(event) => setSelectedId(event.target.value)}>
            {runs.map((item) => (
              <option key={item.id} value={item.id}>
                {item.targetName} · {runLabel(item.status)}
              </option>
            ))}
          </select>
        </label>
      )}
      {remote.status === 'ready' && run && (
        <div className="chief-scout-result">
          <div className="chief-scout-progress" role="status" aria-live="polite">
            <div>
              <strong>{run.targetName}</strong>
              <span>{run.host}</span>
            </div>
            <span className="chief-scout-pill">{runLabel(run.status)}</span>
          </div>
          <ol className="chief-scout-steps" aria-label="Site scout progress">
            <li
              className={
                activeStatuses.has(run.status)
                  ? 'current'
                  : (run.status === 'awaitingReview' || run.status === 'partial') && pagesRead > 0
                    ? 'done'
                    : ''
              }
            >
              Find pages
            </li>
            <li className={pagesPending > 0 ? 'current' : run.card ? 'done' : ''}>
              Review sources
            </li>
            <li className={run.card ? 'current' : ''}>Target card</li>
          </ol>
          <p className="chief-scout-small">
            {pagesRead} of {run.maxPages} pages read · {pagesPending} waiting for review
          </p>
          {run.status === 'partial' && (
            <p className="chief-scout-alert">
              Some pages could not be read. Review the available pages; missing details remain
              unknown.
            </p>
          )}
          {run.status === 'failed' && (
            <p className="chief-scout-alert">
              No usable pages were saved. {run.errorCode || 'The website could not be read.'}
            </p>
          )}
          {run.status === 'invalidated' && (
            <p className="chief-scout-alert">
              This result is no longer available with current project access.
            </p>
          )}
          {activeStatuses.has(run.status) && canWrite && (
            <button
              type="button"
              className="button secondary"
              disabled={task.busy}
              onClick={() =>
                void task.run(
                  () =>
                    api.cancelChiefScoutRun(project.workspaceId, project.id, run.id, {
                      expectedVersion: run.version,
                    }),
                  reload,
                )
              }
            >
              Stop scout
            </button>
          )}
          {run.status === 'failed' && canWrite && run.attempts < 2 && (
            <button
              type="button"
              className="button secondary"
              disabled={task.busy}
              onClick={() =>
                void task.run(
                  () =>
                    api.retryChiefScoutRun(project.workspaceId, project.id, run.id, {
                      expectedVersion: run.version,
                    }),
                  reload,
                )
              }
            >
              Retry scout
            </button>
          )}
          {run.pages.length > 0 && (
            <div className="chief-scout-layout">
              <div className="chief-scout-manifest">
                <h4>Sources</h4>
                <ul>
                  {run.pages.map((page) => (
                    <SourcePage
                      key={page.id}
                      page={page}
                      canReview={project.canManage}
                      busy={task.busy}
                      onReview={(item, accept) => {
                        const action = `${run.id}:${item.id}:${item.version}:${accept}`
                        let key = reviewKeys.current.get(action)
                        if (!key) {
                          key = crypto.randomUUID()
                          reviewKeys.current.set(action, key)
                        }
                        void task.run(
                          () =>
                            api.reviewChiefScoutPage(
                              project.workspaceId,
                              project.id,
                              run.id,
                              item.id,
                              {
                                expectedVersion: item.version,
                                accept,
                              },
                              key,
                            ),
                          reload,
                        )
                      }}
                    />
                  ))}
                </ul>
              </div>
              <div>
                {run.card ? (
                  <ScoutCard run={run} />
                ) : (
                  <div className="chief-scout-card chief-scout-card-empty">
                    <strong>Target card waiting</strong>
                    <p>
                      Review a page to see what the site supports. Unreviewed links are only leads.
                    </p>
                  </div>
                )}
              </div>
            </div>
          )}
          {run.card && canWrite && (
            <button
              type="button"
              className="button primary chief-scout-next"
              onClick={() => {
                setTargetName('')
                setSeedUrl('')
                setConsent(false)
                urlInput.current?.focus()
              }}
            >
              Scout another site
            </button>
          )}
          {project.canManage && !activeStatuses.has(run.status) && (
            <div className="chief-scout-delete">
              {deleteId === run.id ? (
                <>
                  <span>Delete this scout and its captured text?</span>
                  <button
                    type="button"
                    className="button secondary"
                    disabled={task.busy}
                    onClick={() =>
                      void task.run(
                        () =>
                          api.deleteChiefScoutRun(
                            project.workspaceId,
                            project.id,
                            run.id,
                            run.version,
                          ),
                        () => {
                          setDeleteId(null)
                          setSelectedId(null)
                          reload()
                        },
                      )
                    }
                  >
                    Confirm delete
                  </button>
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => setDeleteId(null)}
                  >
                    Keep scout
                  </button>
                </>
              ) : (
                <button
                  type="button"
                  className="button secondary"
                  onClick={() => setDeleteId(run.id)}
                >
                  Delete scout
                </button>
              )}
            </div>
          )}
        </div>
      )}
    </section>
  )
}
