import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import {
  api,
  type ChiefCandidateDto,
  type ChiefAvailabilitySelectionDto,
  type ChiefConversationDto,
  type ChiefPlanningPassageDto,
  type ChiefDecisionDto,
  type ChiefDecisionSuggestionDto,
  type ChiefProposalDto,
  type ChiefProjectDto,
  type ChiefTodayDto,
  type WorkspaceDto,
} from './api'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import { Empty, ErrorNotice, Field, Loading, Notice, TaskFeedback } from './ui'
import { VoiceRecorder } from './VoiceRecorder'
import { ChiefSources } from './ChiefSources'
import { ChiefGoogleDrive } from './ChiefGoogleDrive'
import { ChiefGoogleContext } from './ChiefGoogleContext'
import { ChiefProjectPassages } from './ChiefProjectPassages'
import { ChiefProjectWebsites } from './ChiefProjectWebsites'
import { ChiefWebsiteWatches } from './ChiefWebsiteWatches'
import { ChiefResearch } from './ChiefResearch'
import { ChiefDiscovery } from './ChiefDiscovery'
import { ChiefProjectFundingReadiness } from './ChiefFundingChecklist'
import { ChiefSiteScout } from './ChiefSiteScout'
import { ChiefDelegation } from './ChiefDelegation'

const newKey = () => crypto.randomUUID()

type TodayResearch = ChiefTodayDto['researchRuns'][number]
type TodayScout = ChiefTodayDto['scoutRuns'][number]
type TodayDiscovery = ChiefTodayDto['discoveryRuns'][number]
type TodayGroup = 'Needs you' | 'Working' | 'Ready'

type ProjectActivity = {
  group: TodayGroup
  status: string
  label: string
  next: string
  priority: number
}

function researchLabel(run: TodayResearch | undefined) {
  if (!run) return 'Researcher not started'
  if (run.status === 'invalidated') return 'Research source access changed'
  if (run.status === 'cancelled') return 'Research cancelled'
  if (run.status === 'failed') return 'Research failed; review in project'
  if (run.status === 'queued') return 'Research queued'
  if (run.status === 'running') return 'Research running'
  if (run.status === 'partial') return 'Partial research result; review needed'
  if (run.status === 'completed' && run.reviewStatus === 'accepted')
    return 'Research result accepted'
  if (run.status === 'completed') return 'Research result ready for review'
  return 'Research status unavailable'
}

function ResearchSnapshot({ run }: { run: TodayResearch | undefined }) {
  if (!run) return null
  const hasResult =
    (run.status === 'completed' || run.status === 'partial') && run.reviewStatus !== 'dismissed'
  return (
    <div className="chief-research-snapshot">
      <strong>{researchLabel(run)}</strong>
      {hasResult && run.answerPreview && <p>{run.answerPreview}</p>}
      {hasResult && (
        <small>
          Researcher result · {run.reviewStatus === 'accepted' ? 'reviewed' : 'needs review'} ·{' '}
          {new Date(run.updatedAt).toLocaleDateString()}
        </small>
      )}
    </div>
  )
}

function ScoutSnapshot({ run }: { run: TodayScout | undefined }) {
  if (!run || run.status === 'invalidated' || run.status === 'cancelled') return null
  return (
    <p className="chief-scout-snapshot">
      Website scout{run.targetName ? ` · ${run.targetName}` : ''} · {run.pagesFetched} page
      {run.pagesFetched === 1 ? '' : 's'} read
      {run.pagesToReview > 0 ? ` · ${run.pagesToReview} to review` : ''}
      {run.pagesAccepted > 0 ? ` · ${run.pagesAccepted} reviewed` : ''} ·{' '}
      {new Date(run.updatedAt).toLocaleDateString()}
    </p>
  )
}

function projectActivity(
  project: ChiefProjectDto,
  run: TodayResearch | undefined,
  accountId?: string,
  scout?: TodayScout,
  discovery?: TodayDiscovery,
): ProjectActivity {
  if (project.status === 'sourceRevoked')
    return {
      group: 'Needs you',
      label: 'Review access',
      status: 'Source access changed',
      next: 'Review changed access before continuing.',
      priority: 0,
    }
  if (discovery?.status === 'queued' || discovery?.status === 'running')
    return {
      group: 'Working',
      label: 'View Researcher',
      status: discovery.status === 'queued' ? 'Research queued' : 'Researching options',
      next: 'Researcher is looking for options and their sources.',
      priority: 2,
    }
  if (
    discovery?.status === 'completed' &&
    discovery.optionsFound > 0 &&
    (!scout || scout.status === 'cancelled')
  )
    return {
      group: 'Needs you',
      label: 'Review research options',
      status: `${discovery.optionsFound} research option${discovery.optionsFound === 1 ? '' : 's'} found`,
      next: 'Choose an option to investigate.',
      priority: 1,
    }
  if (discovery?.status === 'failed' || discovery?.status === 'invalidated')
    return {
      group: 'Needs you',
      label: 'Check Researcher',
      status: 'Research needs attention',
      next: 'Open the project to see what happened.',
      priority: 1,
    }
  if (project.decision?.status === 'open' && !discovery)
    return {
      group: 'Needs you',
      label: 'Make decision',
      status: 'Decision open',
      next: project.decision.question,
      priority: 0,
    }
  const mine = accountId
    ? project.assignments.find((item) => item.ownerAccountId === accountId)
    : undefined
  if (mine?.status === 'offered')
    return {
      group: 'Needs you',
      label: 'Review assignment',
      status: 'Human assignment offered',
      next: 'Accept or decline the assignment.',
      priority: 0,
    }
  if (mine?.status === 'changesRequested')
    return {
      group: 'Needs you',
      label: 'Review feedback',
      status: 'Changes requested',
      next: 'Update your submitted result.',
      priority: 0,
    }
  if ((run?.status === 'completed' || run?.status === 'partial') && run.reviewStatus === 'pending')
    return {
      group: 'Needs you',
      label: 'Review result',
      status: researchLabel(run),
      next: 'Check the cited result and decide what follows.',
      priority: 1,
    }
  if (scout?.status === 'invalidated' || scout?.status === 'failed')
    return {
      group: 'Needs you',
      label: 'Resolve site scout',
      status: 'Website scout needs attention',
      next: 'Review the failed or changed website source.',
      priority: 1,
    }
  if (
    (scout?.status === 'awaitingReview' || scout?.status === 'partial') &&
    scout.pagesToReview > 0
  )
    return {
      group: 'Needs you',
      label: 'Review website pages',
      status: 'Website pages ready for review',
      next: `${scout.pagesToReview} page${scout.pagesToReview === 1 ? '' : 's'} need your review.`,
      priority: 1,
    }
  if (run?.status === 'invalidated' || run?.status === 'failed')
    return {
      group: 'Needs you',
      label: 'Resolve research',
      status: researchLabel(run),
      next: 'Review the failure and choose a current source or retry.',
      priority: 1,
    }
  if (project.canManage && project.assignments.some((item) => item.status === 'submitted'))
    return {
      group: 'Needs you',
      label: 'Review human work',
      status: 'Human result submitted',
      next: 'Review the submitted result.',
      priority: 1,
    }
  if (mine?.status === 'submitted')
    return {
      group: 'Working',
      label: 'View assignment',
      status: 'Human result awaiting review',
      next: 'Your result has been submitted for review.',
      priority: 2,
    }
  if (mine?.status === 'planned')
    return {
      group: 'Needs you',
      label: 'Start assignment',
      status: 'Human assignment planned',
      next: 'Start your first action when ready.',
      priority: 1,
    }
  if (run?.status === 'queued' || run?.status === 'running')
    return {
      group: 'Working',
      label: 'Check progress',
      status: researchLabel(run),
      next: 'The Researcher has not returned a result yet.',
      priority: 2,
    }
  if (scout?.status === 'queued' || scout?.status === 'fetching')
    return {
      group: 'Working',
      label: 'Check site scout',
      status: scout.status === 'queued' ? 'Website scout queued' : 'Reading website pages',
      next: 'The site scout has not finished reading pages yet.',
      priority: 2,
    }
  if (mine?.status === 'inProgress')
    return {
      group: 'Working',
      label: 'Continue assignment',
      status: 'Your human assignment is in progress',
      next: 'Continue the assignment or record a result.',
      priority: 2,
    }
  if (project.assignments.some((item) => item.status === 'inProgress'))
    return {
      group: 'Working',
      label: 'Open human task',
      status: 'Human work in progress',
      next: 'Check the project for its next update.',
      priority: 2,
    }
  if ((run?.status === 'completed' || run?.status === 'partial') && run.reviewStatus === 'accepted')
    return {
      group: 'Ready',
      label: 'View reviewed result',
      status: 'Research result reviewed',
      next: 'Choose the next action from this result.',
      priority: 3,
    }
  if (
    scout &&
    scout.pagesAccepted > 0 &&
    (scout.status === 'awaitingReview' || scout.status === 'partial')
  )
    return {
      group: 'Ready',
      label: 'View site findings',
      status: 'Website findings reviewed',
      next: 'Inspect the sourced routes and choose what to research next.',
      priority: 3,
    }
  if (project.assignments.some((item) => item.status === 'completed'))
    return {
      group: 'Ready',
      label: 'Review human result',
      status: 'Human assignment completed',
      next: 'Choose what follows from the recorded result.',
      priority: 3,
    }
  if (run?.status === 'cancelled')
    return {
      group: 'Ready',
      label: 'Restart research',
      status: 'Research cancelled',
      next: 'Start a new bounded research run when ready.',
      priority: 4,
    }
  if (scout?.status === 'cancelled')
    return {
      group: 'Ready',
      label: 'Restart site scout',
      status: 'Website scout stopped',
      next: 'Choose a site to research when ready.',
      priority: 4,
    }
  if (
    scout &&
    (scout.status === 'awaitingReview' || scout.status === 'partial') &&
    scout.pagesToReview === 0 &&
    scout.pagesAccepted === 0
  )
    return {
      group: 'Ready',
      label: 'Scout another site',
      status: 'No reviewed site findings',
      next: 'Choose a different site or review the project sources.',
      priority: 4,
    }
  return {
    group: 'Ready',
    label: project.canExecute ? 'Start research' : 'Open project',
    status: 'Ready to start',
    next: project.canExecute
      ? 'Choose a source and start the first research task.'
      : 'Open the project to see its next action.',
    priority: 4,
  }
}

