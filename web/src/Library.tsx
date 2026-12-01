import { useCallback, useState, type FormEvent, type SyntheticEvent } from 'react'
import { api, type ExecutiveDto, type ExcerptDto, type InsightDto, type Scope } from './api'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import { InsightMaintenance, InternalReference } from './KnowledgeTools'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  PageHeading,
  TaskFeedback,
  formatDate,
  today,
  utcDate,
} from './ui'

export function LibraryPage({ executive, scope }: { executive: ExecutiveDto; scope: Scope }) {
  const [revision, setRevision] = useState(0)
  return (
    <>
      <PageHeading number="02" title="The thinking behind the voice.">
        A private library is not a public brief. Only explicitly cleared, exact excerpts are
        available at the writing desk.
      </PageHeading>
      {executive.capabilities.readPrivate ? (
        <PrivateLibrary
          executive={executive}
          scope={scope}
          onChanged={() => setRevision((value) => value + 1)}
        />
      ) : (
        <Notice>
          <strong>Your view: public editorial evidence.</strong>
          <p>
            This role cannot read private insights, parent transcripts, or clearance history. The
            list below comes from the separately authorized public-eligible endpoint.
          </p>
        </Notice>
      )}
      {(executive.capabilities.draft || executive.capabilities.approve) && (
        <PublicLibrary scope={scope} revision={revision} />
      )}
      {executive.capabilities.readPrivate && <InternalReference scope={scope} />}
    </>
  )
}

