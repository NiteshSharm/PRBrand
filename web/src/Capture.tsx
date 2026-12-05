import { useCallback, useState, type FormEvent } from 'react'
import {
  api,
  type ExecutiveDto,
  type InsightDto,
  type InterviewDto,
  type ProviderDto,
  type Scope,
} from './api'
import type { EditorialPage } from './App'
import { RecordingCapture } from './CaptureAudio'
import { AcceptedCapture, CaptureMetadata } from './CaptureShared'
import {
  useCaptureRecords,
  useCaptureSignal,
  useCaptureTask,
  type CaptureDenial,
} from './capture-state'
import { useUnsavedWarning } from './hooks'
import {
  Empty,
  ErrorNotice,
  Field,
  Loading,
  Notice,
  PageHeading,
  Providers,
  TaskFeedback,
  today,
  utcDate,
} from './ui'
import './Capture.css'

type CaptureMethod = 'interview' | 'audio' | 'text'

export function CapturePage({
  executive,
  scope,
  providers,
  navigate,
  onWebsiteReference,
}: {
  executive: ExecutiveDto
  scope: Scope
  providers: ProviderDto[]
  navigate: (page: EditorialPage) => void
  onWebsiteReference?: ((url: string) => void) | undefined
}) {
  return (
    <>
      <PageHeading number="02" title="Make space for your thinking.">
        A guided interview, a voice note, or a few written lines. Review what you mean before it
        becomes private knowledge.
      </PageHeading>
      {executive.capabilities.manageKnowledge && executive.capabilities.readPrivate ? (
        <PrivateCapture
          key={`${scope.workspaceId}:${scope.executiveId}`}
          executive={executive}
          scope={scope}
          providers={providers}
          onLibrary={() => navigate('library')}
          onWebsiteReference={executive.capabilities.draft ? onWebsiteReference : undefined}
        />
      ) : (
        <Notice>
          <strong>Capture is executive-private.</strong>
          <p>
            Interviews, raw audio, and transcripts require this executive’s knowledge-management
            capability. Editor, Admin, or private-reference access alone does not permit capture. No
            interviews or recordings have been requested.
          </p>
        </Notice>
      )}
    </>
  )
}

function PrivateCapture({
  executive,
  scope,
  providers,
  onLibrary,
  onWebsiteReference,
}: {
  executive: ExecutiveDto
  scope: Scope
  providers: ProviderDto[]
  onLibrary: () => void
  onWebsiteReference?: ((url: string) => void) | undefined
}) {
  const [method, setMethod] = useState<CaptureMethod>('interview')
  const [denial, setDenial] = useState<unknown>(null)
  if (denial)
    return (
      <>
        <ErrorNotice error={denial} />
        <Notice tone="warning">
          Capture content has been hidden. Use Refresh access above to recheck your session and
          executive permissions. No private fallback is shown.
        </Notice>
      </>
    )
  return (
    <div className="stack capture-page">
      <Notice>
        <strong>Private capture is not public clearance.</strong>
        <p>
          Only reviewed material you explicitly accept enters the private library. Public reuse
          still needs a separate, exact-excerpt clearance in Library. Nothing is sent to drafting or
          published here.
        </p>
      </Notice>
      <p className="meta">
        Server provider status:{' '}
        {providers.length
          ? providers
              .map((provider) => `${provider.name}: ${provider.mode} / ${provider.status}`)
              .join(' · ')
          : 'No provider status returned. Availability must be confirmed by the server.'}
      </p>
      <details className="panel capture-policy">
        <summary>Processing providers, privacy & retention</summary>
        <p>
          Configured external interview or speech providers may receive the text or audio you
          explicitly submit for processing. Inspect the server-reported provider status before
          consenting. An unavailable provider is an error, never a substitute transcript.
        </p>
        <Providers providers={providers} />
        <p>
          Saved interviews, raw recordings, and transcripts remain private on the server until
          deletion or the workspace retention policy applies. Local development data also persists
          until deletion or policy cleanup. Deletion does not promise immediate erasure from backups
          or provider systems.
        </p>
        <p className="subtle">
          Unsaved text and audio live only in this page’s memory, not browser storage. Save an
          answer or upload explicitly to resume it from another session. Audio preview is available
          only for the file currently in page memory.
        </p>
      </details>
      <div className="actions capture-methods" role="group" aria-label="Capture method">
        {(
          [
            ['interview', 'Guided interview'],
            ['audio', 'Voice note / audio upload'],
            ['text', 'Write an insight'],
          ] as const
        ).map(([id, label]) => (
          <button
            key={id}
            type="button"
            className={`button ${method === id ? 'primary' : 'secondary'}`}
            aria-pressed={method === id}
            onClick={() => setMethod(id)}
          >
            {label}
          </button>
        ))}
      </div>
      {method === 'interview' && (
        <InterviewCapture
          scope={scope}
          onDenied={setDenial}
          onLibrary={onLibrary}
          onWebsiteReference={onWebsiteReference}
        />
      )}
      {method === 'audio' && (
        <RecordingCapture scope={scope} onDenied={setDenial} onLibrary={onLibrary} />
      )}
      {method === 'text' && (
        <TextCapture
          executive={executive}
          scope={scope}
          onDenied={setDenial}
          onLibrary={onLibrary}
        />
      )}
    </div>
  )
}