function referencedWebsites(turns: ChiefConversationDto['turns']) {
  return Array.from(
    new Set(
      turns
        .filter((turn) => turn.role === 'user')
        .flatMap((turn) => turn.text.match(/https:\/\/[^\s<>"']+/g) ?? [])
        .map((url) => url.replace(/[),.;!?]+$/, ''))
        .filter((url) => url.length <= 2000),
    ),
  ).slice(0, 10)
}

function localDateTime(value?: string | null) {
  if (!value) return ''
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return ''
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}

function newDecisionOption() {
  return { id: `opt-${newKey().replaceAll('-', '').slice(0, 20)}`, label: '' }
}

function activeProposal(conversation: ChiefConversationDto) {
  return conversation.status === 'proposed' || conversation.status === 'committed'
    ? conversation.proposal
    : null
}

function ChiefReferenceGuide({ goal }: { goal: string }) {
  const fundraising =
    /fundrais|investor|investment|funding|raise (money|capital)|\bcapital\b/i.test(goal)
  return (
    <aside className="chief-reference-guide" aria-label="Helpful references">
      <strong>Add what you already have</strong>
      <ul>
        {fundraising ? (
          <>
            <li>Pitch deck or project brief</li>
            <li>Detailed project report (DPR) or feasibility study</li>
          </>
        ) : (
          <>
            <li>A project brief, research paper, or thesis</li>
          </>
        )}
      </ul>
      <small>Optional. You can add files and context after saving your goal.</small>
    </aside>
  )
}

function ChiefVoiceInput({
  conversationId,
  onTranscript,
  purpose,
}: {
  conversationId?: string
  onTranscript: (text: string) => void
  purpose: 'goal' | 'answer'
}) {
  const [expanded, setExpanded] = useState(false)
  const [file, setFile] = useState<File | null>(null)
  const [consent, setConsent] = useState(false)
  const [locale, setLocale] = useState(() => navigator.language || 'en-US')
  const task = useTask()
  return (
    <section className="chief-voice" aria-label={`Speak your ${purpose}`}>
      <button
        type="button"
        className="button secondary chief-speak-button"
        aria-expanded={expanded}
        aria-controls={`chief-voice-${purpose}`}
        onClick={() => setExpanded((current) => !current)}
      >
        <span aria-hidden="true">🎙</span> <span>Speak instead of typing</span>
      </button>
      {expanded && (
        <div id={`chief-voice-${purpose}`} className="chief-voice-panel stack">
          <VoiceRecorder onRecorded={setFile} disabled={task.busy} />
          <p className="subtle">Use the recorded audio option below if you already have a file.</p>
          <Field label="Or choose a recorded audio file">
            {(id) => (
              <input
                id={id}
                type="file"
                accept="audio/wav,audio/webm,audio/ogg,audio/mpeg,audio/mp4,audio/flac"
                onChange={(event) => setFile(event.target.files?.[0] ?? null)}
              />
            )}
          </Field>
          <Field
            label="Speech locale"
            hint="Use the language of your recording, for example en-US or hi-IN."
          >
            {(id) => (
              <input
                id={id}
                value={locale}
                onChange={(event) => setLocale(event.target.value)}
                maxLength={20}
                pattern="[A-Za-z0-9-]+"
              />
            )}
          </Field>
          <label className="check-label">
            <input
              type="checkbox"
              checked={consent}
              onChange={(event) => setConsent(event.target.checked)}
            />
            I consent to upload this audio to the configured Speech provider for transcription.
          </label>
          <button
            type="button"
            className="button secondary"
            disabled={!file || !consent || !locale.trim() || task.busy}
            onClick={() => {
              if (!file) return
              void task.run(
                () => api.chiefDictation(file, locale.trim(), conversationId),
                (result) => {
                  onTranscript(result.text)
                  setFile(null)
                },
              )
            }}
          >
            {task.busy ? 'Transcribing…' : 'Transcribe for review'}
          </button>
          <p className="subtle">
            Review and correct the text in the answer field before sending it. Audio is not saved as
            a conversation turn.
          </p>
          <TaskFeedback {...task} />
        </div>
      )}
    </section>
  )
}

function MissionOverview({
  conversation,
  createdCount,
  onOpenToday,
  onOpenProject,
  detailsOpen,
  onToggleDetails,
}: {
  conversation: ChiefConversationDto
  createdCount: number | null
  onOpenToday: () => void
  onOpenProject: (workspaceId: string, projectId: string) => void
  detailsOpen: boolean
  onToggleDetails: () => void
}) {
  const load = useCallback((signal: AbortSignal) => api.chiefToday(signal), [])
  const { remote, reload } = useRemote(`chief-mission-${conversation.id}`, load)
  const projects =
    remote.status === 'ready'
      ? remote.data.projects.filter((project) => project.sourceConversationId === conversation.id)
      : []
  const runFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.researchRuns.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  const scoutFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.scoutRuns?.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  const discoveryFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.discoveryRuns?.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  const activityFor = (project: ChiefProjectDto) =>
    projectActivity(project, runFor(project), undefined, scoutFor(project), discoveryFor(project))
  const searching = projects.some((project) => {
    const status = discoveryFor(project)?.status
    return status === 'queued' || status === 'running'
  })
  useEffect(() => {
    if (!searching) return
    const timer = window.setTimeout(reload, 5000)
    return () => window.clearTimeout(timer)
  }, [searching, remote, reload])
  const rankedProjects = [...projects].sort(
    (left, right) => activityFor(left).priority - activityFor(right).priority,
  )
  const nextProject = rankedProjects[0]
  const nextAction = nextProject ? activityFor(nextProject) : null
  const resultReady = projects.some((project) => {
    const run = runFor(project)
    const scout = scoutFor(project)
    return (
      ((run?.status === 'completed' || run?.status === 'partial') &&
        run.reviewStatus === 'accepted') ||
      Boolean(scout && scout.pagesAccepted > 0 && scout.pagesToReview === 0)
    )
  })
  const workStarted = projects.some((project) => {
    const run = runFor(project)
    const scout = scoutFor(project)
    return (
      Boolean(run || scout || discoveryFor(project)) ||
      project.assignments.some((item) => item.status !== 'planned')
    )
  })
  const workProducedResult = projects.some((project) => {
    const run = runFor(project)
    const scout = scoutFor(project)
    return (
      run?.status === 'completed' ||
      run?.status === 'partial' ||
      Boolean(scout && scout.pagesToReview + scout.pagesAccepted > 0) ||
      Boolean(discoveryFor(project)?.optionsFound) ||
      project.assignments.some((item) => item.status === 'submitted' || item.status === 'completed')
    )
  })
  const resultNeedsReview = projects.some((project) => {
    const run = runFor(project)
    const scout = scoutFor(project)
    return (
      ((run?.status === 'completed' || run?.status === 'partial') &&
        run.reviewStatus === 'pending') ||
      Boolean(scout && scout.pagesToReview > 0) ||
      Boolean(discoveryFor(project)?.optionsFound && (!scout || scout.status === 'cancelled'))
    )
  })
  const workBlocked = nextAction?.group === 'Needs you' && !workProducedResult
  const goal = conversation.turns.find((turn) => turn.role === 'user')?.text ?? 'Saved goal'
  return (
    <section className="chief-mission-overview" aria-label="Current mission">
      <div className="chief-mission-head">
        <div>
          <p className="eyebrow">YOUR CURRENT GOAL</p>
          <h2>{goal.length > 140 ? `${goal.slice(0, 137)}…` : goal}</h2>
          {goal.length > 140 && (
            <details>
              <summary>Read full goal</summary>
              <p>{goal}</p>
            </details>
          )}
        </div>
        <button type="button" className="button secondary" onClick={reload}>
          Refresh mission
        </button>
      </div>
      <ol className="chief-mission-path" aria-label="Mission progress">
        <li className="done">Goal saved</li>
        <li className="done">Plan committed</li>
        <li
          className={
            workProducedResult
              ? 'done'
              : workBlocked
                ? 'blocked'
                : workStarted || projects.length
                  ? 'current'
                  : ''
          }
          aria-current={
            !workProducedResult && (workStarted || projects.length) ? 'step' : undefined
          }
        >
          Project work
        </li>
        <li
          className={resultNeedsReview ? 'current' : resultReady ? 'done' : ''}
          aria-current={resultNeedsReview ? 'step' : undefined}
        >
          Review results
        </li>
      </ol>
      {createdCount !== null && (
        <p role="status">
          {createdCount} project{createdCount === 1 ? '' : 's'} created.
        </p>
      )}
      {remote.status === 'loading' && <Loading label="Checking current project access…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && projects.length === 0 && (
        <Notice tone="warning">
          No linked project is available under your current access. Refresh your access or open
          Today to see work you can still view.
        </Notice>
      )}
      {remote.status === 'ready' && projects.length > 0 && (
        <>
          {nextProject && nextAction && (
            <section className="chief-mission-focus" aria-label="Next mission action">
              <div>
                <p className="eyebrow">NEXT ACTION</p>
                <h3>{nextProject.title}</h3>
                <span className="chief-mission-project-status">
                  {nextAction.group} · {nextAction.status}
                </span>
                <p>{nextAction.next}</p>
                <ResearchSnapshot run={runFor(nextProject)} />
                <ScoutSnapshot run={scoutFor(nextProject)} />
              </div>
              <button
                type="button"
                className="button primary"
                onClick={() => onOpenProject(nextProject.workspaceId, nextProject.id)}
              >
                {nextAction.label}
              </button>
            </section>
          )}
          {rankedProjects.length > 1 && (
            <div className="chief-mission-projects">
              {rankedProjects.slice(1, 4).map((project) => (
                <article key={`${project.workspaceId}:${project.id}`}>
                  <span className="chief-mission-project-status">
                    {activityFor(project).status}
                  </span>
                  <h3>{project.title}</h3>
                  <p>{activityFor(project).next}</p>
                  <ResearchSnapshot run={runFor(project)} />
                  <ScoutSnapshot run={scoutFor(project)} />
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => onOpenProject(project.workspaceId, project.id)}
                  >
                    {activityFor(project).label}
                  </button>
                </article>
              ))}
            </div>
          )}
          {projects.length > 4 && <p className="subtle">+{projects.length - 4} more in Today</p>}
        </>
      )}
      <div className="actions">
        <button type="button" className="button secondary" onClick={onOpenToday}>
          Open Today
        </button>
        <button
          type="button"
          className="button secondary"
          aria-expanded={detailsOpen}
          onClick={onToggleDetails}
        >
          {detailsOpen ? 'Hide mission details' : 'Mission details'}
        </button>
      </div>
    </section>
  )
}

