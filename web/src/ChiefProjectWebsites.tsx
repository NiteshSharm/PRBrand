import { useCallback, useEffect, useRef, useState } from 'react'
import { api } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Field, Loading, SafeSourceLink, TaskFeedback } from './ui'

export function ChiefProjectWebsites({
  workspaceId,
  projectId,
  requestOpenToken = 0,
  suggestedUrl,
  onAccepted,
}: {
  workspaceId: string
  projectId: string
  requestOpenToken?: number
  suggestedUrl?: string
  onAccepted?: () => void
}) {
  const [open, setOpen] = useState(false)
  const detailsRef = useRef<HTMLDetailsElement>(null)
  useEffect(() => {
    if (requestOpenToken < 1 || !detailsRef.current) return
    detailsRef.current.open = true
    detailsRef.current.querySelector('summary')?.focus()
  }, [requestOpenToken])
  const [url, setUrl] = useState('')
  useEffect(() => {
    if (requestOpenToken > 0 && suggestedUrl) setUrl(suggestedUrl)
  }, [requestOpenToken, suggestedUrl])
  const [consent, setConsent] = useState(false)
  const fetchKey = useRef<string | null>(null)
  const task = useTask()
  const load = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefProjectWebsites(workspaceId, projectId, signal) : Promise.resolve([]),
    [workspaceId, projectId, open],
  )
  const { remote, reload } = useRemote(`chief-project-websites-${workspaceId}-${projectId}`, load)
  return (
    <details
      ref={detailsRef}
      className="chief-project-websites"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>Project website knowledge</summary>
      <p className="field-hint">
        Fetch a website, inspect its text, then decide whether this project may use it.
      </p>
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault()
          const key = fetchKey.current ?? crypto.randomUUID()
          fetchKey.current = key
          void task.run(
            () =>
              api.fetchChiefProjectWebsite(
                workspaceId,
                projectId,
                { url: url.trim(), fetchConsent: consent },
                key,
              ),
            () => {
              fetchKey.current = null
              setUrl('')
              setConsent(false)
              reload()
            },
          )
        }}
      >
        <Field
          label="Website URL"
          hint="Choose a public HTTPS page; its text is reviewed before use."
        >
          {(id) => (
            <input
              id={id}
              type="url"
              required
              maxLength={2000}
              value={url}
              onChange={(event) => {
                fetchKey.current = null
                setUrl(event.target.value)
              }}
              placeholder="https://example.com/"
            />
          )}
        </Field>
        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={consent}
            onChange={(event) => setConsent(event.target.checked)}
          />
          Fetch this website for this project
        </label>
        <button type="submit" className="button secondary" disabled={task.busy || !consent}>
          Fetch for review
        </button>
      </form>
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      {remote.status === 'loading' && <Loading label="Loading project websites…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No website has been reviewed for this project.</p>
      )}
      {remote.status === 'ready' && (
        <ul>
          {remote.data.map((website) => (
            <li key={website.id}>
              <p>
                <SafeSourceLink url={website.url}>{website.title || website.url}</SafeSourceLink> ·{' '}
                {website.status}
              </p>
              {website.status === 'failed' && (
                <p className="subtle">
                  Fetch failed: {website.errorCode}. Review the URL or retry with a new request.
                </p>
              )}
              {website.status === 'fetching' && (
                <p className="subtle">Fetch started. Refresh this list to check its outcome.</p>
              )}
              {(website.status === 'pendingReview' || website.status === 'accepted') && (
                <>
                  <blockquote>{website.summary}</blockquote>
                  <p className="subtle">
                    External website · {website.publisher} · publication date unknown. This is
                    source text, not a confirmed founder statement.
                  </p>
                  {website.warnings.length > 0 && (
                    <p className="subtle">Review flags: {website.warnings.join(', ')}</p>
                  )}
                </>
              )}
              {website.status === 'pendingReview' && (
                <div className="actions">
                  {([true, false] as const).map((accept) => (
                    <button
                      key={String(accept)}
                      type="button"
                      className="button secondary"
                      disabled={task.busy}
                      onClick={() =>
                        void task.run(
                          () =>
                            api.reviewChiefProjectWebsite(
                              workspaceId,
                              projectId,
                              website.id,
                              { expectedVersion: website.version, accept },
                              crypto.randomUUID(),
                            ),
                          () => {
                            reload()
                            if (accept) onAccepted?.()
                          },
                        )
                      }
                    >
                      {accept ? 'Accept as internal context' : 'Dismiss website'}
                    </button>
                  ))}
                </div>
              )}
              {website.status !== 'fetching' && (
                <button
                  type="button"
                  className="button secondary"
                  disabled={task.busy}
                  onClick={() =>
                    void task.run(
                      () =>
                        api.removeChiefProjectWebsite(
                          workspaceId,
                          projectId,
                          website.id,
                          website.version,
                        ),
                      reload,
                    )
                  }
                >
                  Remove project website
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
    </details>
  )
}
