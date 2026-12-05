import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { api, type ExecutiveDto, type OpportunityDto, type Scope, type SourceDto } from './api'
import { useRemote, useTask } from './hooks'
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
} from './ui'

export type OpportunityBrief = Pick<
  OpportunityDto,
  'id' | 'signalId' | 'excerptId' | 'title' | 'connection' | 'stakeholder'
>

export function IntelligencePage({
  executive,
  scope,
  onBrief,
  suggestedSourceUrl = '',
}: {
  executive: ExecutiveDto
  scope: Scope
  onBrief: (brief: OpportunityBrief) => void
  suggestedSourceUrl?: string
}) {
  if (!executive.capabilities.draft && !executive.capabilities.approve)
    return (
      <Notice>
        Monitoring and opportunities require an explicit editorial assignment for this executive.
      </Notice>
    )
  return (
    <AuthorizedIntelligence
      executive={executive}
      scope={scope}
      onBrief={onBrief}
      suggestedSourceUrl={suggestedSourceUrl}
    />
  )
}

function AuthorizedIntelligence({
  executive,
  scope,
  onBrief,
  suggestedSourceUrl,
}: {
  executive: ExecutiveDto
  scope: Scope
  onBrief: (brief: OpportunityBrief) => void
  suggestedSourceUrl: string
}) {
  const load = useCallback(
    async (signal: AbortSignal) => {
      const [sources, opportunities] = await Promise.all([
        api.sources(scope, signal),
        api.opportunities(scope, signal),
      ])
      return { sources, opportunities }
    },
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(
    `${scope.workspaceId}:${scope.executiveId}:intelligence`,
    load,
  )
  const task = useTask()
  useEffect(() => {
    window.addEventListener('focus', reload)
    return () => window.removeEventListener('focus', reload)
  }, [reload])
  return (
    <>
      <PageHeading number="05" title="Find the connection worth making.">
        Curated monitoring and explained editorial opportunities. A match is a reason to
        investigate, not proof of a factual claim.
      </PageHeading>
      <div className="actions">
        <button className="button secondary" onClick={reload}>
          Refresh monitoring & opportunities
        </button>
        {executive.capabilities.draft && (
          <button
            className="button primary"
            disabled={task.busy}
            onClick={() =>
              void task.run(
                () => api.matchOpportunities(scope),
                () => {
                  reload()
                  task.setMessage(
                    'Current eligible material was matched. Review the connection and open questions.',
                  )
                },
              )
            }
          >
            Match signals to cleared thinking
          </button>
        )}
      </div>
      <TaskFeedback {...task} />
      {executive.capabilities.draft && (
        <SourceForm scope={scope} onSaved={reload} suggestedSourceUrl={suggestedSourceUrl} />
      )}
      {remote.status === 'loading' && (
        <Loading label="Loading monitored sources and current eligible opportunities…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <>
          <section className="section-block stack">
            <h2>Curated sources</h2>
            <Notice>
              No URL is fetched merely because it was entered. Only server-approved destinations can
              be enabled or run, with bounded ingestion and retries.
            </Notice>
            {remote.data.sources.length === 0 && (
              <Empty title="No curated sources yet">
                Add a source, confirm its server-approved status, then enable scheduled monitoring
                or run it explicitly.
              </Empty>
            )}
            {remote.data.sources.map((source) => (
              <SourceCard
                key={`${source.id}:${source.version}`}
                source={source}
                scope={scope}
                canEdit={executive.capabilities.draft}
                reload={reload}
              />
            ))}
          </section>
          <section className="section-block stack">
            <h2>Editorial opportunities</h2>
            {remote.data.opportunities.length === 0 && (
              <Empty title="No current eligible matches">
                Ingest a relevant signal and clear a specific executive excerpt, then run matching.
                Private or revoked thinking is never substituted.
              </Empty>
            )}
            {remote.data.opportunities.map((opportunity) => (
              <OpportunityCard
                key={`${opportunity.id}:${opportunity.version}`}
                opportunity={opportunity}
                scope={scope}
                canEdit={executive.capabilities.draft}
                onChanged={reload}
                onBrief={onBrief}
              />
            ))}
          </section>
        </>
      )}
    </>
  )
}

function SourceForm({
  scope,
  onSaved,
  suggestedSourceUrl,
}: {
  scope: Scope
  onSaved: () => void
  suggestedSourceUrl: string
}) {
  const [name, setName] = useState(() => {
    try {
      return suggestedSourceUrl ? new URL(suggestedSourceUrl).hostname : ''
    } catch {
      return ''
    }
  })
  const [url, setUrl] = useState(suggestedSourceUrl)
  const [topics, setTopics] = useState('')
  const [quality, setQuality] = useState(3)
  const [frequency, setFrequency] = useState(60)
  const task = useTask()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      () =>
        api.createSource(scope, {
          name,
          url,
          topics: topics
            .split(',')
            .map((value) => value.trim())
            .filter(Boolean),
          quality,
          frequencyMinutes: frequency,
        }),
      (source) => {
        setName('')
        setUrl('')
        onSaved()
        task.setMessage(
          source.approved
            ? 'Curated source saved disabled. Enable it explicitly to schedule monitoring.'
            : 'Source saved disabled, but its destination is not approved by server configuration.',
        )
      },
    )
  }
  return (
    <details className="panel section-block" open={suggestedSourceUrl ? true : undefined}>
      <summary>Add a curated feed or website</summary>
      <p className="subtle">
        A URL from an interview is a reference, not a saved source. Submit it here, then enable and
        run the approved source explicitly. A webpage becomes one attributed, undated signal for
        review; its text is never treated as executive testimony. Hosted destination approval comes
        from configuration. Local fixtures remain synthetic.
      </p>
      <form className="stack" onSubmit={submit}>
        <Field label="Monitoring source name">
          {(id) => (
            <input
              id={id}
              value={name}
              onChange={(event) => setName(event.target.value)}
              required
              maxLength={200}
            />
          )}
        </Field>
        <Field label="Curated feed or webpage URL">
          {(id) => (
            <input
              id={id}
              type="url"
              value={url}
              onChange={(event) => setUrl(event.target.value)}
              required
              maxLength={4000}
            />
          )}
        </Field>
        <Field label="Source topics (comma-separated)">
          {(id) => (
            <input
              id={id}
              value={topics}
              onChange={(event) => setTopics(event.target.value)}
              maxLength={1000}
            />
          )}
        </Field>
        <Field label="Source quality (1–5)">
          {(id) => (
            <input
              id={id}
              type="number"
              min={1}
              max={5}
              value={quality}
              onChange={(event) => setQuality(event.target.valueAsNumber)}
              required
            />
          )}
        </Field>
        <Field label="Monitoring frequency in minutes">
          {(id) => (
            <input
              id={id}
              type="number"
              min={15}
              max={10080}
              value={frequency}
              onChange={(event) => setFrequency(event.target.valueAsNumber)}
              required
            />
          )}
        </Field>
        <button className="button primary" disabled={task.busy}>
          Save disabled source
        </button>
        <TaskFeedback {...task} />
      </form>
    </details>
  )
}