export function ChiefAvailability({
  conversationId,
  conversationVersion,
  revision,
  onPlanningContextChanged,
  onRefreshConversation,
}: {
  conversationId: string
  conversationVersion: number
  revision: number
  onPlanningContextChanged: () => void
  onRefreshConversation: () => void
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.chiefAvailabilitySelections(conversationId, signal),
    [conversationId],
  )
  const { remote, reload } = useRemote(`chief-availability-${conversationId}-${revision}`, load)
  const [start, setStart] = useState('')
  const [end, setEnd] = useState('')
  const [consent, setConsent] = useState(false)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  const [selectionKey, setSelectionKey] = useState(newKey)
  const revokeKeys = useRef(new Map<string, string>())
  const select = useTask()
  const revoke = useTask()

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!consent) return
    const startDate = new Date(start)
    const endDate = new Date(end)
    if (
      !start ||
      !end ||
      !Number.isFinite(startDate.getTime()) ||
      !Number.isFinite(endDate.getTime()) ||
      startDate >= endDate
    ) {
      setError('Choose an end after the start.')
      return
    }
    if (endDate.getTime() - startDate.getTime() > 7 * 24 * 60 * 60 * 1000) {
      setError(
        'Choose a window of seven days or less. Put longer project deadlines in your answer to Chief.',
      )
      return
    }
    setError('')
    void select.run(
      () =>
        api.selectChiefAvailability(
          conversationId,
          {
            expectedVersion: conversationVersion,
            kind: 'manual',
            startUtc: new Date(start).toISOString(),
            endUtc: new Date(end).toISOString(),
            calendarCheckId: null,
            useInPlanConsent: true,
            calendarReadConsent: false,
          },
          selectionKey,
        ),
      () => {
        setConsent(false)
        setSelectionKey(newKey())
        setSaved(true)
        reload()
        onPlanningContextChanged()
      },
    )
  }

  return (
    <section className="section-block stack" aria-label="Planning availability">
      <h2>Availability for Chief planning</h2>
      <p className="subtle">
        Optional: state a time when you are available to work, up to seven days, or check Calendar
        below. For a project deadline months away, tell Chief in your answer instead. A selected
        window is private planning context, not a calendar event.
      </p>
      <form className="stack" onSubmit={submit}>
        <label htmlFor="chief-manual-window-start">Founder-stated start</label>
        <input
          id="chief-manual-window-start"
          type="datetime-local"
          value={start}
          required
          onChange={(event) => {
            setStart(event.target.value)
            setConsent(false)
            setSaved(false)
            setError('')
            setSelectionKey(newKey())
          }}
        />
        <label htmlFor="chief-manual-window-end">Founder-stated end</label>
        <input
          id="chief-manual-window-end"
          type="datetime-local"
          value={end}
          required
          onChange={(event) => {
            setEnd(event.target.value)
            setConsent(false)
            setSaved(false)
            setError('')
            setSelectionKey(newKey())
          }}
        />
        <label className="check-label">
          <input
            type="checkbox"
            checked={consent}
            onChange={(event) => setConsent(event.target.checked)}
          />
          I consent to use this founder-stated window in Chief planning.
        </label>
        {error && <p role="alert">{error}</p>}
        <button
          type="submit"
          className="button secondary"
          disabled={!consent || saved || select.busy}
        >
          {select.busy ? 'Selecting window…' : 'Select founder-stated window for planning'}
        </button>
        <TaskFeedback {...select} />
        {Boolean(select.error) && (
          <button type="button" className="button secondary" onClick={onRefreshConversation}>
            Refresh conversation version
          </button>
        )}
        {saved && (
          <Notice tone="success">This founder-stated window is selected for planning.</Notice>
        )}
      </form>
      <h3>Selected planning windows</h3>
      {remote.status === 'loading' && <Loading label="Loading selected planning windows…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No availability window is selected for Chief planning.</p>
      )}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <ul className="chief-source-list" aria-label="Selected planning windows">
          {remote.data.map((item) => (
            <li key={item.id}>
              <span>
                <strong>
                  {item.kind === 'calendar' ? 'Calendar-checked' : 'Founder-stated'} window
                </strong>{' '}
                · {new Date(item.startUtc).toLocaleString()} to{' '}
                {new Date(item.endUtc).toLocaleString()}
                {item.checkedAt && ` · checked ${new Date(item.checkedAt).toLocaleString()}`}
              </span>
              <button
                type="button"
                className="button secondary"
                disabled={revoke.busy}
                onClick={() => {
                  const key = revokeKeys.current.get(item.id) ?? newKey()
                  revokeKeys.current.set(item.id, key)
                  void revoke.run(
                    () =>
                      api.removeChiefAvailability(
                        conversationId,
                        item.id,
                        conversationVersion,
                        key,
                      ),
                    () => {
                      revokeKeys.current.delete(item.id)
                      reload()
                      onPlanningContextChanged()
                    },
                  )
                }}
              >
                Revoke window from planning
              </button>
            </li>
          ))}
        </ul>
      )}
      <TaskFeedback {...revoke} />
      {Boolean(revoke.error) && (
        <button type="button" className="button secondary" onClick={onRefreshConversation}>
          Refresh conversation version
        </button>
      )}
    </section>
  )
}

