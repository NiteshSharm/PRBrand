import { useCallback, useState, type FormEvent } from 'react'
import { api, type ExecutiveDto, type PilotMetricDto, type Scope } from './api'
import { useRemote, useTask } from './hooks'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  PageHeading,
  TaskFeedback,
  formatDate,
} from './ui'

export function OperationsPage({
  executive,
  scope,
  onDraft,
}: {
  executive: ExecutiveDto
  scope: Scope
  onDraft: (id: string) => void
}) {
  if (!executive.capabilities.draft && !executive.capabilities.approve)
    return (
      <Notice>The editorial queue and scorecard require an explicit editorial assignment.</Notice>
    )
  return <AuthorizedOperations executive={executive} scope={scope} onDraft={onDraft} />
}

function AuthorizedOperations({
  executive,
  scope,
  onDraft,
}: {
  executive: ExecutiveDto
  scope: Scope
  onDraft: (id: string) => void
}) {
  const load = useCallback(
    async (signal: AbortSignal) => {
      const [queue, metrics, scorecard, drafts] = await Promise.all([
        api.queue(scope, signal),
        api.metrics(scope, signal),
        api.scorecard(scope, signal),
        api.drafts(scope, signal),
      ])
      return { queue, metrics, scorecard, drafts }
    },
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(`${scope.workspaceId}:${scope.executiveId}:operations`, load)
  const task = useTask()
  const [draftId, setDraftId] = useState('')
  const [minutes, setMinutes] = useState(0)
  function record(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      () => api.activeTime(scope, draftId, minutes),
      () => {
        reload()
        task.setMessage('Active editorial time was recorded separately from elapsed workflow time.')
      },
    )
  }
  return (
    <>
      <PageHeading number="08" title="Know what needs your attention.">
        A scoped editorial queue and a scorecard based on recorded events. Targets are hypotheses;
        unknown observations stay blank.
      </PageHeading>
      <button className="button secondary" onClick={reload}>
        Refresh queue & measurements
      </button>
      {remote.status === 'loading' && (
        <Loading label="Loading the editorial queue and recorded outcomes…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <>
          {remote.data.metrics.synthetic && (
            <Notice tone="warning">
              Synthetic local activity, not pilot or customer evidence.
            </Notice>
          )}
          <section className="panel section-block stack">
            <h2>Editorial queue</h2>
            <p>
              {remote.data.queue.opportunities} opportunities · {remote.data.queue.awaitingReview}{' '}
              awaiting review · {remote.data.queue.approved} approved ·{' '}
              {remote.data.queue.failedJobs} failed or uncertain jobs
            </p>
            {remote.data.queue.items.length === 0 && (
              <Empty title="Nothing currently needs attention">
                Create or match an opportunity, submit a draft, or inspect a processing failure
                here.
              </Empty>
            )}
            <ul className="insight-list">
              {remote.data.queue.items.map((item) => (
                <li key={`${item.kind}:${item.id}`}>
                  <strong>{item.title}</strong>
                  <p>
                    {item.kind} · {item.status} · {formatDate(item.updatedAt)}
                  </p>
                  {item.kind === 'draft' && (
                    <button className="text-button" onClick={() => onDraft(item.id)}>
                      Open current draft
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </section>
          <section className="panel section-block">
            <h2>Recorded workflow measurements</h2>
            <dl className="profile-readonly">
              <dt>Capture events</dt>
              <dd>{remote.data.metrics.captures}</dd>
              <dt>Drafts / approved / changes requested</dt>
              <dd>
                {remote.data.metrics.drafts} / {remote.data.metrics.approved} /{' '}
                {remote.data.metrics.changesRequested}
              </dd>
              <dt>Exports / handoffs</dt>
              <dd>
                {remote.data.metrics.exports} / {remote.data.metrics.handoffs}
              </dd>
              <dt>Median active editorial minutes</dt>
              <dd>{remote.data.metrics.medianActiveMinutes ?? 'Not yet observed'}</dd>
              <dt>Median capture-to-approval elapsed hours</dt>
              <dd>{remote.data.metrics.medianElapsedHours ?? 'Not yet observed'}</dd>
              <dt>Versions per draft</dt>
              <dd>{remote.data.metrics.versionsPerDraft ?? 'Not yet observed'}</dd>
              <dt>Draft acceptance %</dt>
              <dd>{remote.data.metrics.acceptancePercent ?? 'Not yet observed'}</dd>
              <dt>Evidence coverage %</dt>
              <dd>{remote.data.metrics.evidenceCoveragePercent ?? 'Not yet observed'}</dd>
            </dl>
            <p className="subtle">
              Evidence coverage records review decisions, not independent factual truth. Elapsed
              time is not active editorial effort.
            </p>
          </section>
          {executive.capabilities.draft && (
            <section className="panel section-block">
              <h2>Record active editorial effort</h2>
              <form className="stack" onSubmit={record}>
                <Field label="Draft for active time">
                  {(id) => (
                    <select
                      id={id}
                      value={draftId}
                      required
                      onChange={(event) => setDraftId(event.target.value)}
                    >
                      <option value="">Choose an authorized draft…</option>
                      {remote.data.drafts.map((draft) => (
                        <option key={draft.id} value={draft.id}>
                          {draft.title}
                        </option>
                      ))}
                    </select>
                  )}
                </Field>
                <Field label="Active editorial minutes">
                  {(id) => (
                    <input
                      id={id}
                      type="number"
                      min={1}
                      max={1440}
                      required
                      value={minutes || ''}
                      onChange={(event) => setMinutes(event.target.valueAsNumber)}
                    />
                  )}
                </Field>
                <button className="button secondary" disabled={task.busy}>
                  Record active time
                </button>
                <TaskFeedback {...task} />
              </form>
            </section>
          )}
          <section className="section-block stack">
            <h2>Pilot scorecard</h2>
            <Notice>
              Keep targets separate from observed values. Do not enter fabricated customer outcomes;
              leave unknown observations blank.
            </Notice>
            {remote.data.scorecard.map((metric) => (
              <ScorecardMetric
                key={`${metric.key}:${metric.version}`}
                metric={metric}
                scope={scope}
                editable={executive.capabilities.draft}
                reload={reload}
              />
            ))}
          </section>
        </>
      )}
    </>
  )
}

function ScorecardMetric({
  metric,
  scope,
  editable,
  reload,
}: {
  metric: PilotMetricDto
  scope: Scope
  editable: boolean
  reload: () => void
}) {
  const [target, setTarget] = useState(metric.target === null ? '' : String(metric.target))
  const [observed, setObserved] = useState(metric.observed === null ? '' : String(metric.observed))
  const [note, setNote] = useState(metric.note)
  const task = useTask()
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(() => {
      const targetNumber = target === '' ? null : Number(target)
      const observedNumber = observed === '' ? null : Number(observed)
      if (
        (targetNumber !== null && !Number.isFinite(targetNumber)) ||
        (observedNumber !== null && !Number.isFinite(observedNumber))
      )
        throw new Error('Enter finite scorecard values, or leave unknown values blank.')
      return api.updateScorecard(scope, metric.key, {
        expectedVersion: metric.version,
        target: targetNumber,
        observed: observedNumber,
        note,
      })
    }, reload)
  }
  return (
    <article className="panel">
      <h3>{metric.label}</h3>
      <p className="meta">
        {metric.unit} · observation source: {metric.observationSource}
      </p>
      <form className="stack" onSubmit={save}>
        <Field label={`Target: ${metric.label}`}>
          {(id) => (
            <input
              id={id}
              type="number"
              step="any"
              disabled={!editable}
              value={target}
              onChange={(event) => setTarget(event.target.value)}
              placeholder="Not set"
            />
          )}
        </Field>
        <Field label={`Observed: ${metric.label}`}>
          {(id) => (
            <input
              id={id}
              type="number"
              step="any"
              disabled={!editable}
              value={observed}
              onChange={(event) => setObserved(event.target.value)}
              placeholder="Unknown — leave blank"
            />
          )}
        </Field>
        <Field label={`Measurement note: ${metric.label}`}>
          {(id) => (
            <textarea
              id={id}
              maxLength={2000}
              disabled={!editable}
              value={note}
              onChange={(event) => setNote(event.target.value)}
            />
          )}
        </Field>
        {editable && (
          <button className="button secondary" disabled={task.busy}>
            Save scorecard value
          </button>
        )}
        <TaskFeedback {...task} />
      </form>
    </article>
  )
}