function SourceCard({
  source,
  scope,
  canEdit,
  reload,
}: {
  source: SourceDto
  scope: Scope
  canEdit: boolean
  reload: () => void
}) {
  const task = useTask()
  const [jobId, setJobId] = useState('')
  const [frequency, setFrequency] = useState(source.frequencyMinutes)
  const [quality, setQuality] = useState(source.quality)
  return (
    <article className="panel stack">
      <div className="section-topline">
        <h3>{source.name}</h3>
        <span className="badge">
          {source.approved ? 'Curated' : 'Not approved'} ·{' '}
          {source.enabled ? 'Scheduled' : 'Disabled'}
        </span>
      </div>
      <SafeSourceLink url={source.url}>{source.url}</SafeSourceLink>
      <p className="meta">
        Last run: {source.lastRunAt ? formatDate(source.lastRunAt) : 'Not yet run'} · Last success:{' '}
        {source.lastSuccessAt ? formatDate(source.lastSuccessAt) : 'None observed'}
      </p>
      {source.lastErrorCode && (
        <Notice tone="warning">
          Ingestion requires attention: {source.lastErrorCode}. Refresh job status before retrying.
        </Notice>
      )}
      {canEdit && (
        <>
          <Field label={`Frequency for ${source.name}`}>
            {(id) => (
              <input
                id={id}
                type="number"
                min={15}
                max={10080}
                value={frequency}
                onChange={(event) => setFrequency(event.target.valueAsNumber)}
              />
            )}
          </Field>
          <Field label={`Quality for ${source.name}`}>
            {(id) => (
              <input
                id={id}
                type="number"
                min={1}
                max={5}
                value={quality}
                onChange={(event) => setQuality(event.target.valueAsNumber)}
              />
            )}
          </Field>
          <div className="actions">
            <button
              className="button secondary"
              disabled={task.busy || !source.approved}
              onClick={() =>
                void task.run(
                  () =>
                    api.updateSource(scope, source.id, {
                      expectedVersion: source.version,
                      name: source.name,
                      topics: source.topics,
                      quality,
                      frequencyMinutes: frequency,
                      enabled: !source.enabled,
                    }),
                  reload,
                )
              }
            >
              {source.enabled ? 'Disable schedule' : 'Enable schedule'}
            </button>
            <button
              className="button secondary"
              disabled={task.busy || !source.approved}
              onClick={() =>
                void task.run(
                  () => api.runSource(scope, source.id, source.version, crypto.randomUUID()),
                  (job) => {
                    setJobId(job.id)
                    task.setMessage(
                      `Ingestion job ${job.status}. The separate worker must process it; signals are not yet confirmed.`,
                    )
                  },
                )
              }
            >
              Run curated source now
            </button>
          </div>
        </>
      )}
      {jobId && (
        <p className="meta">
          Ingestion job: {jobId}. Use the editorial queue or refresh this source for its recorded
          outcome.
        </p>
      )}
      <TaskFeedback {...task} />
    </article>
  )
}