export function ChiefPage({
  workspaces,
  onProjectsCreated,
  onOpenProject,
  onManageWorkspaces,
}: {
  workspaces: WorkspaceDto[]
  onProjectsCreated: () => void
  onOpenProject: (workspaceId: string, projectId: string) => void
  onManageWorkspaces: () => void
}) {
  const load = useCallback((signal: AbortSignal) => api.chiefConversations(signal), [])
  const { remote, reload } = useRemote('chief-conversations', load)
  const [selectedId, setSelectedId] = useState('')
  const [selectionMode, setSelectionMode] = useState<'uninitialized' | 'new' | 'existing'>(
    'uninitialized',
  )
  const [showCommittedDetail, setShowCommittedDetail] = useState(false)
  const openSequence = useRef(0)
  const passageLoad = useCallback(
    (signal: AbortSignal) =>
      selectedId ? api.chiefPlanningPassages(selectedId, signal) : Promise.resolve([]),
    [selectedId],
  )
  const { remote: planningPassages, reload: reloadPlanningPassages } = useRemote(
    `chief-ack-passages-${selectedId}`,
    passageLoad,
  )
  const availabilityLoad = useCallback(
    (signal: AbortSignal) =>
      selectedId ? api.chiefAvailabilitySelections(selectedId, signal) : Promise.resolve([]),
    [selectedId],
  )
  const { remote: planningAvailability, reload: reloadPlanningAvailability } = useRemote(
    `chief-ack-availability-${selectedId}`,
    availabilityLoad,
  )
  const [conversation, setConversation] = useState<ChiefConversationDto | null>(null)
  const [loadError, setLoadError] = useState<unknown>(null)
  const [initialText, setInitialText] = useState('')
  const [consent, setConsent] = useState(false)
  const [startKey, setStartKey] = useState(newKey)
  const [referenceStartKey, setReferenceStartKey] = useState(newKey)
  const [turnText, setTurnText] = useState('')
  const [turnKey, setTurnKey] = useState(newKey)
  const [draft, setDraft] = useState<ChiefProposalDto | null>(null)
  const [mapping, setMapping] = useState<Record<string, string>>({})
  const [commitKey, setCommitKey] = useState(newKey)
  const [created, setCreated] = useState<ChiefProjectDto[] | null>(null)
  const [activeStage, setActiveStage] = useState<'conversation' | 'context' | 'review'>(
    'conversation',
  )
  const stageNavRef = useRef<HTMLElement>(null)
  const [sourceRevision, setSourceRevision] = useState(0)
  const [googleRevision, setGoogleRevision] = useState(0)
  const [googleDisconnectNotice, setGoogleDisconnectNotice] = useState('')
  const [googleCallbackNotice, setGoogleCallbackNotice] = useState('')
  const [contextError, setContextError] = useState<unknown>(null)
  const [availabilityRevision, setAvailabilityRevision] = useState(0)
  const [acknowledged, setAcknowledged] = useState<Record<string, boolean>>({})
  const [excluded, setExcluded] = useState<Record<string, boolean>>({})
  const [approvedQueries, setApprovedQueries] = useState<Record<string, string>>({})
  const startTask = useTask()
  const turnTask = useTask()
  const planTask = useTask()
  const correctionTask = useTask()
  const commitTask = useTask()
  useUnsavedWarning(
    Boolean(
      initialText ||
      turnText ||
      (draft &&
        conversation?.proposal &&
        JSON.stringify(draft) !== JSON.stringify(conversation.proposal)),
    ),
  )

  const open = useCallback(async (id: string): Promise<boolean> => {
    const sequence = ++openSequence.current
    setSelectionMode('existing')
    setLoadError(null)
    setGoogleCallbackNotice('')
    setContextError(null)
    setAcknowledged({})
    setExcluded({})
    setApprovedQueries({})
    setConversation(null)
    setSelectedId(id)
    try {
      const current = await api.chiefConversation(id)
      if (sequence !== openSequence.current) return false
      setConversation(current)
      setDraft(activeProposal(current))
      setCreated(null)
      setShowCommittedDetail(false)
      setActiveStage(current.status === 'proposed' ? 'review' : 'conversation')
      return true
    } catch (error) {
      if (sequence === openSequence.current) setLoadError(error)
      return false
    }
  }, [])

  function newGoal() {
    openSequence.current += 1
    setSelectionMode('new')
    setSelectedId('')
    setConversation(null)
    setDraft(null)
    setCreated(null)
    setShowCommittedDetail(false)
    setLoadError(null)
    setInitialText('')
    setConsent(false)
    setActiveStage('conversation')
  }

  useEffect(() => {
    const query = new URLSearchParams(window.location.search)
    const conversationId = query.get('conversationId')
    const google = query.get('google')
    if ((google !== 'connected' && google !== 'denied') || !conversationId) return
    window.history.replaceState(window.history.state, '', window.location.pathname)
    void open(conversationId).then((opened) => {
      if (!opened) return
      setActiveStage('context')
      setGoogleCallbackNotice(
        google === 'denied'
          ? 'Google connection was declined. No new Google access was granted; your conversation is unchanged.'
          : 'Google connection completed. Choose what to read or import below.',
      )
    })
  }, [open])

  useEffect(() => {
    if (selectionMode !== 'uninitialized' || remote.status !== 'ready') return
    const query = new URLSearchParams(window.location.search)
    if (query.get('conversationId') && query.has('google')) return
    const latest = remote.data[0]
    if (latest) void open(latest.id)
    else setSelectionMode('new')
  }, [open, remote, selectionMode])

  async function refreshConversation() {
    if (selectedId) await open(selectedId)
    reload()
  }

  async function syncPlanningContext() {
    if (!selectedId) return
    const sequence = openSequence.current
    const id = selectedId
    setContextError(null)
    try {
      const current = await api.chiefConversation(id)
      if (sequence !== openSequence.current) return
      setConversation(current)
      setDraft(activeProposal(current))
      setAcknowledged({})
      setCreated(null)
      setCommitKey(newKey())
      reloadPlanningPassages()
      reloadPlanningAvailability()
      reload()
    } catch (error) {
      if (sequence === openSequence.current) setContextError(error)
    }
  }

  async function start(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!initialText.trim()) return
    const addReference =
      (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'reference'
    await startTask.run(
      () =>
        api.startChiefConversation(
          { text: initialText.trim(), aiProcessingConsent: !addReference && consent },
          addReference ? referenceStartKey : startKey,
        ),
      (current) => {
        openSequence.current += 1
        setSelectionMode('existing')
        setInitialText('')
        setConsent(false)
        setStartKey(newKey())
        setReferenceStartKey(newKey())
        setSelectedId(current.id)
        setConversation(current)
        setDraft(activeProposal(current))
        setActiveStage(
          addReference ? 'context' : current.status === 'proposed' ? 'review' : 'conversation',
        )
        reload()
      },
    )
  }

  async function sendTurn(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!conversation || !turnText.trim()) return
    const text = turnText.trim()
    await turnTask.run(
      () =>
        api.appendChiefTurn(
          conversation.id,
          { expectedVersion: conversation.version, text },
          turnKey,
        ),
      (current) => {
        setConversation(current)
        setDraft(activeProposal(current))
        setActiveStage(current.status === 'proposed' ? 'review' : 'conversation')
        setAcknowledged({})
        setTurnText('')
        setTurnKey(newKey())
      },
    )
  }

  function candidateChange(id: string, patch: Partial<ChiefCandidateDto>) {
    setDraft(
      (current) =>
        current && {
          ...current,
          candidates: current.candidates.map((candidate) =>
            candidate.id === id ? { ...candidate, ...patch } : candidate,
          ),
        },
    )
  }

  async function saveCorrection(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!conversation || !draft || !conversation.proposal || conversation.status !== 'proposed')
      return
    await correctionTask.run(
      () =>
        api.correctChiefProposal(conversation.id, {
          expectedVersion: conversation.version,
          expectedProposalRevision: conversation.proposal!.revision,
          proposal: draft,
        }),
      (current) => {
        setConversation(current)
        setDraft(activeProposal(current))
        setAcknowledged({})
        setCommitKey(newKey())
      },
    )
  }

  async function commit() {
    if (!conversation || !draft || !conversation.proposal || conversation.status !== 'proposed')
      return
    if (proposalDirty || selectedCandidates.length === 0) return
    const requiredPassages = conversation.proposal.inputManifest?.passageIds ?? []
    const requiredAvailability = conversation.proposal.inputManifest?.availabilitySelectionIds ?? []
    if (
      (requiredPassages.length > 0 || requiredAvailability.length > 0) &&
      (!manifestContextReady || selectedCandidates.some((candidate) => !acknowledged[candidate.id]))
    )
      return
    const projects = selectedCandidates.map((candidate) => ({
      candidateId: candidate.id,
      workspaceId: workspaceFor(candidate),
      acknowledgedPlanningPassageIds: acknowledged[candidate.id] ? requiredPassages : [],
      acknowledgedAvailabilitySelectionIds: acknowledged[candidate.id] ? requiredAvailability : [],
      ...(isSearchApproved(candidate) ? { publicSearchQuery: candidate.publicSearchQuery } : {}),
    }))
    if (projects.some((project) => !project.workspaceId)) return
    await commitTask.run(
      () =>
        api.commitChiefConversation(
          conversation.id,
          {
            expectedVersion: conversation.version,
            proposalRevision: conversation.proposal!.revision,
            projects,
            ...(projects.length < draft.candidates.length ? { allowPartialSelection: true } : {}),
          },
          commitKey,
        ),
      (receipt) => {
        setCreated(receipt.projects)
        setShowCommittedDetail(false)
        setConversation({ ...conversation, status: 'committed' })
        setCommitKey(newKey())
        reload()
      },
    )
  }

  const proposalDirty = Boolean(
    draft &&
    conversation?.proposal &&
    JSON.stringify(draft) !== JSON.stringify(conversation.proposal),
  )
  const manifestPassageIds = conversation?.proposal?.inputManifest?.passageIds ?? []
  const manifestAvailabilityIds =
    conversation?.proposal?.inputManifest?.availabilitySelectionIds ?? []
  const manifestPassagesReady =
    manifestPassageIds.length === 0 ||
    (planningPassages.status === 'ready' &&
      manifestPassageIds.every((id) => planningPassages.data.some((item) => item.id === id)))
  const manifestAvailabilityReady =
    manifestAvailabilityIds.length === 0 ||
    (planningAvailability.status === 'ready' &&
      manifestAvailabilityIds.every((id) =>
        planningAvailability.data.some((item) => item.id === id),
      ))
  const manifestContextReady = manifestPassagesReady && manifestAvailabilityReady
  const passageForId = (id: string): ChiefPlanningPassageDto | undefined =>
    planningPassages.status === 'ready'
      ? planningPassages.data.find((item) => item.id === id)
      : undefined
  const availabilityForId = (id: string): ChiefAvailabilitySelectionDto | undefined =>
    planningAvailability.status === 'ready'
      ? planningAvailability.data.find((item) => item.id === id)
      : undefined
  const adminWorkspaces = workspaces.filter((item) => item.roles.includes('admin'))
  const selectedCandidates = draft?.candidates.filter((candidate) => !excluded[candidate.id]) ?? []
  const workspaceFor = (candidate: ChiefCandidateDto) =>
    mapping[candidate.id] ?? (adminWorkspaces.length === 1 ? adminWorkspaces[0]!.id : '')
  const isSearchApproved = (candidate: ChiefCandidateDto) =>
    Boolean(
      candidate.publicSearchQuery &&
      approvedQueries[candidate.id] === `${conversation?.version}:${candidate.publicSearchQuery}`,
    )
  const interruptedPlanning = Boolean(
    conversation?.status === 'planning' &&
    Date.now() - Date.parse(conversation.updatedAt) >= 2 * 60 * 1000,
  )
  const planReady = Boolean(draft && conversation?.status === 'proposed')
  const planStepStatus = created
    ? 'Projects created'
    : planReady
      ? 'Plan ready'
      : conversation?.status === 'question'
        ? 'Answer Chief first'
        : conversation?.status === 'planning'
          ? 'Chief is preparing the plan'
          : conversation?.status === 'consentRequired'
            ? 'Planning consent needed'
            : conversation?.status === 'plannerFailed'
              ? 'Planning needs a retry'
              : conversation?.status === 'committed'
                ? 'Projects already created'
                : 'Plan not ready yet'
  useEffect(() => {
    if (conversation) stageNavRef.current?.scrollIntoView?.({ block: 'start' })
  }, [activeStage, conversation?.id])
  return (
    <div className="chief-layout">
      <header className="page-heading">
        <p className="eyebrow">01 / CHIEF OF STAFF</p>
        <h1>What would you like to move forward?</h1>
        <p className="lede">
          Tell Chief your goal in one sentence. You can add detail and correct the plan before work
          begins.
        </p>
      </header>
      {remote.status === 'loading' && <Loading label="Loading your conversations…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <div className="chief-conversations">
          <label htmlFor="chief-conversation-select">Resume a conversation</label>
          <select
            id="chief-conversation-select"
            value={selectedId}
            onChange={(event) => {
              if (event.target.value) void open(event.target.value)
              else newGoal()
            }}
          >
            <option value="">New goal</option>
            {remote.data.map((item) => (
              <option key={item.id} value={item.id}>
                {item.turns[0]?.text.slice(0, 76) || 'Untitled goal'} · {item.status}
              </option>
            ))}
          </select>
          <button type="button" className="button secondary" onClick={newGoal}>
            New goal
          </button>
        </div>
      )}
      {Boolean(loadError) && (
        <ErrorNotice error={loadError} retry={() => void refreshConversation()} />
      )}
      {selectionMode === 'new' && !selectedId && (
        <>
          <p className="chief-stage-caption">1 of 3 · Goal → Context (optional) → Review</p>
          <form className="chief-start section-block stack" onSubmit={(event) => void start(event)}>
            <Field
              label="Outcome or challenge"
              hint="A sentence is enough. Chief asks only when a missing fact blocks a useful first plan."
            >
              {(id) => (
                <textarea
                  id={id}
                  rows={4}
                  value={initialText}
                  onChange={(event) => {
                    setInitialText(event.target.value)
                    setStartKey(newKey())
                    setReferenceStartKey(newKey())
                  }}
                  required
                  maxLength={4000}
                />
              )}
            </Field>
            <label className="chief-consent">
              <input
                type="checkbox"
                checked={consent}
                onChange={(event) => {
                  setConsent(event.target.checked)
                  setStartKey(newKey())
                }}
              />{' '}
              I agree to send this conversation to the configured AI planning provider. Without
              consent, my words are saved privately and planning waits.
            </label>
            <div className="chief-goal-actions">
              <button className="button primary" disabled={startTask.busy || !initialText.trim()}>
                {consent ? 'Start with Chief of Staff' : 'Save private conversation'}
              </button>
              <ChiefVoiceInput
                purpose="goal"
                onTranscript={(text) => {
                  setInitialText((current) => (current ? `${current}\n${text}` : text))
                  setStartKey(newKey())
                  setReferenceStartKey(newKey())
                }}
              />
            </div>
            <TaskFeedback {...startTask} />
            {Boolean(startTask.error) && (
              <button type="button" className="button secondary" onClick={reload}>
                Check saved conversations before retrying
              </button>
            )}
            <ChiefReferenceGuide goal={initialText} />
            <button
              type="submit"
              value="reference"
              className="button secondary"
              disabled={startTask.busy || !initialText.trim()}
            >
              Save goal and add a reference
            </button>
          </form>
        </>
      )}
      {selectedId && !conversation && !loadError && (
        <Loading label="Loading this private conversation…" />
      )}
      {conversation && (
        <div className="stack">
          {conversation.status === 'sourceRevoked' && (
            <Notice tone="warning">
              A selected private source was revoked. Work that depended on it is blocked; open Today
              to review current project status.
            </Notice>
          )}
          {googleCallbackNotice && (
            <Notice tone={googleCallbackNotice.includes('declined') ? 'warning' : 'success'}>
              {googleCallbackNotice}
            </Notice>
          )}
          {conversation.status === 'committed' && (
            <MissionOverview
              conversation={conversation}
              createdCount={created?.length ?? null}
              onOpenToday={onProjectsCreated}
              onOpenProject={onOpenProject}
              detailsOpen={showCommittedDetail}
              onToggleDetails={() => {
                setShowCommittedDetail((value) => !value)
                setActiveStage('context')
              }}
            />
          )}
          <div className="chief-status" hidden={conversation.status === 'committed'}>
            <span>{planStepStatus}</span>
            <details>
              <summary>Planning details</summary>
              <small>
                {conversation.status} · {conversation.planner} · {conversation.promptVersion}
              </small>
            </details>
          </div>
          <nav
            ref={stageNavRef}
            className="chief-stage-nav"
            aria-label="Chief onboarding steps"
            hidden={conversation.status === 'committed' && !showCommittedDetail}
          >
            <button
              type="button"
              className={activeStage === 'conversation' ? 'active' : ''}
              aria-current={activeStage === 'conversation' ? 'step' : undefined}
              onClick={() => setActiveStage('conversation')}
            >
              <span>01</span>
              <strong>Tell Chief</strong>
              <small>Goal and follow-ups</small>
            </button>
            <button
              type="button"
              className={activeStage === 'context' ? 'active' : ''}
              aria-current={activeStage === 'context' ? 'step' : undefined}
              onClick={() => setActiveStage('context')}
            >
              <span>02</span>
              <strong>Add context</strong>
              <small>Optional sources</small>
            </button>
            <button
              type="button"
              className={activeStage === 'review' ? 'active' : ''}
              aria-current={activeStage === 'review' ? 'step' : undefined}
              onClick={() => setActiveStage('review')}
              hidden={conversation.status === 'committed'}
            >
              <span>03</span>
              <strong>Review &amp; start</strong>
              <small>{planStepStatus}</small>
            </button>
          </nav>
          <p
            className="chief-stage-caption"
            aria-live="polite"
            hidden={conversation.status === 'committed'}
          >
            Step {activeStage === 'conversation' ? '1' : activeStage === 'context' ? '2' : '3'} of 3
            ·{' '}
            {activeStage === 'conversation'
              ? 'Tell Chief your goal'
              : activeStage === 'context'
                ? 'Optional context'
                : 'Review before creating projects'}
          </p>
          <div
            className="chief-stage-panel"
            hidden={
              (conversation.status === 'committed' && !showCommittedDetail) ||
              activeStage !== 'context'
            }
          >
            <div className="section-block stack chief-stage-intro">
              <h2>Add context if it helps</h2>
              <p>
                Websites, private files, short availability windows, and connected accounts are
                optional. Review and select only the exact information Chief should use. You can
                skip these; Chief may still need an answer before the plan is ready.
              </p>
            </div>
            <div className="chief-stage-next" role="status">
              <strong>{planStepStatus}</strong>
              <p>
                {conversation.status === 'question'
                  ? 'Chief needs your answer before proposing a plan. You can skip all optional context.'
                  : planReady
                    ? 'Your plan is ready to review. You can skip all optional context.'
                    : conversation.status === 'committed'
                      ? 'This conversation has already created its projects.'
                      : 'Chief has not produced a plan yet. Optional context does not block the next step.'}
              </p>
              <button
                type="button"
                className="button primary"
                disabled={planTask.busy}
                onClick={() => {
                  if (conversation.status === 'committed') onProjectsCreated()
                  else if (conversation.status === 'plannerFailed') {
                    void planTask.run(
                      () => api.retryChiefPlan(conversation.id, { aiProcessingConsent: true }),
                      (current) => {
                        setConversation(current)
                        setDraft(activeProposal(current))
                        setActiveStage(current.status === 'proposed' ? 'review' : 'conversation')
                      },
                    )
                  } else setActiveStage(planReady ? 'review' : 'conversation')
                }}
              >
                {conversation.status === 'committed'
                  ? 'Open Today'
                  : planReady
                    ? 'Review proposed plan'
                    : conversation.status === 'question'
                      ? 'Answer Chief’s question'
                      : conversation.status === 'plannerFailed'
                        ? 'Update plan with Chief'
                        : 'Continue with Chief'}
              </button>
              <TaskFeedback {...planTask} />
            </div>
            <ChiefReferenceGuide goal={conversation.turns[0]?.text ?? ''} />
            <details className="chief-context-group">
              <summary>Websites and private documents</summary>
              <ChiefSources
                key={`${conversation.id}-${sourceRevision}`}
                conversationId={conversation.id}
                conversationVersion={conversation.version}
                suggestedUrls={referencedWebsites(conversation.turns)}
                onPlanningContextChanged={() => void syncPlanningContext()}
                onRefreshConversation={() => void syncPlanningContext()}
              />
              {Boolean(contextError) && (
                <ErrorNotice error={contextError} retry={() => void syncPlanningContext()} />
              )}
            </details>
            <details className="chief-context-group">
              <summary>Availability for planning</summary>
              <ChiefAvailability
                conversationId={conversation.id}
                conversationVersion={conversation.version}
                revision={availabilityRevision}
                onPlanningContextChanged={() => void syncPlanningContext()}
                onRefreshConversation={() => void syncPlanningContext()}
              />
            </details>
            <details className="chief-context-group">
              <summary>Google Drive, Gmail, and Calendar</summary>
              <p className="subtle">
                Google connections require separate operator setup in this dev environment. If they
                are not configured, skip this section; your conversation and plan can still be
                completed.
              </p>
              {googleDisconnectNotice && <Notice>{googleDisconnectNotice}</Notice>}
              <ChiefGoogleDrive
                key={`drive-${conversation.id}-${googleRevision}`}
                conversationId={conversation.id}
                onImported={() => setSourceRevision((current) => current + 1)}
                onDisconnected={() => {
                  setGoogleDisconnectNotice(
                    'All Google access was disconnected. Imported private sources remain until you delete them.',
                  )
                  setGoogleRevision((current) => current + 1)
                }}
              />
            </details>
            <ChiefGoogleContext
              key={`context-${conversation.id}-${googleRevision}`}
              conversationId={conversation.id}
              onImported={() => setSourceRevision((current) => current + 1)}
              conversationVersion={conversation.version}
              onAvailabilitySelected={() => {
                setAvailabilityRevision((current) => current + 1)
                void syncPlanningContext()
              }}
              onRefreshConversation={() => void syncPlanningContext()}
              onDisconnected={() => {
                setGoogleDisconnectNotice(
                  'All Google access was disconnected. Imported private sources remain until you delete them.',
                )
                setGoogleRevision((current) => current + 1)
              }}
            />
            <div className="actions chief-stage-actions">
              <button
                type="button"
                className="button secondary"
                onClick={() => setActiveStage('conversation')}
              >
                Back to conversation
              </button>
              {draft && conversation.status === 'proposed' && (
                <button
                  type="button"
                  className="button primary"
                  onClick={() => setActiveStage('review')}
                >
                  Continue to plan review
                </button>
              )}
            </div>
          </div>
          <div
            className="chief-stage-panel"
            hidden={
              (conversation.status === 'committed' && !showCommittedDetail) ||
              activeStage !== 'conversation'
            }
          >
            {conversation.status === 'planning' && (
              <section className="section-block stack">
                <Notice>
                  Planning is in progress. Your words are saved. Reload the status; if planning was
                  interrupted, you can retry after two minutes.
                </Notice>
                <div className="actions">
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => void refreshConversation()}
                  >
                    Reload planning status
                  </button>
                  {interruptedPlanning && (
                    <button
                      type="button"
                      className="button secondary"
                      disabled={planTask.busy}
                      onClick={() =>
                        void planTask.run(
                          () => api.retryChiefPlan(conversation.id, { aiProcessingConsent: true }),
                          (current) => {
                            setConversation(current)
                            setDraft(activeProposal(current))
                            setActiveStage(
                              current.status === 'proposed' ? 'review' : 'conversation',
                            )
                          },
                        )
                      }
                    >
                      Retry interrupted planning
                    </button>
                  )}
                </div>
                <TaskFeedback {...planTask} />
              </section>
            )}
            {(conversation.status === 'plannerFailed' ||
              conversation.status === 'consentRequired') && (
              <section className="section-block stack">
                <Notice tone="warning">
                  Your conversation is saved, but planning did not finish. You can retry without
                  retyping your answer.
                </Notice>
                {conversation.status === 'consentRequired' && (
                  <label className="chief-consent">
                    <input
                      type="checkbox"
                      checked={consent}
                      onChange={(event) => setConsent(event.target.checked)}
                    />{' '}
                    I agree to send this conversation to the configured AI planning provider.
                  </label>
                )}
                <button
                  type="button"
                  className="button secondary"
                  disabled={
                    planTask.busy || (conversation.status === 'consentRequired' && !consent)
                  }
                  onClick={() =>
                    void planTask.run(
                      () => api.retryChiefPlan(conversation.id, { aiProcessingConsent: true }),
                      (current) => {
                        setConversation(current)
                        setDraft(activeProposal(current))
                        setActiveStage(current.status === 'proposed' ? 'review' : 'conversation')
                      },
                    )
                  }
                >
                  Retry planning
                </button>
                <TaskFeedback {...planTask} />
                {Boolean(planTask.error) && (
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => void refreshConversation()}
                  >
                    Reload saved conversation
                  </button>
                )}
              </section>
            )}
            {(conversation.status === 'question' || conversation.status === 'proposed') && (
              <form className="section-block stack" onSubmit={(event) => void sendTurn(event)}>
                {conversation.status === 'question' && conversation.question && (
                  <div className="chief-current-question">
                    <p className="eyebrow">Chief of Staff asks</p>
                    <h2>{conversation.question}</h2>
                    <p>
                      Answer what you know. You can mark the rest as unknown and review the plan.
                    </p>
                  </div>
                )}
                <Field
                  label="Add an answer or correction"
                  hint="You can speak your answer or add a document below."
                >
                  {(id) => (
                    <textarea
                      id={id}
                      rows={4}
                      value={turnText}
                      onChange={(event) => {
                        setTurnText(event.target.value)
                        setTurnKey(newKey())
                      }}
                      required
                      maxLength={4000}
                    />
                  )}
                </Field>
                <ChiefVoiceInput
                  conversationId={conversation.id}
                  purpose="answer"
                  onTranscript={(text) => {
                    setTurnText((current) => (current ? `${current}\n${text}` : text))
                    setTurnKey(newKey())
                  }}
                />
                <div className="actions">
                  <button className="button primary" disabled={turnTask.busy || !turnText.trim()}>
                    Send answer
                  </button>
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => void refreshConversation()}
                  >
                    Reload server state
                  </button>
                </div>
                <TaskFeedback {...turnTask} />
                {Boolean(turnTask.error) && (
                  <p className="subtle">
                    Your answer may have been saved even if planning failed. Reload server state
                    before sending it again.
                  </p>
                )}
              </form>
            )}
          </div>
          <div
            className="chief-stage-panel"
            hidden={
              (conversation.status === 'committed' && !showCommittedDetail) ||
              activeStage !== 'conversation'
            }
          >
            <details className="chief-conversation-history section-block">
              <summary>Conversation so far · {conversation.turns.length} messages</summary>
              <section aria-label="Conversation" className="chief-turns">
                <ol>
                  {conversation.turns.map((turn) => (
                    <li key={turn.id}>
                      <strong>{turn.role === 'user' ? 'You' : 'Chief of Staff'}</strong>
                      <p>{turn.text}</p>
                    </li>
                  ))}
                </ol>
              </section>
            </details>
            <div className="actions chief-stage-actions">
              <button
                type="button"
                className="button secondary"
                onClick={() => setActiveStage('context')}
              >
                Add a DPR, research paper, or other reference
              </button>
              {draft && conversation.status === 'proposed' && (
                <button
                  type="button"
                  className="button secondary"
                  onClick={() => setActiveStage('review')}
                >
                  Review proposed plan
                </button>
              )}
            </div>
          </div>
          <div
            className="chief-stage-panel"
            hidden={conversation.status === 'committed' || activeStage !== 'review'}
          >
            {!planReady && !created && (
              <section className="section-block stack chief-stage-next">
                <h2>{planStepStatus}</h2>
                <p>
                  {conversation.status === 'question'
                    ? 'Chief needs one more answer before you can review and start a plan.'
                    : conversation.status === 'committed'
                      ? 'This conversation has already created its projects.'
                      : 'A plan must be prepared before you can review and start it.'}
                </p>
                {conversation.status === 'question' && conversation.question && (
                  <p className="chief-next-question">{conversation.question}</p>
                )}
                <button
                  type="button"
                  className="button primary"
                  onClick={() =>
                    conversation.status === 'committed'
                      ? onProjectsCreated()
                      : setActiveStage('conversation')
                  }
                >
                  {conversation.status === 'committed'
                    ? 'Open Today'
                    : conversation.status === 'question'
                      ? 'Answer Chief’s question'
                      : 'Continue with Chief'}
                </button>
              </section>
            )}
            {draft && conversation.status === 'proposed' && !created && (
              <form
                className="section-block stack chief-proposal"
                onSubmit={(event) => void saveCorrection(event)}
              >
                <div className="section-topline">
                  <h2>Proposed first-day plan</h2>
                </div>
                <p className="subtle">Choose the work you want Chief to coordinate.</p>
                <button
                  type="button"
                  className="button secondary"
                  onClick={() => setActiveStage('context')}
                >
                  Add a document or connect a source
                </button>
                {(manifestPassageIds.length > 0 || manifestAvailabilityIds.length > 0) && (
                  <Notice>
                    This proposal used {manifestPassageIds.length} selected private passage
                    {manifestPassageIds.length === 1 ? '' : 's'} and{' '}
                    {manifestAvailabilityIds.length} selected availability window
                    {manifestAvailabilityIds.length === 1 ? '' : 's'}. Review each destination
                    before creating projects.
                  </Notice>
                )}
                <div
                  className="chief-plan-summary"
                  role="group"
                  aria-label="First-day plan summary"
                >
                  <strong>First-day plan</strong>
                  <p>{draft.firstDayPlan}</p>
                </div>
                <details className="chief-plan-editor">
                  <summary>Edit overall plan</summary>
                  <Field label="First-day plan">
                    {(id) => (
                      <textarea
                        id={id}
                        rows={5}
                        value={draft.firstDayPlan}
                        onChange={(event) =>
                          setDraft({ ...draft, firstDayPlan: event.target.value })
                        }
                        maxLength={3000}
                      />
                    )}
                  </Field>
                </details>
                {draft.candidates.map((candidate, index) => (
                  <fieldset className="chief-candidate" key={candidate.id}>
                    <legend>
                      {candidate.publicSearchQuery
                        ? 'Chief of Staff + Researcher'
                        : 'Chief of Staff + you'}
                    </legend>
                    <div className="chief-candidate-summary">
                      <h3>{candidate.title || `Untitled project ${index + 1}`}</h3>
                      {draft.candidates.length > 1 && (
                        <label className="check-label">
                          <input
                            type="checkbox"
                            checked={!excluded[candidate.id]}
                            onChange={(event) => {
                              setExcluded((current) => ({
                                ...current,
                                [candidate.id]: !event.target.checked,
                              }))
                              setApprovedQueries((current) => ({ ...current, [candidate.id]: '' }))
                            }}
                          />
                          Start {candidate.title}
                        </label>
                      )}
                      <dl>
                        <div>
                          <dt>Outcome</dt>
                          <dd>{candidate.outcome || 'Not set'}</dd>
                        </div>
                        {!candidate.publicSearchQuery && (
                          <div>
                            <dt>First day</dt>
                            <dd>{candidate.firstDayPlan || 'Not set'}</dd>
                          </div>
                        )}
                        {candidate.publicSearchQuery && (
                          <div>
                            <dt>Researcher</dt>
                            <dd>
                              Find options, explain why each may fit, and link to sources for your
                              review.
                            </dd>
                          </div>
                        )}
                        <div>
                          <dt>Your action</dt>
                          <dd>{candidate.firstAssignment || 'Not set'}</dd>
                        </div>
                        <div>
                          <dt>Owner</dt>
                          <dd>
                            {candidate.firstActionOwner === 'unassigned'
                              ? 'Unassigned — assign before starting work'
                              : 'You (founder)'}
                          </dd>
                        </div>
                        <div>
                          <dt>Time limit</dt>
                          <dd>{candidate.timeLimitMinutes} minutes</dd>
                        </div>
                        <div>
                          <dt>Due date</dt>
                          <dd>
                            {candidate.dueAtUtc
                              ? `${new Date(candidate.dueAtUtc).toLocaleString()} · ${candidate.dueBasis === 'founderConfirmed' ? 'Confirmed by you' : 'Chief suggestion, not yet confirmed'}`
                              : 'Not set'}
                          </dd>
                        </div>
                        {candidate.priorityReason && (
                          <div>
                            <dt>Priority</dt>
                            <dd>{candidate.priorityReason}</dd>
                          </div>
                        )}
                        <div>
                          <dt>Decision</dt>
                          <dd>
                            {candidate.decision
                              ? `${candidate.decision.question || 'Question not set'} · Options: ${candidate.decision.options.map((option) => option.label || 'Unlabelled').join(' / ')}`
                              : 'None proposed'}
                          </dd>
                        </div>
                      </dl>
                      {candidate.publicSearchQuery && !excluded[candidate.id] && (
                        <div className="chief-search-approval">
                          <label className="check-label">
                            <input
                              type="checkbox"
                              checked={isSearchApproved(candidate)}
                              aria-describedby={`public-search-${candidate.id}`}
                              onChange={(event) =>
                                setApprovedQueries((current) => ({
                                  ...current,
                                  [candidate.id]: event.target.checked
                                    ? `${conversation.version}:${candidate.publicSearchQuery}`
                                    : '',
                                }))
                              }
                            />
                            Let Researcher search the public web for {candidate.title}
                          </label>
                          <p id={`public-search-${candidate.id}`}>{candidate.publicSearchQuery}</p>
                        </div>
                      )}
                    </div>
                    <details
                      className="chief-candidate-editor"
                      onInvalidCapture={(event) => {
                        event.currentTarget.open = true
                      }}
                    >
                      <summary>Edit project {index + 1} details</summary>
                      <div className="stack chief-candidate-fields">
                        <Field label={`Project ${index + 1} title`}>
                          {(id) => (
                            <input
                              id={id}
                              value={candidate.title}
                              onChange={(event) =>
                                candidateChange(candidate.id, { title: event.target.value })
                              }
                              required
                              maxLength={200}
                            />
                          )}
                        </Field>
                        <Field label={`Project ${index + 1} goal`}>
                          {(id) => (
                            <textarea
                              id={id}
                              rows={2}
                              value={candidate.goal}
                              onChange={(event) =>
                                candidateChange(candidate.id, { goal: event.target.value })
                              }
                              required
                              maxLength={1000}
                            />
                          )}
                        </Field>
                        <Field label={`Project ${index + 1} outcome`}>
                          {(id) => (
                            <textarea
                              id={id}
                              rows={2}
                              value={candidate.outcome}
                              onChange={(event) =>
                                candidateChange(candidate.id, { outcome: event.target.value })
                              }
                              required
                              maxLength={1000}
                            />
                          )}
                        </Field>
                        <Field
                          label={`Project ${index + 1} first-day plan`}
                          hint="Only this project's plan will be visible to its workspace and project members."
                        >
                          {(id) => (
                            <textarea
                              id={id}
                              rows={3}
                              value={candidate.firstDayPlan}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  firstDayPlan: event.target.value,
                                })
                              }
                              required
                              maxLength={3000}
                            />
                          )}
                        </Field>
                        <Field
                          label={`Project ${index + 1} due date`}
                          hint="A Chief suggestion is not a confirmed deadline. Editing the date confirms it as your choice."
                        >
                          {(id) => (
                            <input
                              id={id}
                              type="datetime-local"
                              value={localDateTime(candidate.dueAtUtc)}
                              onChange={(event) =>
                                candidateChange(
                                  candidate.id,
                                  event.target.value
                                    ? {
                                        dueAtUtc: new Date(event.target.value).toISOString(),
                                        dueBasis: 'founderConfirmed',
                                      }
                                    : { dueAtUtc: null, dueBasis: 'unset' },
                                )
                              }
                            />
                          )}
                        </Field>
                        <p className="field-hint">
                          Due date basis:{' '}
                          {candidate.dueBasis === 'suggested'
                            ? 'Chief suggestion, not yet confirmed'
                            : candidate.dueBasis === 'founderConfirmed'
                              ? 'Confirmed by you'
                              : 'No due date set'}
                        </p>
                        {candidate.dueBasis === 'suggested' && candidate.dueAtUtc && (
                          <button
                            type="button"
                            className="button secondary"
                            onClick={() =>
                              candidateChange(candidate.id, { dueBasis: 'founderConfirmed' })
                            }
                          >
                            Confirm project {index + 1} suggested due date
                          </button>
                        )}
                        {candidate.dueAtUtc && (
                          <button
                            type="button"
                            className="button secondary"
                            onClick={() =>
                              candidateChange(candidate.id, {
                                dueAtUtc: null,
                                dueBasis: 'unset',
                              })
                            }
                          >
                            Clear project {index + 1} due date
                          </button>
                        )}
                        <Field label={`Project ${index + 1} priority reason`}>
                          {(id) => (
                            <textarea
                              id={id}
                              rows={2}
                              value={candidate.priorityReason ?? ''}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  priorityReason: event.target.value,
                                })
                              }
                              maxLength={300}
                              placeholder="Why this work deserves attention now"
                            />
                          )}
                        </Field>
                        <Field label={`Project ${index + 1} first human assignment`}>
                          {(id) => (
                            <input
                              id={id}
                              value={candidate.firstAssignment}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  firstAssignment: event.target.value,
                                })
                              }
                              required
                              maxLength={200}
                            />
                          )}
                        </Field>
                        <Field
                          label={`Project ${index + 1} first-action owner`}
                          hint="Unassigned work cannot be started until an owner is set."
                        >
                          {(id) => (
                            <select
                              id={id}
                              value={candidate.firstActionOwner ?? 'founder'}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  firstActionOwner: event.target.value,
                                })
                              }
                            >
                              <option value="founder">Me</option>
                              <option value="unassigned">Unassigned</option>
                            </select>
                          )}
                        </Field>
                        <Field label={`Project ${index + 1} assignment result`}>
                          {(id) => (
                            <input
                              id={id}
                              value={candidate.firstAssignmentOutcome}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  firstAssignmentOutcome: event.target.value,
                                })
                              }
                              required
                              maxLength={1000}
                            />
                          )}
                        </Field>
                        <Field label={`Project ${index + 1} time limit in minutes`}>
                          {(id) => (
                            <input
                              id={id}
                              type="number"
                              min="5"
                              max="480"
                              value={candidate.timeLimitMinutes}
                              onChange={(event) =>
                                candidateChange(candidate.id, {
                                  timeLimitMinutes: Number(event.target.value),
                                })
                              }
                              required
                            />
                          )}
                        </Field>
                        {candidate.decision ? (
                          <div className="stack">
                            <Field label={`Project ${index + 1} decision question`}>
                              {(id) => (
                                <input
                                  id={id}
                                  value={candidate.decision?.question ?? ''}
                                  onChange={(event) =>
                                    candidateChange(candidate.id, {
                                      decision: {
                                        ...candidate.decision!,
                                        question: event.target.value,
                                      },
                                    })
                                  }
                                  required
                                  maxLength={300}
                                />
                              )}
                            </Field>
                            {candidate.decision.options.map((option, optionIndex) => (
                              <div className="actions" key={option.id}>
                                <Field
                                  label={`Project ${index + 1} decision option ${optionIndex + 1}`}
                                >
                                  {(id) => (
                                    <input
                                      id={id}
                                      value={option.label}
                                      onChange={(event) =>
                                        candidateChange(candidate.id, {
                                          decision: {
                                            ...candidate.decision!,
                                            options: candidate.decision!.options.map((item) =>
                                              item.id === option.id
                                                ? { ...item, label: event.target.value }
                                                : item,
                                            ),
                                          },
                                        })
                                      }
                                      required
                                      maxLength={120}
                                    />
                                  )}
                                </Field>
                                {(candidate.decision?.options.length ?? 0) > 2 && (
                                  <button
                                    type="button"
                                    className="button secondary"
                                    onClick={() =>
                                      candidateChange(candidate.id, {
                                        decision: {
                                          ...candidate.decision!,
                                          options: candidate.decision!.options.filter(
                                            (item) => item.id !== option.id,
                                          ),
                                        },
                                      })
                                    }
                                  >
                                    Remove option {optionIndex + 1}
                                  </button>
                                )}
                              </div>
                            ))}
                            {candidate.decision.options.length < 4 && (
                              <button
                                type="button"
                                className="button secondary"
                                onClick={() =>
                                  candidateChange(candidate.id, {
                                    decision: {
                                      ...candidate.decision!,
                                      options: [
                                        ...candidate.decision!.options,
                                        newDecisionOption(),
                                      ],
                                    },
                                  })
                                }
                              >
                                Add project {index + 1} decision option
                              </button>
                            )}
                            <button
                              type="button"
                              className="button secondary"
                              onClick={() => candidateChange(candidate.id, { decision: null })}
                            >
                              Remove project {index + 1} decision
                            </button>
                          </div>
                        ) : (
                          <button
                            type="button"
                            className="button secondary"
                            onClick={() =>
                              candidateChange(candidate.id, {
                                decision: {
                                  question: '',
                                  options: [newDecisionOption(), newDecisionOption()],
                                } satisfies ChiefDecisionSuggestionDto,
                              })
                            }
                          >
                            Add project {index + 1} decision
                          </button>
                        )}
                        <details>
                          <summary>What the plan used</summary>
                          <ul>
                            {candidate.context.map((item, contextIndex) => (
                              <li key={`${candidate.id}-${contextIndex}`}>
                                <strong>
                                  {item.provenance === 'selectedSource'
                                    ? planningPassages.status === 'ready' &&
                                      planningPassages.data.some(
                                        (passage) =>
                                          passage.id === item.planningPassageId &&
                                          passage.sourceOrigin === 'website',
                                      )
                                      ? 'Selected website excerpt · external claims need review'
                                      : 'Selected private passage'
                                    : item.provenance}
                                </strong>{' '}
                                · {item.text}{' '}
                                {item.userTurnNumber && (
                                  <small>(your turn {item.userTurnNumber})</small>
                                )}
                                {item.planningPassageId && (
                                  <small>(passage {item.planningPassageId})</small>
                                )}
                              </li>
                            ))}
                          </ul>
                        </details>
                      </div>
                    </details>
                  </fieldset>
                ))}
                <button
                  className="button secondary"
                  disabled={!proposalDirty || correctionTask.busy}
                >
                  Save corrected plan
                </button>
                <TaskFeedback {...correctionTask} />
              </form>
            )}
            {draft && conversation.proposal && conversation.status === 'proposed' && (
              <section className="section-block stack">
                <h2>Choose where each project belongs</h2>
                <p className="subtle">
                  Final step: choose each destination, review any selected private context, and
                  create the projects when you are ready.
                </p>
                {workspaces.length === 0 && (
                  <Empty title="Create a workspace to start projects">
                    Your conversation is saved. Create an organization and workspace, then return
                    here to continue.
                  </Empty>
                )}
                {workspaces.length === 0 && (
                  <button type="button" className="button secondary" onClick={onManageWorkspaces}>
                    Create or join a workspace
                  </button>
                )}
                {workspaces.length > 0 && adminWorkspaces.length === 0 && (
                  <Notice tone="warning">
                    You need workspace project-creation authority to start projects. Ask an
                    administrator, or create a workspace you administer.
                  </Notice>
                )}
                {adminWorkspaces.length > 0 &&
                  selectedCandidates.map((candidate) => (
                    <Field
                      key={candidate.id}
                      label={`Workspace for ${candidate.title}`}
                      hint={
                        candidate.workspaceSuggestion
                          ? `Chief suggested: ${candidate.workspaceSuggestion}. You choose the actual workspace.`
                          : 'You choose the actual workspace.'
                      }
                    >
                      {(id) => (
                        <select
                          id={id}
                          value={workspaceFor(candidate)}
                          onChange={(event) => {
                            setMapping({ ...mapping, [candidate.id]: event.target.value })
                            setAcknowledged((current) => ({
                              ...current,
                              [candidate.id]: false,
                            }))
                          }}
                          required
                        >
                          <option value="">Choose a workspace</option>
                          {adminWorkspaces.map((item) => (
                            <option key={item.id} value={item.id}>
                              {item.name}
                            </option>
                          ))}
                        </select>
                      )}
                    </Field>
                  ))}
                {(manifestPassageIds.length > 0 || manifestAvailabilityIds.length > 0) &&
                  !manifestContextReady && (
                    <Notice tone="warning">
                      Selected private context is still loading or unavailable. Refresh it before
                      acknowledging a destination.
                    </Notice>
                  )}
                {manifestPassageIds.length > 0 && planningPassages.status === 'error' && (
                  <ErrorNotice error={planningPassages.error} retry={reloadPlanningPassages} />
                )}
                {manifestAvailabilityIds.length > 0 && planningAvailability.status === 'error' && (
                  <ErrorNotice
                    error={planningAvailability.error}
                    retry={reloadPlanningAvailability}
                  />
                )}
                {(manifestPassageIds.length > 0 || manifestAvailabilityIds.length > 0) &&
                  manifestContextReady &&
                  selectedCandidates.map((candidate) => {
                    const destination = workspaces.find(
                      (item) => item.id === workspaceFor(candidate),
                    )
                    if (!destination) return null
                    return (
                      <div className="stack" key={`ack-${candidate.id}`}>
                        <p>
                          <strong>{candidate.title}</strong> in <strong>{destination.name}</strong>{' '}
                          may reflect this selected private context:
                        </p>
                        {manifestPassageIds.length > 0 && (
                          <ul aria-label="Selected private passages">
                            {manifestPassageIds.map((id) => (
                              <li key={id}>
                                Passage {id}:{' '}
                                <q>{passageForId(id)?.text ?? 'Unavailable passage'}</q>
                              </li>
                            ))}
                          </ul>
                        )}
                        {manifestAvailabilityIds.length > 0 && (
                          <ul aria-label="Selected availability windows">
                            {manifestAvailabilityIds.map((id) => {
                              const window = availabilityForId(id)
                              return (
                                <li key={id}>
                                  Window {id}:{' '}
                                  {window?.kind === 'calendar'
                                    ? 'Calendar checked'
                                    : 'Founder stated'}{' '}
                                  ·{' '}
                                  {window
                                    ? new Date(window.startUtc).toLocaleString()
                                    : 'Unavailable'}{' '}
                                  to{' '}
                                  {window
                                    ? new Date(window.endUtc).toLocaleString()
                                    : 'Unavailable'}
                                </li>
                              )
                            })}
                          </ul>
                        )}
                        <label className="check-label">
                          <input
                            type="checkbox"
                            checked={acknowledged[candidate.id] ?? false}
                            onChange={(event) =>
                              setAcknowledged((current) => ({
                                ...current,
                                [candidate.id]: event.target.checked,
                              }))
                            }
                          />
                          I acknowledge these selected private passages and availability windows may
                          influence the plan for {candidate.title} in {destination.name}.
                        </label>
                      </div>
                    )
                  })}
                {adminWorkspaces.length > 0 && (
                  <button
                    type="button"
                    className="button primary"
                    disabled={
                      commitTask.busy ||
                      proposalDirty ||
                      selectedCandidates.length === 0 ||
                      selectedCandidates.some((item) => !workspaceFor(item)) ||
                      ((manifestPassageIds.length > 0 || manifestAvailabilityIds.length > 0) &&
                        (!manifestContextReady ||
                          selectedCandidates.some((item) => !acknowledged[item.id])))
                    }
                    onClick={() => void commit()}
                  >
                    {selectedCandidates.some(isSearchApproved)
                      ? 'Start selected team'
                      : 'Create projects and first assignments'}
                  </button>
                )}
                {proposalDirty && (
                  <p className="field-hint">Save your corrections before creating projects.</p>
                )}
                <TaskFeedback {...commitTask} />
                {Boolean(commitTask.error) && (
                  <button
                    type="button"
                    className="button secondary"
                    onClick={() => void refreshConversation()}
                  >
                    Check project status before retrying
                  </button>
                )}
              </section>
            )}
          </div>
        </div>
      )}
    </div>
  )
}

