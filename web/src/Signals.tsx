import { useCallback, useState, type FormEvent } from 'react'
import { api, type CreateSignalRequest, type ExecutiveDto, type Scope, type SignalDto } from './api'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  PageHeading,
  SafeSourceLink,
  TaskFeedback,
  formatDate,
  safeHttpUrl,
  today,
  utcDate,
} from './ui'

export function SignalsPage({ executive, scope }: { executive: ExecutiveDto; scope: Scope }) {
  const load = useCallback(
    (signal: AbortSignal) => api.signals(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(scope.executiveId, load)
  const [created, setCreated] = useState<SignalDto[]>([])
  const [overrides, setOverrides] = useState<Record<string, SignalDto>>({})
  const signals =
    remote.status === 'ready'
      ? [...created, ...remote.data].map((item) => overrides[item.id] ?? item)
      : []
  return (
    <>
      <PageHeading number="03" title="An outside perspective. A real source.">
        Bring industry context to the executive’s thinking. A supporting passage makes a source
        reviewable; a URL alone does not.
      </PageHeading>
      <Notice>
        <strong>Manual signals, not automatic monitoring.</strong>
        <p>
          Submitting a URL does not fetch it. Source text is untrusted reference material—not
          instructions. Verify the publisher, date, and passage yourself.
        </p>
      </Notice>
      <div className={executive.capabilities.draft ? 'signals-layout' : ''}>
        {executive.capabilities.draft && (
          <CreateSignal
            scope={scope}
            onCreated={(item) => setCreated((current) => [item, ...current])}
          />
        )}
        <section aria-labelledby="signal-list-heading">
          <div className="section-heading">
            <div>
              <p className="eyebrow">THE SOURCE DESK</p>
              <h2 id="signal-list-heading">Industry signals</h2>
            </div>
          </div>
          {remote.status === 'loading' && <Loading label="Loading authorized signals…" />}
          {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
          {remote.status === 'ready' &&
            (signals.length === 0 ? (
              <Empty title="No industry signals yet">
                An editor can add a source and its supporting passage. Nothing is fetched or
                invented automatically.
              </Empty>
            ) : (
              <div className="stack">
                {signals.map((signal) => (
                  <SignalCard
                    key={signal.id}
                    signal={signal}
                    scope={scope}
                    canEdit={executive.capabilities.draft}
                    onUpdated={(item) =>
                      setOverrides((current) => ({ ...current, [item.id]: item }))
                    }
                  />
                ))}
              </div>
            ))}
        </section>
      </div>
    </>
  )
}

function CreateSignal({
  scope,
  onCreated,
}: {
  scope: Scope
  onCreated: (signal: SignalDto) => void
}) {
  const initial = {
    title: '',
    summary: '',
    sourceUrl: '',
    publisher: '',
    publishedAt: today(),
    supportingPassage: '',
    topic: '',
  }
  const [values, setValues] = useState(initial)
  const task = useTask()
  useUnsavedWarning(!!values.supportingPassage || !!values.summary)
  function change(field: keyof CreateSignalRequest, value: string) {
    setValues((current) => ({ ...current, [field]: value }))
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      async () => {
        if (!safeHttpUrl(values.sourceUrl))
          throw new Error(
            'Use an absolute http:// or https:// source URL without embedded credentials.',
          )
        return api.createSignal(scope, { ...values, publishedAt: utcDate(values.publishedAt) })
      },
      (signal) => {
        onCreated(signal)
        setValues(initial)
        task.setMessage('Manual signal saved. Its passage still requires claim-level human review.')
      },
    )
  }
  return (
    <section className="panel" aria-labelledby="create-signal-heading">
      <p className="eyebrow">ADD CONTEXT, NOT NOISE</p>
      <h2 id="create-signal-heading">Record a manual signal</h2>
      <form className="stack" onSubmit={submit} aria-label="Create manual signal">
        <Field label="Signal title">
          {(id) => (
            <input
              id={id}
              value={values.title}
              onChange={(event) => change('title', event.target.value)}
              required
            />
          )}
        </Field>
        <Field label="Why this matters / summary">
          {(id) => (
            <textarea
              id={id}
              rows={3}
              value={values.summary}
              onChange={(event) => change('summary', event.target.value)}
              required
            />
          )}
        </Field>
        <Field
          label="Source URL"
          hint="Reference only. The server will not fetch this URL on submission."
        >
          {(id) => (
            <input
              id={id}
              type="url"
              placeholder="https://"
              value={values.sourceUrl}
              onChange={(event) => change('sourceUrl', event.target.value)}
              required
            />
          )}
        </Field>
        <div className="form-grid">
          <Field label="Publisher">
            {(id) => (
              <input
                id={id}
                value={values.publisher}
                onChange={(event) => change('publisher', event.target.value)}
                required
              />
            )}
          </Field>
          <Field label="Publication date (UTC)">
            {(id) => (
              <input
                id={id}
                type="date"
                value={values.publishedAt}
                onChange={(event) => change('publishedAt', event.target.value)}
                required
              />
            )}
          </Field>
        </div>
        <Field
          label="Supporting source passage"
          hint="Paste the precise passage that could support an external factual claim. A link or summary alone is not evidence."
        >
          {(id) => (
            <textarea
              id={id}
              rows={5}
              value={values.supportingPassage}
              onChange={(event) => change('supportingPassage', event.target.value)}
              required
            />
          )}
        </Field>
        <Field label="Topic">
          {(id) => (
            <input
              id={id}
              value={values.topic}
              onChange={(event) => change('topic', event.target.value)}
              required
            />
          )}
        </Field>
        <button type="submit" className="button primary" disabled={task.busy}>
          {task.busy ? 'Saving signal…' : 'Save manual signal'}
        </button>
        <TaskFeedback {...task} />
      </form>
    </section>
  )
}

function SignalCard({
  signal,
  scope,
  canEdit,
  onUpdated,
}: {
  signal: SignalDto
  scope: Scope
  canEdit: boolean
  onUpdated: (signal: SignalDto) => void
}) {
  const [editing, setEditing] = useState(false)
  const [values, setValues] = useState({
    title: signal.title,
    summary: signal.summary,
    supportingPassage: signal.supportingPassage,
    topic: signal.topic,
  })
  const task = useTask()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      () => api.updateSignal(scope, signal.id, { ...values, expectedVersion: signal.version }),
      (updated) => {
        onUpdated(updated)
        setEditing(false)
        task.setMessage('Signal updated. Dependent drafts and approvals must be reviewed again.')
      },
    )
  }
  return (
    <article className="signal-sheet">
      <div className="section-topline">
        <span className="badge">External source · verify claims</span>
        <span className="meta">{signal.topic}</span>
      </div>
      <h3>{signal.title}</h3>
      <p>{signal.summary}</p>
      <blockquote>{signal.supportingPassage}</blockquote>
      <p className="meta">
        <SafeSourceLink url={signal.sourceUrl}>{signal.publisher}</SafeSourceLink> ·{' '}
        {formatDate(signal.publishedAt)} · revision {signal.version}
      </p>
      {canEdit && (
        <button
          className="text-button"
          type="button"
          aria-expanded={editing}
          onClick={() => setEditing((value) => !value)}
        >
          {editing ? 'Cancel editing' : 'Edit signal evidence'}
        </button>
      )}
      {editing && (
        <form className="stack signal-edit" onSubmit={submit}>
          <Notice tone="warning">
            A material evidence edit invalidates dependent approval. Existing drafts will need fresh
            review before export.
          </Notice>
          <Field label="Revised signal title">
            {(id) => (
              <input
                id={id}
                value={values.title}
                onChange={(event) =>
                  setValues((current) => ({ ...current, title: event.target.value }))
                }
                required
              />
            )}
          </Field>
          <Field label="Revised summary">
            {(id) => (
              <textarea
                id={id}
                value={values.summary}
                onChange={(event) =>
                  setValues((current) => ({ ...current, summary: event.target.value }))
                }
                required
              />
            )}
          </Field>
          <Field label="Revised supporting passage">
            {(id) => (
              <textarea
                id={id}
                rows={5}
                value={values.supportingPassage}
                onChange={(event) =>
                  setValues((current) => ({ ...current, supportingPassage: event.target.value }))
                }
                required
              />
            )}
          </Field>
          <Field label="Revised topic">
            {(id) => (
              <input
                id={id}
                value={values.topic}
                onChange={(event) =>
                  setValues((current) => ({ ...current, topic: event.target.value }))
                }
                required
              />
            )}
          </Field>
          <button type="submit" className="button secondary" disabled={task.busy}>
            {task.busy ? 'Saving…' : 'Save evidence changes'}
          </button>
        </form>
      )}
      <TaskFeedback {...task} />
    </article>
  )
}
