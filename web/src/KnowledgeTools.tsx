import { useState, type FormEvent } from 'react'
import { api, ApiError, type InsightDto, type InternalAnswerDto, type Scope } from './api'
import { downloadTextFile } from './download'
import { useTask, useUnsavedWarning } from './hooks'
import { Field, Notice, TaskFeedback } from './ui'

export function InsightMaintenance({
  insight,
  scope,
  onChanged,
}: {
  insight: InsightDto
  scope: Scope
  onChanged: (current: InsightDto | null) => void
}) {
  const [editing, setEditing] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [text, setText] = useState(insight.text)
  const [context, setContext] = useState(insight.context)
  const [topic, setTopic] = useState(insight.topic)
  const task = useTask()
  useUnsavedWarning(
    editing && (text !== insight.text || context !== insight.context || topic !== insight.topic),
  )
  function correct(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      () =>
        api.correctInsight(scope, insight.id, {
          expectedVersion: insight.version,
          text,
          context,
          topic,
        }),
      onChanged,
    )
  }
  return (
    <section className="stack section-block" aria-labelledby="insight-maintenance-heading">
      <h3 id="insight-maintenance-heading">Keep this insight current.</h3>
      <Notice tone="warning">
        Corrections supersede old excerpts and remove their clearance. Dependent approvals become
        invalid; new excerpts need fresh clearance. Earlier external copies may still exist.
      </Notice>
      <div className="actions">
        <button
          type="button"
          className="button secondary"
          onClick={() => {
            setEditing((value) => !value)
            setDeleting(false)
          }}
        >
          {editing ? 'Cancel insight correction' : 'Correct private insight'}
        </button>
        <button
          type="button"
          className="button danger"
          onClick={() => {
            setDeleting(true)
            setEditing(false)
          }}
        >
          Delete private insight…
        </button>
      </div>
      {editing && (
        <form className="stack" onSubmit={correct} aria-label="Correct private insight">
          <Field label="Corrected private insight">
            {(id) => (
              <textarea
                id={id}
                rows={8}
                required
                maxLength={50000}
                value={text}
                onChange={(event) => setText(event.target.value)}
              />
            )}
          </Field>
          <Field label="Corrected private context">
            {(id) => (
              <textarea
                id={id}
                rows={3}
                maxLength={4000}
                value={context}
                onChange={(event) => setContext(event.target.value)}
              />
            )}
          </Field>
          <Field label="Corrected topic">
            {(id) => (
              <input
                id={id}
                maxLength={100}
                value={topic}
                onChange={(event) => setTopic(event.target.value)}
              />
            )}
          </Field>
          <button type="submit" className="button primary" disabled={task.busy}>
            Save correction & require fresh clearance
          </button>
        </form>
      )}
      {deleting && (
        <fieldset className="confirmation">
          <legend>Confirm private insight deletion</legend>
          <p>
            This blocks retrieval and reuse of the insight and its excerpts. Backups and earlier
            external copies may remain under their retention policies; this is not a promise of
            immediate physical erasure.
          </p>
          <button
            type="button"
            className="button danger"
            disabled={task.busy}
            onClick={() =>
              void task.run(
                () => api.deleteInsight(scope, insight.id, { expectedVersion: insight.version }),
                () => onChanged(null),
              )
            }
          >
            Confirm delete private insight
          </button>
          <button
            type="button"
            className="button secondary"
            disabled={task.busy}
            onClick={() => setDeleting(false)}
          >
            Keep insight
          </button>
        </fieldset>
      )}
      <TaskFeedback {...task} />
    </section>
  )
}

export function InternalReference({ scope }: { scope: Scope }) {
  const [question, setQuestion] = useState('')
  const [answer, setAnswer] = useState<InternalAnswerDto | null>(null)
  const query = useTask()
  const download = useTask()
  async function ask() {
    try {
      return await api.internalQuery(scope, { question })
    } catch (error) {
      if (error instanceof ApiError && [401, 403, 404].includes(error.problem.status))
        setAnswer(null)
      throw error
    }
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setAnswer(null)
    void query.run(ask, setAnswer)
  }
  return (
    <section className="panel section-block" aria-labelledby="internal-reference-heading">
      <p className="eyebrow">SEPARATELY AUTHORIZED PRIVATE WORKFLOW</p>
      <h2 id="internal-reference-heading">Prepare with the original thinking.</h2>
      <Notice>
        Internal reference only, for example podcast preparation. These excerpts are not public
        clearance, draft approval, or a handoff. Matching is a deterministic topic-word search, not
        factual verification.
      </Notice>
      <form className="stack" onSubmit={submit}>
        <Field
          label="Private reference question"
          hint="Search the 100 most recent current authorized insights with specific topic words."
        >
          {(id) => (
            <textarea
              id={id}
              required
              maxLength={2000}
              rows={2}
              value={question}
              onChange={(event) => setQuestion(event.target.value)}
            />
          )}
        </Field>
        <button type="submit" className="button secondary" disabled={query.busy}>
          Find authorized internal excerpts
        </button>
        <TaskFeedback {...query} />
      </form>
      {answer && (
        <div className="stack section-block" aria-live="polite">
          <p>{answer.answer}</p>
          {answer.citations.map((citation) => (
            <article className="quote-sheet" key={citation.insightId}>
              <blockquote>{citation.text}</blockquote>
              <p>
                {citation.speaker} · {citation.source}
              </p>
              <p className="meta">Private insight reference: {citation.insightId}</p>
            </article>
          ))}
        </div>
      )}
      <hr className="access-divider" />
      <p className="subtle">
        A private library export contains private text and attribution. Store it securely; never use
        it as publication-ready content.
      </p>
      <button
        type="button"
        className="button secondary"
        disabled={download.busy}
        onClick={() =>
          void download.run(
            () => api.exportInternalLibrary(scope),
            (insights) => {
              downloadTextFile(
                JSON.stringify({ purpose: 'privateInternalReference', insights }, null, 2),
                `private-library-${scope.executiveId}.json`,
                'application/json;charset=utf-8',
              )
              download.setMessage(
                'The server-authorized private library was downloaded by your request. It is not approved publication text.',
              )
            },
          )
        }
      >
        Download private library (internal only)
      </button>
      <TaskFeedback {...download} />
    </section>
  )
}