function DecisionAction({
  decision,
  project,
  onUpdated,
}: {
  decision: ChiefDecisionDto
  project: ChiefProjectDto
  onUpdated: () => void
}) {
  const [optionId, setOptionId] = useState('')
  const [resolveKey, setResolveKey] = useState(newKey)
  const task = useTask()
  const resolvedOption = decision.options.find((item) => item.id === decision.resolvedOptionId)
  return (
    <div className="chief-decision stack">
      <h3>Decision</h3>
      <p>{decision.question}</p>
      {decision.status === 'resolved' ? (
        <Notice tone="success">
          Resolved: {resolvedOption?.label ?? 'The selected option is no longer available'}.
        </Notice>
      ) : (
        <form
          className="stack"
          onSubmit={(event) => {
            event.preventDefault()
            if (!optionId) return
            void task.run(
              () =>
                api.resolveChiefDecision(
                  project.workspaceId,
                  project.id,
                  decision.id,
                  { expectedVersion: decision.version, optionId },
                  resolveKey,
                ),
              onUpdated,
            )
          }}
        >
          <Field label={`Choose a decision for ${project.title}`}>
            {(id) => (
              <select
                id={id}
                value={optionId}
                onChange={(event) => {
                  setOptionId(event.target.value)
                  setResolveKey(newKey())
                }}
                required
              >
                <option value="">Choose an option</option>
                {decision.options.map((option) => (
                  <option key={option.id} value={option.id}>
                    {option.label}
                  </option>
                ))}
              </select>
            )}
          </Field>
          <button type="submit" className="button secondary" disabled={!optionId || task.busy}>
            {task.busy ? 'Resolving decision…' : 'Resolve decision'}
          </button>
          <TaskFeedback {...task} />
        </form>
      )}
    </div>
  )
}

