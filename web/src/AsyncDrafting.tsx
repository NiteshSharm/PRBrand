import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { api, type JobDto, type Scope } from './api'
import { isProcessing, jobPhase } from './capture-state'
import { useRemote, useTask } from './hooks'
import { Empty, ErrorNotice, Field, Loading, Notice, TaskFeedback } from './ui'

export function GenerationProgress({
  scope,
  initial,
  onComplete,
}: {
  scope: Scope
  initial: JobDto
  onComplete: (draftId: string) => void
}) {
  const [job, setJob] = useState(initial)
  const [polls, setPolls] = useState(0)
  const task = useTask()
  const complete = useRef(onComplete)
  complete.current = onComplete
  const delivered = useRef(false)
  const pending = isProcessing(jobPhase(job))
  const refresh = useCallback(
    async (signal?: AbortSignal) => {
      const current = await api.job(scope, initial.id, signal)
      if (!signal?.aborted) setJob(current)
    },
    [scope.workspaceId, scope.executiveId, initial.id],
  )
  useEffect(() => {
    if (!pending || polls >= 120 || document.visibilityState === 'hidden') return
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      void refresh(controller.signal).then(
        () => setPolls((value) => value + 1),
        (error) => {
          if (!controller.signal.aborted) {
            task.setError(error)
            setPolls(120)
          }
        },
      )
    }, 1000)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [pending, polls, refresh])
  useEffect(() => {
    if (job.status !== 'succeeded' || delivered.current) return
    delivered.current = true
    void task.run(
      () => api.draft(scope, job.resourceId),
      (draft) => complete.current(draft.id),
    )
  }, [job.status, job.resourceId, scope.workspaceId, scope.executiveId])
  return (
    <section className="panel stack" aria-label="Generation processing status">
      <h3>Server generation job: {jobPhase(job)}</h3>
      <p className="meta">
        {job.provider} · attempt {job.attempts}/{job.maxAttempts} · {job.id}
      </p>
      <p>
        Generation is durable in SQL. The separate worker processes it; no draft or approval is
        assumed before its result is confirmed.
      </p>
      {job.errorCode && (
        <Notice tone="warning">Processing requires attention: {job.errorCode}.</Notice>
      )}
      {job.status === 'needsReconciliation' && (
        <Notice tone="warning">
          The provider outcome is uncertain. Automatic resend is blocked; reconcile the earlier
          attempt before retrying.
        </Notice>
      )}
      {pending && polls >= 120 && (
        <Notice>
          Automatic polling has stopped. Refresh manually; the durable server job has not been
          cancelled or duplicated.
        </Notice>
      )}
      <button
        className="button secondary"
        disabled={task.busy}
        onClick={() => void task.run(() => refresh())}
      >
        Refresh generation status
      </button>
      {job.status === 'failed' && job.nextAttemptAt && job.attempts < job.maxAttempts && (
        <button
          className="button secondary"
          disabled={task.busy}
          onClick={() =>
            void task.run(
              () =>
                api.retryJob(scope, job.id, { expectedVersion: job.version }, crypto.randomUUID()),
              (current) => {
                setJob(current)
                setPolls(0)
              },
            )
          }
        >
          Retry recoverable generation now
        </button>
      )}
      <TaskFeedback {...task} />
    </section>
  )
}

export function InternalMemoForm({
  scope,
  onCreated,
}: {
  scope: Scope
  onCreated: (id: string) => void
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.insights(scope, '', signal),
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(
    `${scope.workspaceId}:${scope.executiveId}:memo-inputs`,
    load,
  )
  const [title, setTitle] = useState('')
  const [audience, setAudience] = useState('Internal team')
  const [tone, setTone] = useState('Clear and factual')
  const [angle, setAngle] = useState('')
  const [selected, setSelected] = useState<string[]>([])
  const [job, setJob] = useState<JobDto | null>(null)
  const intent = useRef<{ fingerprint: string; key: string } | null>(null)
  const task = useTask()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const body = {
      title,
      audience,
      tone,
      angle,
      insightIds: selected,
      excerptIds: [],
      signalIds: [],
    }
    const fingerprint = JSON.stringify(body)
    if (!intent.current || intent.current.fingerprint !== fingerprint)
      intent.current = { fingerprint, key: crypto.randomUUID() }
    const key = intent.current.key
    void task.run(() => api.internalGenerationJob(scope, body, key), setJob)
  }
  if (job) return <GenerationProgress scope={scope} initial={job} onComplete={onCreated} />
  return (
    <section className="paper stack">
      <h2>Prepare a private internal memo.</h2>
      <Notice tone="warning">
        This separately authorized workflow can use private insights. The result is never eligible
        for public export, Buffer handoff, or automatic clearance.
      </Notice>
      {remote.status === 'loading' && (
        <Loading label="Retrieving authorized private insights for this memo…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <form className="stack" onSubmit={submit}>
          <Field label="Internal memo title">
            {(id) => (
              <input
                id={id}
                required
                maxLength={300}
                value={title}
                onChange={(event) => setTitle(event.target.value)}
              />
            )}
          </Field>
          <Field label="Internal memo audience">
            {(id) => (
              <input
                id={id}
                maxLength={1000}
                value={audience}
                onChange={(event) => setAudience(event.target.value)}
              />
            )}
          </Field>
          <Field label="Internal memo tone">
            {(id) => (
              <input
                id={id}
                maxLength={300}
                value={tone}
                onChange={(event) => setTone(event.target.value)}
              />
            )}
          </Field>
          <Field label="Internal memo purpose">
            {(id) => (
              <textarea
                id={id}
                maxLength={2000}
                value={angle}
                onChange={(event) => setAngle(event.target.value)}
              />
            )}
          </Field>
          {remote.data.length === 0 && (
            <Empty title="No authorized private insights">
              Capture and review an insight first, or obtain an explicit private-reference grant.
            </Empty>
          )}
          {remote.data.map((insight) => (
            <label className="evidence-choice" key={insight.id}>
              <input
                type="checkbox"
                checked={selected.includes(insight.id)}
                onChange={(event) =>
                  setSelected((current) =>
                    event.target.checked
                      ? [...current, insight.id]
                      : current.filter((id) => id !== insight.id),
                  )
                }
              />
              <span>
                <strong>{insight.topic || 'Private insight'}</strong>
                <br />
                {insight.text.slice(0, 300)}
              </span>
            </label>
          ))}
          <button className="button primary" disabled={task.busy || selected.length === 0}>
            Queue private internal memo
          </button>
          <TaskFeedback {...task} />
        </form>
      )}
    </section>
  )
}