function PublicLibrary({ scope, revision }: { scope: Scope; revision: number }) {
  const load = useCallback(
    (signal: AbortSignal) => api.eligibleExcerpts(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(`${scope.executiveId}:public:${revision}`, load)
  return (
    <section className="section-block" aria-labelledby="public-library-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">THE PUBLIC-ELIGIBLE COLLECTION</p>
          <h2 id="public-library-heading">Cleared for the editorial desk</h2>
        </div>
        <span className="badge badge-green">Exact excerpts only</span>
      </div>
      {remote.status === 'loading' && <Loading label="Checking current public clearance…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' &&
        (remote.data.length === 0 ? (
          <Empty title="Nothing is cleared for public use yet">
            An authorized executive must select and explicitly clear an exact excerpt. Private
            material is never substituted.
          </Empty>
        ) : (
          <div className="excerpt-grid">
            {remote.data.map((excerpt) => (
              <article className="quote-sheet" key={excerpt.id}>
                <div className="section-topline">
                  <span className="badge badge-green">Cleared · revision {excerpt.revision}</span>
                  <span className="meta">{excerpt.topic}</span>
                </div>
                <blockquote>{excerpt.text}</blockquote>
                <p className="attribution">— {excerpt.speaker}</p>
                <p>
                  <strong>Public context</strong>
                  <br />
                  {excerpt.publicContext}
                </p>
                <p className="meta">
                  {excerpt.source} · {formatDate(excerpt.sourceDate)}
                </p>
              </article>
            ))}
          </div>
        ))}
    </section>
  )
}

function PrivateLibrary({
  executive,
  scope,
  onChanged,
}: {
  executive: ExecutiveDto
  scope: Scope
  onChanged: () => void
}) {
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const [selected, setSelected] = useState<InsightDto | null>(null)
  const [overrides, setOverrides] = useState<Record<string, ExcerptDto>>({})
  const [created, setCreated] = useState<ExcerptDto[]>([])
  const loadInsights = useCallback(
    (signal: AbortSignal) => api.insights(scope, query, signal),
    [scope.workspaceId, scope.executiveId, query],
  )
  const loadExcerpts = useCallback(
    (signal: AbortSignal) => api.excerpts(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const insights = useRemote(`${scope.executiveId}:insights:${query}`, loadInsights)
  const excerpts = useRemote(`${scope.executiveId}:excerpts`, loadExcerpts)
  const collection =
    excerpts.remote.status === 'ready'
      ? [...excerpts.remote.data.map((item) => overrides[item.id] ?? item), ...created]
      : []

  function excerptCreated(item: ExcerptDto) {
    setCreated((current) => [...current, item])
    onChanged()
  }
  function excerptUpdated(item: ExcerptDto) {
    setOverrides((current) => ({ ...current, [item.id]: item }))
    setCreated((current) => current.map((value) => (value.id === item.id ? item : value)))
    onChanged()
  }
  return (
    <>
      <div className="section-heading">
        <div>
          <p className="eyebrow">OWNER’S READING ROOM</p>
          <h2>Private insights</h2>
        </div>
        <span className="badge badge-private">Private by default</span>
      </div>
      <Notice>
        <strong>Clear a passage, never the whole library.</strong>
        <p>
          Private context stays here. An excerpt’s separate public context will travel with the
          exact selected text.
        </p>
      </Notice>
      <div className="library-layout">
        <div className="stack">
          {executive.capabilities.manageKnowledge && (
            <CaptureInsight
              executive={executive}
              scope={scope}
              onCreated={(item) => {
                setSelected(item)
                setSearch('')
                setQuery('')
                insights.reload()
              }}
            />
          )}
          <section className="panel" aria-labelledby="find-insight-heading">
            <h3 id="find-insight-heading">Find an insight</h3>
            <form
              className="search-form"
              role="search"
              onSubmit={(event) => {
                event.preventDefault()
                setQuery(search)
                insights.reload()
              }}
            >
              <label htmlFor="insight-search" className="sr-only">
                Search private insights
              </label>
              <input
                id="insight-search"
                type="search"
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                placeholder="Search private insights…"
              />
              <button type="submit" className="button secondary">
                Search
              </button>
            </form>
            {insights.remote.status === 'loading' && (
              <Loading label="Searching your private library…" />
            )}
            {insights.remote.status === 'error' && (
              <ErrorNotice error={insights.remote.error} retry={insights.reload} />
            )}
            {insights.remote.status === 'ready' &&
              (insights.remote.data.length === 0 ? (
                <Empty title={query ? 'No matching insights' : 'Your private library starts here'}>
                  {query
                    ? 'Try another phrase. No public or sample material has been substituted.'
                    : 'Capture a firsthand perspective, story, or opinion above. It will remain private.'}
                </Empty>
              ) : (
                <ul className="insight-list">
                  {insights.remote.data.map((insight) => (
                    <li key={insight.id}>
                      <button
                        className="insight-choice"
                        type="button"
                        aria-pressed={selected?.id === insight.id}
                        onClick={() => setSelected(insight)}
                      >
                        <span className="section-topline">
                          <strong>{insight.topic || 'Untitled topic'}</strong>
                          <span className="badge badge-private">{insight.status}</span>
                        </span>
                        <span className="insight-preview">
                          {insight.text.slice(0, 150)}
                          {insight.text.length > 150 ? '…' : ''}
                        </span>
                        <span className="meta">
                          {insight.speaker} · {formatDate(insight.sourceDate)} · revision{' '}
                          {insight.version}
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              ))}
          </section>
        </div>
        <section className="panel selection-panel" aria-labelledby="select-excerpt-heading">
          <p className="eyebrow">PRECISION, NOT BLANKET PERMISSION</p>
          <h2 id="select-excerpt-heading">Choose exactly what can be shared.</h2>
          {selected ? (
            <ExactExcerpt
              key={`${selected.id}:${selected.version}`}
              scope={scope}
              insight={selected}
              canCreate={executive.capabilities.manageKnowledge}
              onCreated={excerptCreated}
            />
          ) : (
            <Empty title="Select a private insight">
              Choose an insight from the reading room. Then highlight a specific passage with your
              mouse or Shift + arrow keys.
            </Empty>
          )}
          {selected && executive.capabilities.manageKnowledge && (
            <InsightMaintenance
              key={`maintenance:${selected.id}:${selected.version}`}
              scope={scope}
              insight={selected}
              onChanged={(current) => {
                setSelected(current)
                setOverrides({})
                setCreated([])
                insights.reload()
                excerpts.reload()
                onChanged()
              }}
            />
          )}
        </section>
      </div>
      <section className="section-block" aria-labelledby="clearance-heading">
        <div className="section-heading">
          <div>
            <p className="eyebrow">EXPLICIT PERMISSION</p>
            <h2 id="clearance-heading">Excerpt clearance & history</h2>
          </div>
        </div>
        {excerpts.remote.status === 'loading' && (
          <Loading label="Loading private excerpt revisions…" />
        )}
        {excerpts.remote.status === 'error' && (
          <ErrorNotice error={excerpts.remote.error} retry={excerpts.reload} />
        )}
        {excerpts.remote.status === 'ready' &&
          (collection.length === 0 ? (
            <Empty title="No excerpts selected yet">
              Selecting an excerpt saves it privately. Clearing it is a separate, deliberate action.
            </Empty>
          ) : (
            <div className="excerpt-grid">
              {collection.map((excerpt) => (
                <ExcerptClearance
                  key={excerpt.id}
                  scope={scope}
                  excerpt={excerpt}
                  canClear={executive.capabilities.clear}
                  onUpdated={excerptUpdated}
                />
              ))}
            </div>
          ))}
      </section>
    </>
  )
}

function CaptureInsight({
  executive,
  scope,
  onCreated,
}: {
  executive: ExecutiveDto
  scope: Scope
  onCreated: (insight: InsightDto) => void
}) {
  const [text, setText] = useState('')
  const [speaker, setSpeaker] = useState(executive.name)
  const [context, setContext] = useState('')
  const [source, setSource] = useState('')
  const [sourceDate, setSourceDate] = useState(today)
  const [topic, setTopic] = useState('')
  const task = useTask()
  useUnsavedWarning(!!text)
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      async () =>
        api.createInsight(scope, {
          text,
          speaker,
          context,
          source,
          sourceDate: utcDate(sourceDate),
          topic,
        }),
      (item) => {
        onCreated(item)
        setText('')
        setContext('')
        setSource('')
        setTopic('')
        task.setMessage(
          'Insight saved privately to the server. Nothing has been cleared for public use.',
        )
      },
    )
  }
  return (
    <section className="panel">
      <h3>Capture a firsthand insight</h3>
      <form className="stack" onSubmit={submit} aria-label="Capture private insight">
        <Field
          label="Private insight"
          hint="A thought, story, or observation in the executive’s own words."
        >
          {(id) => (
            <textarea
              id={id}
              rows={5}
              value={text}
              onChange={(event) => setText(event.target.value)}
              required
            />
          )}
        </Field>
        <Field label="Private context">
          {(id) => (
            <textarea
              id={id}
              rows={2}
              value={context}
              onChange={(event) => setContext(event.target.value)}
              required
            />
          )}
        </Field>
        <div className="form-grid">
          <Field label="Speaker">
            {(id) => (
              <input
                id={id}
                value={speaker}
                onChange={(event) => setSpeaker(event.target.value)}
                required
              />
            )}
          </Field>
          <Field label="Topic">
            {(id) => (
              <input
                id={id}
                value={topic}
                onChange={(event) => setTopic(event.target.value)}
                required
              />
            )}
          </Field>
          <Field label="Source / provenance">
            {(id) => (
              <input
                id={id}
                placeholder="e.g. Written executive intake"
                value={source}
                onChange={(event) => setSource(event.target.value)}
                required
              />
            )}
          </Field>
          <Field label="Source date (UTC)">
            {(id) => (
              <input
                id={id}
                type="date"
                value={sourceDate}
                onChange={(event) => setSourceDate(event.target.value)}
                required
              />
            )}
          </Field>
        </div>
        <button type="submit" className="button primary" disabled={task.busy}>
          {task.busy ? 'Saving privately…' : 'Save private insight'}
        </button>
        <TaskFeedback {...task} />
      </form>
    </section>
  )
}

function ExactExcerpt({
  scope,
  insight,
  canCreate,
  onCreated,
}: {
  scope: Scope
  insight: InsightDto
  canCreate: boolean
  onCreated: (item: ExcerptDto) => void
}) {
  const [range, setRange] = useState({ start: 0, end: 0 })
  const [publicContext, setPublicContext] = useState('')
  const task = useTask()
  const selectedText = insight.text.slice(range.start, range.end)
  function select(event: SyntheticEvent<HTMLTextAreaElement>) {
    setRange({ start: event.currentTarget.selectionStart, end: event.currentTarget.selectionEnd })
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      async () => {
        if (range.end <= range.start)
          throw new Error('Highlight an exact, non-empty passage in the private insight first.')
        return api.createExcerpt(scope, {
          insightId: insight.id,
          insightVersion: insight.version,
          start: range.start,
          length: range.end - range.start,
          publicContext,
        })
      },
      (item) => {
        onCreated(item)
        task.setMessage(
          'Exact excerpt saved privately. Review it below and explicitly clear it when ready.',
        )
      },
    )
  }
  return (
    <form className="stack" onSubmit={submit} aria-label="Select exact excerpt">
      <p className="meta">
        {insight.speaker} · {insight.source} · {formatDate(insight.sourceDate)} · insight revision{' '}
        {insight.version}
      </p>
      <Field
        label="Private insight text — select a passage"
        hint="Read-only source. Use Shift + arrow keys or a pointer to highlight precisely the words you intend to review. Offsets use UTF-16, just like the server."
      >
        {(id) => (
          <textarea
            id={id}
            className="source-text"
            rows={8}
            value={insight.text}
            readOnly
            onSelect={select}
            onKeyUp={select}
            onMouseUp={select}
          />
        )}
      </Field>
      <div className="selection-preview" aria-live="polite">
        <span className="eyebrow">EXACT SELECTION</span>
        {selectedText ? (
          <>
            <blockquote>{selectedText}</blockquote>
            <span className="meta">
              Start {range.start} · length {range.end - range.start} UTF-16 units
            </span>
          </>
        ) : (
          <p>No passage selected.</p>
        )}
      </div>
      <Field
        label="Public context for this excerpt"
        hint="This context is shared with editors and public drafting. Do not copy confidential parent context."
      >
        {(id) => (
          <textarea
            id={id}
            rows={3}
            value={publicContext}
            onChange={(event) => setPublicContext(event.target.value)}
            required
          />
        )}
      </Field>
      <button
        className="button secondary"
        type="submit"
        disabled={!canCreate || !selectedText || task.busy}
      >
        {task.busy ? 'Saving…' : 'Save exact excerpt privately'}
      </button>
      <TaskFeedback {...task} />
    </form>
  )
}

function ExcerptClearance({
  excerpt,
  scope,
  canClear,
  onUpdated,
}: {
  excerpt: ExcerptDto
  scope: Scope
  canClear: boolean
  onUpdated: (item: ExcerptDto) => void
}) {
  const [reason, setReason] = useState('')
  const [historyOpen, setHistoryOpen] = useState(false)
  const task = useTask()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const action = excerpt.cleared ? 'revoke' : 'clear'
    void task.run(
      () => api.clearance(scope, excerpt.id, action, { expectedVersion: excerpt.version, reason }),
      (item) => {
        onUpdated(item)
        setReason('')
        task.setMessage(
          item.cleared
            ? 'This exact excerpt is now cleared. No other private material is included.'
            : 'Clearance revoked. Dependent drafts need fresh review; earlier external copies may still exist.',
        )
      },
    )
  }
  return (
    <article
      className="quote-sheet"
      aria-label={`Excerpt revision ${excerpt.revision}`}
      data-testid="clearance-excerpt"
    >
      <div className="section-topline">
        <span className={`badge ${excerpt.cleared ? 'badge-green' : 'badge-private'}`}>
          {excerpt.superseded
            ? 'Superseded'
            : excerpt.cleared
              ? 'Cleared for public use'
              : 'Private · not cleared'}
        </span>
        <span className="meta">Revision {excerpt.revision}</span>
      </div>
      <blockquote>{excerpt.text}</blockquote>
      <p className="attribution">— {excerpt.speaker}</p>
      <p>
        <strong>Public context</strong>
        <br />
        {excerpt.publicContext}
      </p>
      <p className="meta">
        {excerpt.source} · {formatDate(excerpt.sourceDate)} · concurrency revision {excerpt.version}
      </p>
      {canClear && !excerpt.superseded && (
        <form className="stack clearance-form" onSubmit={submit}>
          {excerpt.cleared && (
            <Notice tone="warning">
              Revocation invalidates dependent drafts and approvals and blocks new exports. Earlier
              external copies may still exist.
            </Notice>
          )}
          <Field label={excerpt.cleared ? 'Reason for revocation' : 'Reason for clearance'}>
            {(id) => (
              <textarea
                id={id}
                rows={2}
                value={reason}
                onChange={(event) => setReason(event.target.value)}
                required
              />
            )}
          </Field>
          <button
            type="submit"
            className={`button ${excerpt.cleared ? 'danger' : 'primary'}`}
            disabled={task.busy}
          >
            {task.busy
              ? 'Updating clearance…'
              : excerpt.cleared
                ? 'Revoke clearance'
                : 'Clear this exact excerpt'}
          </button>
        </form>
      )}
      <TaskFeedback {...task} />
      <button
        type="button"
        className="text-button history-toggle"
        aria-expanded={historyOpen}
        onClick={() => setHistoryOpen((value) => !value)}
      >
        {historyOpen ? 'Hide clearance history' : 'View clearance history'}
      </button>
      {historyOpen && <ClearanceHistory scope={scope} excerpt={excerpt} />}
    </article>
  )
}

function ClearanceHistory({ scope, excerpt }: { scope: Scope; excerpt: ExcerptDto }) {
  const load = useCallback(
    (signal: AbortSignal) => api.clearanceHistory(scope, excerpt.id, signal),
    [scope.workspaceId, scope.executiveId, excerpt.id],
  )
  const { remote, reload } = useRemote(`${excerpt.id}:${excerpt.version}`, load)
  return (
    <div className="clearance-history">
      {remote.status === 'loading' && <Loading label="Loading clearance audit history…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' &&
        (remote.data.length === 0 ? (
          <p className="subtle">No clearance events yet.</p>
        ) : (
          <ol>
            {remote.data.map((event) => (
              <li key={event.id}>
                <strong>
                  {event.action} · revision {event.revision}
                </strong>
                <p>{event.reason}</p>
                <small>
                  {formatDate(event.at)} · actor <span className="identifier">{event.actorId}</span>
                </small>
              </li>
            ))}
          </ol>
        ))}
    </div>
  )
}