function ProjectCard({
  project,
  workspaceName,
  accountId,
  onUpdated,
}: {
  project: ChiefProjectDto
  workspaceName: string
  accountId: string
  onUpdated: () => void
}) {
  const [result, setResult] = useState('')
  const [reviewNotes, setReviewNotes] = useState<Record<string, string>>({})
  const [websiteOpenRequest, setWebsiteOpenRequest] = useState(0)
  const [scoutOpenRequest, setScoutOpenRequest] = useState(0)
  const [discoveryUrl, setDiscoveryUrl] = useState('')
  const [discoveryTitle, setDiscoveryTitle] = useState('')
  const scoutDetails = useRef<HTMLDetailsElement>(null)
  const [researchOpenRequest, setResearchOpenRequest] = useState(0)
  const task = useTask()
  const claimKeys = useRef(new Map<string, string>())
  if (project.status === 'sourceRevoked')
    return (
      <article className="chief-project section-block">
        <h2>{project.title}</h2>
        <Notice tone="warning">
          A source used by this project was revoked. Review current access and context before
          continuing.
        </Notice>
      </article>
    )
  return (
    <article className="chief-project section-block">
      <p className="eyebrow">PROJECT · {project.status}</p>
      <h2>{project.title}</h2>
      <p>{project.outcome}</p>
      {/\b(?:CBG|compressed[\s-]+bio[\s-]*gas)\b/i.test(
        `${project.title} ${project.goal} ${project.outcome}`,
      ) && <ChiefProjectFundingReadiness project={project} />}
      <ChiefDiscovery
        project={project}
        onChooseWebsite={(url, title) => {
          if (scoutDetails.current) scoutDetails.current.open = true
          setDiscoveryUrl(url)
          setDiscoveryTitle(title)
          setScoutOpenRequest((n) => n + 1)
        }}
      />
      <details
        ref={scoutDetails}
        className="chief-context-group"
        open={scoutOpenRequest > 0 || undefined}
      >
        <summary>Website evidence and saved investigations</summary>
        <ChiefSiteScout
          project={project}
          suggestedUrl={discoveryUrl}
          suggestedTargetName={discoveryTitle}
          requestOpenToken={scoutOpenRequest}
        />
      </details>
      <p>
        <strong>First-day plan:</strong> {project.firstDayPlan}
      </p>
      <p>
        <strong>Due:</strong>{' '}
        {project.dueAtUtc
          ? `${new Date(project.dueAtUtc).toLocaleString()} · ${project.dueBasis === 'founderConfirmed' ? 'confirmed by founder' : 'Chief suggestion, not confirmed'}`
          : 'No due date set'}
      </p>
      <p>
        <strong>Priority reason:</strong>{' '}
        {project.priorityReason?.trim() || 'No priority reason recorded yet.'}
      </p>
      <p className="subtle">Workspace · {workspaceName}</p>
      <ChiefProjectPassages workspaceId={project.workspaceId} projectId={project.id} />
      <ChiefProjectWebsites
        workspaceId={project.workspaceId}
        projectId={project.id}
        requestOpenToken={websiteOpenRequest}
        suggestedUrl={discoveryUrl}
        onAccepted={() => setResearchOpenRequest((n) => n + 1)}
      />
      <ChiefWebsiteWatches project={project} />
      <ChiefResearch
        project={project}
        onAddWebsite={() => setWebsiteOpenRequest((n) => n + 1)}
        requestOpenToken={researchOpenRequest}
      />
      {project.decision && (
        <DecisionAction decision={project.decision} project={project} onUpdated={onUpdated} />
      )}
      {project.status === 'active' && project.canManage && (
        <ChiefDelegation project={project} accountId={accountId} onUpdated={onUpdated} />
      )}
      <h3>Assignments</h3>
      {project.assignments.map((assignment) => (
        <div className="chief-assignment" key={assignment.id}>
          <strong>{assignment.title}</strong>
          <p>Expected: {assignment.expectedOutcome}</p>
          <p>
            Human owner:{' '}
            {assignment.ownerAccountId === null
              ? 'Unassigned'
              : assignment.ownerAccountId === accountId
                ? 'You'
                : assignment.ownerAccountId}{' '}
            · {assignment.timeLimitMinutes} minute limit · {assignment.status}
          </p>
          {assignment.result && <p>Result: {assignment.result}</p>}
          {assignment.reviewNote && <p>Review: {assignment.reviewNote}</p>}
          {assignment.status === 'offered' && assignment.ownerAccountId === accountId && (
            <div className="actions">
              <button
                type="button"
                className="button secondary"
                disabled={task.busy}
                onClick={() =>
                  void task.run(
                    () =>
                      api.acceptChiefAssignment(project.workspaceId, project.id, assignment.id, {
                        expectedVersion: assignment.version,
                      }),
                    onUpdated,
                  )
                }
              >
                Accept delegated assignment
              </button>
              <button
                type="button"
                className="button secondary"
                disabled={task.busy}
                onClick={() =>
                  void task.run(
                    () =>
                      api.declineChiefAssignment(project.workspaceId, project.id, assignment.id, {
                        expectedVersion: assignment.version,
                      }),
                    onUpdated,
                  )
                }
              >
                Decline assignment
              </button>
            </div>
          )}
          {assignment.status === 'planned' && assignment.ownerAccountId === null && (
            <button
              type="button"
              className="button secondary"
              disabled={task.busy}
              onClick={() => {
                const key = claimKeys.current.get(assignment.id) ?? newKey()
                claimKeys.current.set(assignment.id, key)
                void task.run(
                  () =>
                    api.claimChiefAssignment(
                      project.workspaceId,
                      project.id,
                      assignment.id,
                      { expectedVersion: assignment.version },
                      key,
                    ),
                  () => {
                    claimKeys.current.delete(assignment.id)
                    onUpdated()
                  },
                )
              }}
            >
              Assign first action to me
            </button>
          )}
          {(assignment.status === 'planned' || assignment.status === 'changesRequested') &&
            assignment.ownerAccountId === accountId && (
              <button
                type="button"
                className="button secondary"
                disabled={task.busy}
                onClick={() =>
                  void task.run(
                    () =>
                      api.startChiefAssignment(project.workspaceId, project.id, assignment.id, {
                        expectedVersion: assignment.version,
                      }),
                    onUpdated,
                  )
                }
              >
                {assignment.isDelegated ? 'Start delegated assignment' : 'Start manual assignment'}
              </button>
            )}
          {assignment.status === 'inProgress' && assignment.ownerAccountId === accountId && (
            <form
              className="stack"
              onSubmit={(event) => {
                event.preventDefault()
                void task.run(
                  () =>
                    assignment.isDelegated
                      ? api.submitChiefAssignment(project.workspaceId, project.id, assignment.id, {
                          expectedVersion: assignment.version,
                          result,
                        })
                      : api.completeChiefAssignment(
                          project.workspaceId,
                          project.id,
                          assignment.id,
                          {
                            expectedVersion: assignment.version,
                            result,
                          },
                        ),
                  () => {
                    setResult('')
                    onUpdated()
                  },
                )
              }}
            >
              <Field label={`Result for ${assignment.title}`}>
                {(id) => (
                  <textarea
                    id={id}
                    rows={3}
                    value={result}
                    onChange={(event) => setResult(event.target.value)}
                    required
                    maxLength={4000}
                  />
                )}
              </Field>
              <button className="button primary" disabled={task.busy || !result.trim()}>
                {assignment.isDelegated ? 'Submit for review' : 'Complete manual assignment'}
              </button>
            </form>
          )}
          {assignment.status === 'submitted' && project.canManage && (
            <form
              className="stack"
              onSubmit={(event) => {
                event.preventDefault()
                const submitter = event.nativeEvent as SubmitEvent
                const approve = (submitter.submitter as HTMLButtonElement)?.value === 'approve'
                void task.run(
                  () =>
                    api.reviewChiefAssignment(project.workspaceId, project.id, assignment.id, {
                      expectedVersion: assignment.version,
                      approve,
                      note: reviewNotes[assignment.id] ?? '',
                    }),
                  () => {
                    setReviewNotes((current) => ({ ...current, [assignment.id]: '' }))
                    onUpdated()
                  },
                )
              }}
            >
              <Field label={`Review note for ${assignment.title}`}>
                {(id) => (
                  <textarea
                    id={id}
                    rows={2}
                    maxLength={1000}
                    value={reviewNotes[assignment.id] ?? ''}
                    onChange={(event) =>
                      setReviewNotes((current) => ({
                        ...current,
                        [assignment.id]: event.target.value,
                      }))
                    }
                  />
                )}
              </Field>
              <div className="actions">
                <button
                  className="button secondary"
                  type="submit"
                  value="approve"
                  disabled={task.busy}
                >
                  Approve result
                </button>
                <button
                  className="button secondary"
                  type="submit"
                  value="changes"
                  disabled={task.busy || !(reviewNotes[assignment.id] ?? '').trim()}
                >
                  Request changes
                </button>
              </div>
            </form>
          )}
          <TaskFeedback {...task} />
        </div>
      ))}
    </article>
  )
}