function InterviewCapture({
  scope,
  onDenied,
  onLibrary,
  onWebsiteReference,
}: {
  scope: Scope
  onDenied: CaptureDenial
  onLibrary: () => void
  onWebsiteReference?: ((url: string) => void) | undefined
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.interviews(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const interviews = useCaptureRecords(
    `${scope.workspaceId}:${scope.executiveId}:interviews`,
    load,
    onDenied,
  )
  const [selectedId, setSelectedId] = useState('')
  const [consent, setConsent] = useState(false)
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  const selected = interviews.data?.find((item) => item.id === selectedId)
  function refresh() {
    void task.run(() => load(signal()), interviews.replace)
  }
  function start(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!consent) return
    void task.run(
      () => api.createInterview(scope, { consentToProcessing: consent }, signal()),
      (interview) => {
        interviews.remember(interview)
        setSelectedId(interview.id)
        setConsent(false)
        task.setMessage('Interview created privately on the server. No insight has been accepted.')
      },
    )
  }
  return (
    <section className="stack" aria-labelledby="interview-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">ONE QUESTION AT A TIME</p>
          <h2 id="interview-heading">Guided text interview</h2>
        </div>
        <button type="button" className="button secondary" disabled={task.busy} onClick={refresh}>
          Refresh interviews
        </button>
      </div>
      <p className="subtle">
        Questions come from the selected server provider. Each answer must save before the next
        question appears. Prefer speaking? Use Voice note / audio upload, then review or type its
        transcript; text is always available without microphone access.
      </p>
      <form className="panel stack" onSubmit={start} aria-label="Start private interview">
        <p>
          Starting requests provider-assisted questions and suggestions. Configured external
          providers may process your answers. The server reports the provider on the saved
          interview; deterministic suggestions are synthetic, not live Azure verification.
        </p>
        <label className="check-label">
          <input
            type="checkbox"
            checked={consent}
            onChange={(event) => setConsent(event.target.checked)}
            disabled={task.busy}
          />
          I consent to private interview processing by the configured provider.
        </label>
        <button className="button primary" type="submit" disabled={!consent || task.busy}>
          Start private interview
        </button>
      </form>
      <TaskFeedback {...task} />
      {interviews.data === null && interviews.remote.status === 'loading' && (
        <Loading label="Loading your saved private interviews…" />
      )}
      {interviews.remote.status === 'error' && (
        <ErrorNotice error={interviews.remote.error} retry={interviews.reload} />
      )}
      {interviews.data !== null &&
        (interviews.data.length === 0 ? (
          <Empty title="No interviews saved yet">
            Consent and start above, or use the equivalent written-insight path.
          </Empty>
        ) : (
          <Field label="Saved private interview">
            {(id) => (
              <select
                id={id}
                value={selected?.id ?? ''}
                onChange={(event) => setSelectedId(event.target.value)}
                disabled={task.busy}
              >
                <option value="">Choose an interview to resume or review…</option>
                {interviews.data?.map((interview) => (
                  <option value={interview.id} key={interview.id}>
                    {interview.status} · {interview.turns.length} saved answers ·{' '}
                    {interview.id.slice(0, 8)}
                  </option>
                ))}
              </select>
            )}
          </Field>
        ))}
      {selected && (
        <InterviewReview
          key={selected.id}
          interview={selected}
          scope={scope}
          onUpdated={interviews.remember}
          onDenied={onDenied}
          onLibrary={onLibrary}
          refreshing={task.busy}
          onAccepted={refresh}
          onWebsiteReference={onWebsiteReference}
        />
      )}
    </section>
  )
}

function InterviewReview({
  interview,
  scope,
  onUpdated,
  onDenied,
  onLibrary,
  refreshing,
  onAccepted,
  onWebsiteReference,
}: {
  interview: InterviewDto
  scope: Scope
  onUpdated: (interview: InterviewDto) => void
  onDenied: CaptureDenial
  onLibrary: () => void
  refreshing: boolean
  onAccepted: () => void
  onWebsiteReference?: ((url: string) => void) | undefined
}) {
  const [answer, setAnswer] = useState('')
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  const completed = interview.status === 'completed'
  const alreadyAccepted = interview.status === 'accepted'
  const active = ['active', 'inProgress'].includes(interview.status)
  const questionIndex = Number(interview.currentQuestionIndex)
  const validIndex = Number.isSafeInteger(questionIndex) && questionIndex >= 0
  const question = validIndex ? interview.questions[questionIndex] : undefined
  const referencedUrls = [
    ...new Set(
      interview.turns.flatMap((turn) =>
        (turn.answer.match(/https?:\/\/[^\s<>"']+/g) ?? [])
          .map((value) => value.replace(/[.,;:!?)]*$/, ''))
          .filter((value) => {
            try {
              const url = new URL(value)
              return url.protocol === 'https:' && !url.username && !url.password
            } catch {
              return false
            }
          }),
      ),
    ),
  ].slice(0, 5)
  const busy = task.busy || refreshing
  useUnsavedWarning(!!answer)
  function state(action: 'pause' | 'resume' | 'complete') {
    void task.run(
      () =>
        api.interviewState(
          scope,
          interview.id,
          { expectedVersion: interview.version, action },
          signal(),
        ),
      (updated) => {
        onUpdated(updated)
        task.setMessage(
          action === 'complete'
            ? 'Interview completed. Review the transcript and suggestions; nothing was accepted.'
            : `Server confirmed interview ${action === 'pause' ? 'paused' : 'resumed'}.`,
        )
      },
    )
  }
  function saveAnswer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!answer.trim() || !question || !active) return
    void task.run(
      () =>
        api.saveInterviewTurn(
          scope,
          interview.id,
          {
            expectedVersion: interview.version,
            questionIndex: interview.currentQuestionIndex,
            answer,
          },
          signal(),
        ),
      (updated) => {
        onUpdated(updated)
        setAnswer('')
        task.setMessage('Answer saved privately on the server.')
      },
    )
  }
  return (
    <article className="panel stack" aria-label="Private interview">
      <div className="section-topline">
        <h3>Interview review</h3>
        <span className="badge badge-private">
          {interview.status} · revision {interview.version}
        </span>
      </div>
      <p className="meta">
        Provider: {interview.provider} · Private interview {interview.id}
      </p>
      <TaskFeedback {...task} />
      {referencedUrls.length > 0 && (
        <Notice>
          <strong>Websites mentioned in saved answers</strong>
          <p>
            These links remain references. Intelligence can import an approved website as a
            separate, attributed source after an editor reviews it.
          </p>
          {referencedUrls.map((url) => (
            <div key={url} className="actions">
              <span>{new URL(url).hostname}</span>
              {onWebsiteReference && (
                <button
                  type="button"
                  className="text-button"
                  onClick={() => onWebsiteReference(url)}
                >
                  Add in Intelligence →
                </button>
              )}
            </div>
          ))}
        </Notice>
      )}
      {alreadyAccepted ? (
        <AcceptedCapture insight={null} onLibrary={onLibrary} />
      ) : completed ? (
        <InterviewAcceptance
          interview={interview}
          scope={scope}
          onDenied={onDenied}
          onLibrary={onLibrary}
          disabled={busy}
          onAccepted={onAccepted}
        />
      ) : (
        <>
          {interview.status === 'paused' && (
            <Notice>
              Paused on the server. Saved answers are resumable; any unsaved answer below remains
              only in this page. Resume explicitly to continue.
            </Notice>
          )}
          {!validIndex && (
            <ErrorNotice
              error={
                new Error(
                  'The server returned an invalid question index. Refresh the interview; no answer can be sent.',
                )
              }
            />
          )}
          {question && (
            <form className="stack" onSubmit={saveAnswer} aria-label="Answer interview question">
              <p className="eyebrow">
                Question {questionIndex + 1} of {interview.questions.length}
              </p>
              <h3 aria-live="polite">{question}</h3>
              <Field label="Your answer" hint="Only saved answers are retained on the server.">
                {(id) => (
                  <textarea
                    id={id}
                    rows={5}
                    value={answer}
                    onChange={(event) => setAnswer(event.target.value)}
                    maxLength={12000}
                    required
                    disabled={busy || !active}
                  />
                )}
              </Field>
              <button
                className="button primary"
                type="submit"
                disabled={busy || !active || !answer.trim()}
              >
                Save answer & continue
              </button>
            </form>
          )}
          {active && validIndex && !question && (
            <Notice>
              All current questions are saved. Complete explicitly to review the transcript.
            </Notice>
          )}
          <div className="actions">
            {active && (
              <button
                type="button"
                className="button secondary"
                disabled={busy}
                onClick={() => state('pause')}
              >
                Pause interview
              </button>
            )}
            {interview.status === 'paused' && (
              <button
                type="button"
                className="button primary"
                disabled={busy}
                onClick={() => state('resume')}
              >
                Resume interview
              </button>
            )}
            {(active || interview.status === 'paused') && (
              <button
                type="button"
                className="button secondary"
                disabled={busy || !!answer || interview.turns.length === 0}
                onClick={() => state('complete')}
              >
                Complete interview & review
              </button>
            )}
          </div>
          {!!answer && (
            <p className="subtle">
              Save your answer before completing. Switching capture methods discards unsaved page
              text.
            </p>
          )}
        </>
      )}
      {!alreadyAccepted && interview.turns.length > 0 && (
        <details>
          <summary>{interview.turns.length} saved private answers</summary>
          <ol className="capture-turns">
            {interview.turns.map((turn) => (
              <li key={turn.questionIndex}>
                <strong>{turn.question}</strong>
                <p>{turn.answer}</p>
              </li>
            ))}
          </ol>
        </details>
      )}
    </article>
  )
}

function InterviewAcceptance({
  interview,
  scope,
  onDenied,
  onLibrary,
  disabled,
  onAccepted,
}: {
  interview: InterviewDto
  scope: Scope
  onDenied: CaptureDenial
  onLibrary: () => void
  disabled: boolean
  onAccepted: () => void
}) {
  // Mount only after completion, so initialization cannot refill a deliberately
  // cleared correction field. Refreshes keep the user's in-progress correction.
  const [correctedTranscript, setCorrectedTranscript] = useState(interview.transcript)
  const [topic, setTopic] = useState('')
  const [context, setContext] = useState('')
  const [accepted, setAccepted] = useState<InsightDto | null>(null)
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  useUnsavedWarning(!accepted && correctedTranscript !== interview.transcript)
  function accept(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (accepted || !correctedTranscript.trim()) return
    void task.run(
      () =>
        api.acceptInterview(
          scope,
          interview.id,
          { expectedVersion: interview.version, correctedTranscript, topic, context },
          signal(),
        ),
      (insight) => {
        setAccepted(insight)
        onAccepted()
      },
    )
  }
  if (accepted) return <AcceptedCapture insight={accepted} onLibrary={onLibrary} />
  return (
    <>
      <Notice tone="warning">
        <strong>Suggestions are not accepted knowledge or a profile update.</strong>
        <p>
          Correct the transcript below. Suggested insight and positioning remain review-only;
          neither is automatically saved to Library or your profile.
        </p>
      </Notice>
      {(interview.suggestedInsight || interview.suggestedPositioning) && (
        <dl className="capture-suggestions">
          <dt>Suggested insight · unreviewed</dt>
          <dd>{interview.suggestedInsight || 'No suggestion returned.'}</dd>
          <dt>Suggested profile positioning · not applied</dt>
          <dd>{interview.suggestedPositioning || 'No suggestion returned.'}</dd>
        </dl>
      )}
      <TaskFeedback {...task} />
      <form className="stack" onSubmit={accept} aria-label="Accept reviewed interview">
        <fieldset disabled={disabled || task.busy} className="capture-fieldset stack">
          <Field label="Corrected interview transcript">
            {(id) => (
              <textarea
                id={id}
                rows={9}
                value={correctedTranscript}
                onChange={(event) => setCorrectedTranscript(event.target.value)}
                maxLength={50000}
                required
              />
            )}
          </Field>
          <CaptureMetadata
            topic={topic}
            context={context}
            onTopic={setTopic}
            onContext={setContext}
          />
          <button
            type="submit"
            className="button primary"
            disabled={!correctedTranscript.trim() || !topic.trim()}
          >
            Accept corrected interview as private insight
          </button>
        </fieldset>
      </form>
    </>
  )
}

function TextCapture({
  executive,
  scope,
  onDenied,
  onLibrary,
}: {
  executive: ExecutiveDto
  scope: Scope
  onDenied: CaptureDenial
  onLibrary: () => void
}) {
  const [text, setText] = useState('')
  const [topic, setTopic] = useState('')
  const [context, setContext] = useState('')
  const [sourceDate, setSourceDate] = useState(today)
  const [consent, setConsent] = useState(false)
  const [accepted, setAccepted] = useState<InsightDto | null>(null)
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  useUnsavedWarning(!!text && !accepted)
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!text.trim() || !consent || accepted) return
    void task.run(
      () =>
        api.createInsight(
          scope,
          {
            text,
            speaker: executive.name,
            topic,
            context,
            source: 'Written private capture',
            sourceDate: utcDate(sourceDate),
          },
          signal(),
        ),
      setAccepted,
    )
  }
  return (
    <section className="panel stack" aria-labelledby="written-capture-heading">
      <h2 id="written-capture-heading">Write an insight</h2>
      <p className="subtle">
        An equivalent text path: no microphone, audio upload, or provider call is required. Saved
        text becomes private knowledge, not a cleared public claim.
      </p>
      <TaskFeedback {...task} />
      {accepted ? (
        <AcceptedCapture insight={accepted} onLibrary={onLibrary} />
      ) : (
        <form className="stack" onSubmit={submit} aria-label="Written private capture">
          <fieldset disabled={task.busy} className="capture-fieldset stack">
            <Field label="Private insight">
              {(id) => (
                <textarea
                  id={id}
                  value={text}
                  onChange={(event) => setText(event.target.value)}
                  rows={7}
                  required
                />
              )}
            </Field>
            <CaptureMetadata
              topic={topic}
              context={context}
              onTopic={setTopic}
              onContext={setContext}
            />
            <Field label="Source date">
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
            <label className="check-label">
              <input
                type="checkbox"
                checked={consent}
                onChange={(event) => setConsent(event.target.checked)}
              />
              I consent to save this reviewed text privately. This does not request external
              provider processing.
            </label>
            <button
              type="submit"
              className="button primary"
              disabled={!consent || !text.trim() || !topic.trim()}
            >
              Save private insight
            </button>
          </fieldset>
        </form>
      )}
    </section>
  )
}
