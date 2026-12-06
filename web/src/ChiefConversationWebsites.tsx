import { useCallback, useRef, useState } from 'react'
import { api } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Field, Loading, SafeSourceLink, TaskFeedback } from './ui'

export function ChiefConversationWebsites({
  conversationId,
  suggestedUrls,
  onAccepted,
}: {
  conversationId: string
  suggestedUrls: string[]
  onAccepted: () => void
}) {
  const [open, setOpen] = useState(false)
  const [url, setUrl] = useState('')
  const [consent, setConsent] = useState(false)
  const fetchKey = useRef<string | null>(null)
  const task = useTask()
  const load = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefConversationWebsites(conversationId, signal) : Promise.resolve([]),
    [conversationId, open],
  )
  const { remote, reload } = useRemote(`chief-conversation-websites-${conversationId}`, load)
  return (
    <details className="stack" onToggle={(event) => setOpen(event.currentTarget.open)}>
      <summary>Website references in this conversation</summary>
      <p className="subtle">
        A URL in your answer is not opened automatically. Choose one to fetch, review its extracted
        text, and then choose an exact passage for Chief planning. The site is external evidence,
        not a statement from you.
      </p>
      {suggestedUrls.length > 0 && (
        <div className="actions" aria-label="URLs mentioned in your answers">
          {suggestedUrls.map((suggested) => (
            <button
              key={suggested}
              type="button"
              className="button secondary"
              onClick={() => {
                setUrl(suggested)
                fetchKey.current = null
              }}
            >
              Use {suggested}
            </button>
          ))}
        </div>
      )}
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault()
          const key = fetchKey.current ?? crypto.randomUUID()
          fetchKey.current = key
          void task.run(
            () =>
              api.fetchChiefConversationWebsite(
                conversationId,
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
          label="Conversation website URL"
          hint="The host must be on the operator-approved source list."
        >
          {(id) => (
            <input
              id={id}
              type="url"
              value={url}
              required
              maxLength={2000}
              placeholder="https://example.com/"
              onChange={(event) => {
                setUrl(event.target.value)
                fetchKey.current = null
              }}
            />
          )}
        </Field>
        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={consent}
            onChange={(event) => setConsent(event.target.checked)}
          />
          Fetch this website for private review
        </label>
        <button type="submit" className="button secondary" disabled={!consent || task.busy}>
          Fetch website for review
        </button>
      </form>
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      {remote.status === 'loading' && <Loading label="Loading website references…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No website has been fetched for this conversation.</p>
      )}
      {remote.status === 'ready' && (
        <ul className="chief-source-list">
          {remote.data.map((website) => (
            <li key={website.id}>
              <p>
                <SafeSourceLink url={website.url}>{website.title || website.url}</SafeSourceLink> ·{' '}
                {website.status}
              </p>
              {website.status === 'failed' && (
                <p className="subtle">
                  Fetch failed: {website.errorCode}. Review the URL and retry.
                </p>
              )}
              {website.status === 'pendingReview' && (
                <>
                  <blockquote>{website.text}</blockquote>
                  <p className="subtle">
                    External website · publication date unknown. Check factual claims before use.
                    This text is still outside Chief planning.
                  </p>
                  {website.warnings.length > 0 && (
                    <p className="subtle">Review flags: {website.warnings.join(', ')}</p>
                  )}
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
                              api.reviewChiefConversationWebsite(
                                conversationId,
                                website.id,
                                { expectedVersion: website.version, accept },
                                crypto.randomUUID(),
                              ),
                            () => {
                              reload()
                              if (accept) onAccepted()
                            },
                          )
                        }
                      >
                        {accept ? 'Accept as private reference' : 'Dismiss website'}
                      </button>
                    ))}
                  </div>
                </>
              )}
              {website.status === 'accepted' && (
                <p className="subtle">
                  Accepted into your private references. Review the saved source and select only the
                  passage you want in Chief planning.
                </p>
              )}
              {website.status === 'sourceDeleted' && (
                <p className="subtle">
                  The private source was deleted and its extracted text erased.
                </p>
              )}
            </li>
          ))}
        </ul>
      )}
    </details>
  )
}