type ProjectSelection = { workspaceId: string; projectId: string }

function todaySummary(
  project: ChiefProjectDto,
  accountId: string,
  run: TodayResearch | undefined,
  scout: TodayScout | undefined,
  discovery: TodayDiscovery | undefined,
): ProjectActivity {
  return projectActivity(project, run, accountId, scout, discovery)
}

function workspaceName(workspaces: WorkspaceDto[], id: string) {
  return workspaces.find((item) => item.id === id)?.name ?? 'Authorized workspace'
}

export function TodayPage({
  workspaces,
  accountId,
  onStart,
  onOpenProject,
}: {
  workspaces: WorkspaceDto[]
  accountId: string
  onStart: () => void
  onOpenProject: (workspaceId: string, projectId: string) => void
}) {
  const load = useCallback((signal: AbortSignal) => api.chiefToday(signal), [])
  const { remote, reload } = useRemote('chief-today', load)
  const groups: TodayGroup[] = ['Needs you', 'Working', 'Ready']
  const discoveryFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.discoveryRuns?.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  const runFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.researchRuns?.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  const scoutFor = (project: ChiefProjectDto) =>
    remote.status === 'ready'
      ? remote.data.scoutRuns?.find(
          (run) => run.workspaceId === project.workspaceId && run.projectId === project.id,
        )
      : undefined
  return (
    <div className="stack">
      <header className="page-heading">
        <p className="eyebrow">02 / TODAY</p>
        <h1>What needs your attention</h1>
        <p className="lede">
          Current decisions and human assignments across projects you can access.
        </p>
      </header>
      {remote.status === 'loading' && <Loading label="Loading authorized project work…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <div className="actions">
          <button type="button" className="button secondary" onClick={reload}>
            Refresh Today
          </button>
        </div>
      )}
      {remote.status === 'ready' && remote.data.projects.length === 0 && (
        <>
          <Empty title="Nothing needs your attention yet">
            Tell Chief what you want to move forward, then review the proposed projects.
          </Empty>
          <button type="button" className="button primary" onClick={onStart}>
            Start a conversation
          </button>
        </>
      )}
      {remote.status === 'ready' &&
        groups.map((group) => {
          const projects = remote.data.projects.filter(
            (project) =>
              todaySummary(
                project,
                accountId,
                runFor(project),
                scoutFor(project),
                discoveryFor(project),
              ).group === group,
          )
          if (projects.length === 0) return null
          return (
            <section key={group} className="chief-today-group" aria-label={group}>
              <h2>{group}</h2>
              <div className="chief-today-grid">
                {projects.map((project) => {
                  const summary = todaySummary(
                    project,
                    accountId,
                    runFor(project),
                    scoutFor(project),
                    discoveryFor(project),
                  )
                  return (
                    <article
                      key={`${project.workspaceId}:${project.id}`}
                      className="chief-today-card"
                    >
                      <p className="eyebrow">{workspaceName(workspaces, project.workspaceId)}</p>
                      <h3>{project.title}</h3>
                      {project.outcome && <p className="chief-today-outcome">{project.outcome}</p>}
                      <p className="chief-today-status">{summary.status}</p>
                      <p>{summary.next}</p>
                      <ResearchSnapshot run={runFor(project)} />
                      <ScoutSnapshot run={scoutFor(project)} />
                      <button
                        type="button"
                        className="button secondary"
                        onClick={() => onOpenProject(project.workspaceId, project.id)}
                      >
                        {summary.label}
                      </button>
                    </article>
                  )
                })}
              </div>
            </section>
          )
        })}
      {remote.status === 'ready' && (
        <p className="subtle">
          This view reflects recorded project, decision, human assignment, Researcher, and website
          scout status. Open a project for the full activity.
        </p>
      )}
    </div>
  )
}

