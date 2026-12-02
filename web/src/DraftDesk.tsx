import { useCallback, useState, type FormEvent } from 'react'
import {
  api,
  type ContentFormat,
  type ExecutiveDto,
  type Scope,
  type ProviderDto,
  type JobDto,
} from './api'
import type { OpportunityBrief } from './Intelligence'
import { GenerationProgress, InternalMemoForm } from './AsyncDrafting'
import { DraftDetail } from './DraftDetail'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  PageHeading,
  StateBadge,
  TaskFeedback,
  formatDate,
  formatLabels,
} from './ui'

export function DraftDesk(props: {
  executive: ExecutiveDto
  scope: Scope
  view: 'editor' | 'review'
  draftId: string | null
  onOpen: (id: string) => void
  providers?: ProviderDto[]
  brief?: OpportunityBrief | null
}) {
  if (!props.executive.capabilities.draft && !props.executive.capabilities.approve) {
    return (
      <>
        <PageHeading number="04" title="The editorial desk">
          Editorial permissions are assigned per executive.
        </PageHeading>
        <Empty title="No editorial assignment">
          Workspace administration is not draft or approval authority. Ask for an explicit
          assignment.
        </Empty>
      </>
    )
  }
  return <AuthorizedDraftDesk {...props} />
}

function AuthorizedDraftDesk({
  executive,
  scope,
  view,
  draftId,
  onOpen,
  providers,
  brief,
}: {
  executive: ExecutiveDto
  scope: Scope
  view: 'editor' | 'review'
  draftId: string | null
  onOpen: (id: string) => void
  providers?: ProviderDto[]
  brief?: OpportunityBrief | null
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.drafts(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(scope.executiveId, load)
  const [creating, setCreating] = useState(
    !draftId && view === 'editor' && executive.capabilities.draft,
  )
  const [retainedId, setRetainedId] = useState(draftId)
  const [internalMemo, setInternalMemo] = useState(false)
  const selectedId =
    draftId ?? retainedId ?? (remote.status === 'ready' ? remote.data[0]?.id : null)
  return (
    <>
      <PageHeading
        number={view === 'review' ? '05' : '04'}
        title={view === 'review' ? 'Confidence before it leaves.' : 'Make a point. Back it up.'}
      >
        {view === 'review'
          ? 'Review the exact saved version, the claims it makes, and the evidence behind them. Approval is specific—not a blanket permission.'
          : 'Turn a cleared perspective and an industry signal into a considered draft. Keep every factual claim accountable.'}
      </PageHeading>
      <div className="desk-layout">
        <aside className="draft-index" aria-label="Draft collection">
          <div className="section-heading">
            <h2>{view === 'review' ? 'Review desk' : 'Your drafts'}</h2>
            <button type="button" className="text-button" onClick={reload}>
              Refresh
            </button>
          </div>
          {executive.capabilities.draft && view === 'editor' && (
            <button
              className="button primary new-draft"
              type="button"
              aria-pressed={creating}
              onClick={() => {
                setInternalMemo(false)
                setCreating(true)
              }}
            >
              + New evidence-grounded draft
            </button>
          )}
          {executive.capabilities.draft &&
            executive.capabilities.readPrivate &&
            view === 'editor' && (
              <button
                type="button"
                className="button secondary"
                onClick={() => {
                  setInternalMemo(true)
                  setCreating(false)
                }}
              >
                + New private internal memo
              </button>
            )}
          {remote.status === 'loading' && <Loading label="Loading draft collection…" />}
          {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
          {remote.status === 'ready' &&
            (remote.data.length === 0 ? (
              <Empty title="A clean writing desk">
                {view === 'editor'
                  ? 'Start with an angle and selected, eligible evidence.'
                  : 'No drafts have been returned for this executive.'}
              </Empty>
            ) : (
              <ul>
                {remote.data.map((draft) => (
                  <li key={draft.id}>
                    <button
                      type="button"
                      className="draft-index-item"
                      aria-pressed={!creating && selectedId === draft.id}
                      onClick={() => {
                        setCreating(false)
                        setInternalMemo(false)
                        onOpen(draft.id)
                      }}
                    >
                      <span className="section-topline">
                        <span className="meta">{formatLabels[draft.format]}</span>
                        <StateBadge state={draft.state} />
                      </span>
                      <strong>{draft.title}</strong>
                      <span className="meta">
                        v{draft.currentVersionNumber} · {formatDate(draft.updatedAt)}
                      </span>
                      {draft.hadExternalTransfer && (
                        <span className="meta">Earlier approved export recorded</span>
                      )}
                    </button>
                  </li>
                ))}
              </ul>
            ))}
        </aside>
        <div className="desk-document">
          {internalMemo ? (
            <InternalMemoForm
              scope={scope}
              onCreated={(id) => {
                setInternalMemo(false)
                onOpen(id)
                reload()
              }}
            />
          ) : creating && executive.capabilities.draft ? (
            <CreateDraft
              scope={scope}
              executive={executive}
              providers={providers}
              brief={brief}
              onCreated={(id) => {
                setCreating(false)
                onOpen(id)
                reload()
              }}
            />
          ) : selectedId ? (
            <DraftDetail
              key={selectedId}
              scope={scope}
              id={selectedId}
              capabilities={executive.capabilities}
              view={view}
              onChanged={() => {
                setRetainedId(selectedId)
                reload()
              }}
            />
          ) : (
            <Empty title="Choose a draft to begin">
              {view === 'review'
                ? 'Open a draft from the review desk to inspect its exact version and evidence.'
                : 'Create a new brief or choose a saved draft.'}
            </Empty>
          )}
        </div>
      </div>
    </>
  )
}

function CreateDraft({
  scope,
  executive,
  onCreated,
  providers,
  brief,
}: {
  scope: Scope
  executive: ExecutiveDto
  onCreated: (id: string) => void
  providers?: ProviderDto[] | undefined
  brief?: OpportunityBrief | null | undefined
}) {
  const load = useCallback(
    async (signal: AbortSignal) => {
      const [excerpts, signals] = await Promise.all([
        api.eligibleExcerpts(scope, signal),
        api.signals(scope, signal),
      ])
      return { excerpts, signals }
    },
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(`${scope.executiveId}:brief`, load)
  const [title, setTitle] = useState(brief?.title ?? '')
  const [format, setFormat] = useState<ContentFormat>('linkedin')
  const [audience, setAudience] = useState(brief?.stakeholder ?? executive.audience)
  const [tone, setTone] = useState('Clear, thoughtful, and direct')
  const [angle, setAngle] = useState(brief?.connection ?? '')
  const [excerptIds, setExcerptIds] = useState<string[]>(brief ? [brief.excerptId] : [])
  const [signalIds, setSignalIds] = useState<string[]>(brief ? [brief.signalId] : [])
  const [durable, setDurable] = useState(
    providers?.some((provider) => provider.name === 'drafting' && /azure/i.test(provider.mode)) ??
      false,
  )
  const [job, setJob] = useState<JobDto | null>(null)
  const [generationKey] = useState(() => crypto.randomUUID())
  const task = useTask()
  useUnsavedWarning(!!title || !!angle)
  function toggle(id: string, checked: boolean, type: 'excerpt' | 'signal') {
    const update = (current: string[]) =>
      checked ? [...current, id] : current.filter((value) => value !== id)
    if (type === 'excerpt') setExcerptIds(update)
    else setSignalIds(update)
  }
  function chooseFormat(value: string) {
    if (value === 'linkedin' || value === 'x' || value === 'newsletter') setFormat(value)
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      async () => {
        if (excerptIds.length + signalIds.length === 0)
          throw new Error('Select at least one currently cleared excerpt or supporting signal.')
        if (format === 'internalMemo')
          throw new Error(
            'Internal memos require a separate authorized private workflow and cannot be generated here.',
          )
        const request = {
          title,
          format,
          audience,
          tone,
          angle,
          excerptIds,
          signalIds,
        }
        if (durable) return { job: await api.generationJob(scope, request, generationKey) }
        return { draft: await api.createDraft(scope, request) }
      },
      (result) => {
        if ('job' in result) setJob(result.job)
        else onCreated(result.draft.id)
      },
    )
  }
  if (job) return <GenerationProgress scope={scope} initial={job} onComplete={onCreated} />
  return (
    <section className="paper compose-brief">
      <div className="paper-heading">
        <p className="eyebrow">A NEW EDITORIAL BRIEF</p>
        <h2>What is worth saying?</h2>
        <p className="subtle">
          The public drafting request includes only this brief and the evidence IDs you select. No
          parent insight or private intake is submitted.
        </p>
      </div>
      {remote.status === 'loading' && (
        <Loading label="Loading currently eligible drafting material…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <form className="stack" onSubmit={submit} aria-label="Generate evidence-grounded draft">
          <label className="check-label">
            <input
              type="checkbox"
              checked={durable}
              onChange={(event) => setDurable(event.target.checked)}
            />
            Use the configured background drafting provider (requires the separate worker)
          </label>
          <Field label="Draft title">
            {(id) => (
              <input
                id={id}
                value={title}
                onChange={(event) => setTitle(event.target.value)}
                required
              />
            )}
          </Field>
          <div className="form-grid">
            <Field label="Content format">
              {(id) => (
                <select
                  id={id}
                  value={format}
                  onChange={(event) => chooseFormat(event.target.value)}
                >
                  <option value="linkedin">LinkedIn</option>
                  <option value="x">X</option>
                  <option value="newsletter">Newsletter</option>
                  <option value="internalMemo" disabled>
                    Internal memo — separate private workflow, unavailable here
                  </option>
                </select>
              )}
            </Field>
            <Field label="Tone">
              {(id) => (
                <input
                  id={id}
                  value={tone}
                  onChange={(event) => setTone(event.target.value)}
                  required
                />
              )}
            </Field>
          </div>
          <Field label="Intended audience">
            {(id) => (
              <input
                id={id}
                value={audience}
                onChange={(event) => setAudience(event.target.value)}
                required
              />
            )}
          </Field>
          <Field
            label="Editorial angle"
            hint="What useful point should this piece make? Do not paste private transcripts or uncleared excerpts here."
          >
            {(id) => (
              <textarea
                id={id}
                rows={3}
                value={angle}
                onChange={(event) => setAngle(event.target.value)}
                required
              />
            )}
          </Field>
          <fieldset className="evidence-picker">
            <legend>Cleared executive excerpts</legend>
            <p className="field-hint">
              Opinions and anecdotes are attributed perspectives, not independently established
              external facts.
            </p>
            {remote.data.excerpts.length === 0 && (
              <p className="subtle">
                No currently cleared excerpts. Ask the executive for a precise clearance.
              </p>
            )}
            {remote.data.excerpts.map((excerpt) => (
              <label className="evidence-choice" key={excerpt.id}>
                <input
                  type="checkbox"
                  checked={excerptIds.includes(excerpt.id)}
                  onChange={(event) => toggle(excerpt.id, event.target.checked, 'excerpt')}
                />
                <span>
                  <strong>
                    {excerpt.speaker} · {excerpt.topic}
                  </strong>
                  <span className="quote-text">{excerpt.text}</span>
                  <small>
                    {excerpt.publicContext} · revision {excerpt.revision}
                  </small>
                </span>
              </label>
            ))}
          </fieldset>
          <fieldset className="evidence-picker">
            <legend>Industry signals & source passages</legend>
            <p className="field-hint">
              External factual claims still need a human support decision and rationale.
            </p>
            {remote.data.signals.length === 0 && (
              <p className="subtle">No manual signals have been added.</p>
            )}
            {remote.data.signals.map((signal) => (
              <label className="evidence-choice" key={signal.id}>
                <input
                  type="checkbox"
                  checked={signalIds.includes(signal.id)}
                  onChange={(event) => toggle(signal.id, event.target.checked, 'signal')}
                />
                <span>
                  <strong>{signal.title}</strong>
                  <span className="quote-text">{signal.supportingPassage}</span>
                  <small>
                    {signal.publisher} · {formatDate(signal.publishedAt)}
                  </small>
                </span>
              </label>
            ))}
          </fieldset>
          <Notice>
            <strong>Internal is a different workflow.</strong>
            <p>
              Internal memos need separate private retrieval and authorization. They are unavailable
              in this public drafting and export journey. Buffer is not required or connected here.
            </p>
          </Notice>
          <div className="form-footer">
            <span className="meta">
              {excerptIds.length + signalIds.length} evidence item(s) selected
            </span>
            <button
              type="submit"
              className="button primary"
              disabled={task.busy || remote.data.excerpts.length + remote.data.signals.length === 0}
            >
              {task.busy ? 'Generating with the server…' : 'Generate evidence-grounded draft'}
            </button>
          </div>
          <TaskFeedback {...task} />
        </form>
      )}
    </section>
  )
}