function OpportunityCard({
  opportunity,
  scope,
  canEdit,
  onChanged,
  onBrief,
}: {
  opportunity: OpportunityDto
  scope: Scope
  canEdit: boolean
  onChanged: () => void
  onBrief: (brief: OpportunityBrief) => void
}) {
  const task = useTask()
  const [deferredUntil, setDeferredUntil] = useState('')
  function action(value: 'accept' | 'dismiss' | 'defer') {
    if (value === 'defer' && !deferredUntil) {
      task.setError(new Error('Choose a future deferral date and time.'))
      return
    }
    void task.run(
      () =>
        api.opportunityAction(scope, opportunity.id, {
          expectedVersion: opportunity.version,
          action: value,
          deferredUntil: value === 'defer' ? new Date(deferredUntil).toISOString() : null,
        }),
      () => onChanged(),
    )
  }
  return (
    <article className="quote-sheet stack">
      <div className="section-topline">
        <h3>{opportunity.title}</h3>
        <span className="badge">{opportunity.status}</span>
      </div>
      <p>{opportunity.connection}</p>
      <p>
        <strong>Intended stakeholder:</strong> {opportunity.stakeholder}
      </p>
      <ul>
        {opportunity.verificationQuestions.map((question) => (
          <li key={question}>{question}</li>
        ))}
      </ul>
      {canEdit && (
        <>
          <div className="actions">
            <button
              className="button primary"
              disabled={task.busy}
              onClick={() => action('accept')}
            >
              Accept angle
            </button>
            <button
              className="button secondary"
              disabled={task.busy}
              onClick={() => action('dismiss')}
            >
              Dismiss angle
            </button>
            {opportunity.status === 'accepted' && (
              <button className="button secondary" onClick={() => onBrief(opportunity)}>
                Prepare a draft from this angle
              </button>
            )}
          </div>
          <Field label={`Defer opportunity ${opportunity.id} until`}>
            {(id) => (
              <input
                id={id}
                type="datetime-local"
                value={deferredUntil}
                onChange={(event) => setDeferredUntil(event.target.value)}
              />
            )}
          </Field>
          <button className="button secondary" disabled={task.busy} onClick={() => action('defer')}>
            Defer angle
          </button>
        </>
      )}
      <TaskFeedback {...task} />
    </article>
  )
}