function ProjectDetail({
  selection,
  workspace,
  accountId,
  onUpdated,
  onBack,
}: {
  selection: ProjectSelection
  workspace: string
  accountId: string
  onUpdated: () => void
  onBack: () => void
}) {
  const [revision, setRevision] = useState(0)
  const load = useCallback(
    (signal: AbortSignal) => api.chiefProject(selection.workspaceId, selection.projectId, signal),
    [selection.workspaceId, selection.projectId],
  )
  const { remote, reload } = useRemote(
    `${selection.workspaceId}:${selection.projectId}:${revision}`,
    load,
  )
  function refresh() {
    setRevision((value) => value + 1)
    onUpdated()
  }
  return (
    <section className="chief-project-detail" aria-label="Selected project detail">
      <div className="actions">
        <button type="button" className="button secondary" onClick={onBack}>
          Back to projects
        </button>
        <button type="button" className="button secondary" onClick={refresh}>
          Refresh project
        </button>
      </div>
      {remote.status === 'loading' && <Loading label="Checking current project access…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <ProjectCard
          project={remote.data}
          workspaceName={workspace}
          accountId={accountId}
          onUpdated={refresh}
        />
      )}
    </section>
  )
}

export function ProjectsPage({
  workspaces,
  accountId,
  selectedProject,
  onSelectProject,
}: {
  workspaces: WorkspaceDto[]
  accountId: string
  selectedProject?: ProjectSelection | undefined
  onSelectProject?: (selection: ProjectSelection | null) => void
}) {
  const load = useCallback((signal: AbortSignal) => api.chiefToday(signal), [])
  const { remote, reload } = useRemote('chief-projects', load)
  const [localSelection, setLocalSelection] = useState<ProjectSelection | null>(null)
  const [selectionLost, setSelectionLost] = useState(false)
  const selection = selectedProject ?? localSelection
  const choose = (next: ProjectSelection | null) => {
    setSelectionLost(false)
    if (onSelectProject) onSelectProject(next)
    else setLocalSelection(next)
  }
  const selectedSummary =
    remote.status === 'ready' && selection
      ? remote.data.projects.find(
          (item) => item.workspaceId === selection.workspaceId && item.id === selection.projectId,
        )
      : undefined
  useEffect(() => {
    if (remote.status === 'ready' && selection && !selectedSummary) {
      setSelectionLost(true)
      if (onSelectProject) onSelectProject(null)
      else setLocalSelection(null)
    }
  }, [remote, selection, selectedSummary, onSelectProject])
  return (
    <div className="stack">
      <header className="page-heading">
        <p className="eyebrow">03 / PROJECTS</p>
        <h1>Your projects</h1>
        <p className="lede">
          Choose a project to see its work, sources, decisions, and full controls.
        </p>
      </header>
      {remote.status === 'loading' && <Loading label="Loading authorized projects…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <div className="actions">
          <button type="button" className="button secondary" onClick={reload}>
            Refresh projects
          </button>
        </div>
      )}
      {selectionLost && (
        <Notice tone="warning">
          The selected project is no longer in your authorized list. Its detail has been closed.
        </Notice>
      )}
      {remote.status === 'ready' && remote.data.projects.length === 0 && (
        <Empty title="No projects to show">
          Create one through Chief, or ask for an explicit project grant.
        </Empty>
      )}
      {remote.status === 'ready' && remote.data.projects.length > 0 && !selectedSummary && (
        <ul className="chief-project-list" aria-label="Authorized projects">
          {remote.data.projects.map((project) => (
            <li key={`${project.workspaceId}:${project.id}`}>
              <button
                type="button"
                aria-current={
                  selection?.workspaceId === project.workspaceId &&
                  selection.projectId === project.id
                    ? 'true'
                    : undefined
                }
                onClick={() => choose({ workspaceId: project.workspaceId, projectId: project.id })}
              >
                <span>
                  <strong>{project.title}</strong>
                  <small>{workspaceName(workspaces, project.workspaceId)}</small>
                </span>
                <span>{project.status}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {remote.status === 'ready' && selection && selectedSummary && (
        <ProjectDetail
          key={`${selection.workspaceId}:${selection.projectId}`}
          selection={selection}
          workspace={workspaceName(workspaces, selection.workspaceId)}
          accountId={accountId}
          onUpdated={reload}
          onBack={() => choose(null)}
        />
      )}
    </div>
  )
}
