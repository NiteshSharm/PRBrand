import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { ApiError, api, type InsightDto, type JobDto, type RecordingDto, type Scope } from './api'
import { AcceptedCapture, CaptureMetadata } from './CaptureShared'
import {
  isProcessing,
  isProviderUnavailable,
  jobPhase,
  useCaptureDenial,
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
  TaskFeedback,
  formatDate,
  today,
  utcDate,
} from './ui'
import { VoiceRecorder } from './VoiceRecorder'

const maximumBytes = 20 * 1024 * 1024
const pollLimit = 12
const pollInterval = 2000

export function RecordingCapture({
  scope,
  onDenied,
  onLibrary,
}: {
  scope: Scope
  onDenied: CaptureDenial
  onLibrary: () => void
}) {
  const loadRecordings = useCallback(
    (signal: AbortSignal) => api.recordings(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const loadJobs = useCallback(
    (signal: AbortSignal) => api.jobs(scope, signal),
    [scope.workspaceId, scope.executiveId],
  )
  const recordings = useCaptureRecords(
    `${scope.workspaceId}:${scope.executiveId}:recordings`,
    loadRecordings,
    onDenied,
  )
  const jobs = useCaptureRecords(
    `${scope.workspaceId}:${scope.executiveId}:capture-jobs`,
    loadJobs,
    onDenied,
  )
  const [selectedId, setSelectedId] = useState('')
  const [previewRevision, setPreviewRevision] = useState(0)
  const [unconfirmedIds, setUnconfirmedIds] = useState<string[]>([])
  const transcriptionIntent = useRef<{ id: string; version: number; key: string } | null>(null)
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  const selected = recordings.data?.find((item) => item.id === selectedId)
  const mustRefresh = unconfirmedIds.includes(selectedId)
  function markUnconfirmed(id: string) {
    setUnconfirmedIds((current) => (current.includes(id) ? current : [...current, id]))
  }
  const job = jobs.data
    ?.filter((item) => item.resourceId === selectedId)
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0]
  const refreshRecordings = useCallback(
    async (requestSignal: AbortSignal) => {
      const current = await loadRecordings(requestSignal)
      if (!requestSignal.aborted) {
        recordings.replace(current)
        setUnconfirmedIds([])
      }
    },
    [loadRecordings, recordings.replace],
  )
  function refresh() {
    void task.run(
      async () => {
        const [currentRecordings, currentJobs] = await Promise.all([
          loadRecordings(signal()),
          loadJobs(signal()),
        ])
        return { currentRecordings, currentJobs }
      },
      ({ currentRecordings, currentJobs }) => {
        recordings.replace(currentRecordings)
        jobs.replace(currentJobs)
        setUnconfirmedIds([])
        task.setMessage('Recording and processing states refreshed from the server.')
      },
    )
  }
  function transcribe() {
    if (!selected) return
    if (
      !transcriptionIntent.current ||
      transcriptionIntent.current.id !== selected.id ||
      transcriptionIntent.current.version !== selected.version
    )
      transcriptionIntent.current = {
        id: selected.id,
        version: selected.version,
        key: crypto.randomUUID(),
      }
    const key = transcriptionIntent.current.key
    markUnconfirmed(selected.id)
    void task.run(
      async () => {
        const queued = await api.transcribeRecording(
          scope,
          selected.id,
          { expectedVersion: selected.version },
          key,
          signal(),
        )
        // Enqueue/worker transitions change the resource revision. Do not retain
        // the upload DTO as the selected recording or allow commands against it.
        const current = await loadRecordings(signal())
        return { queued, current }
      },
      ({ queued, current }) => {
        recordings.replace(current)
        jobs.remember(queued)
        setUnconfirmedIds([])
        task.setMessage('The server queued a transcription job. A transcript is not yet confirmed.')
      },
    )
  }
  function remove() {
    if (
      !selected ||
      !window.confirm(
        'Delete this private recording and transcript from active capture? Page audio previews will also be cleared. Backup/provider retention may still apply.',
      )
    )
      return
    const id = selected.id
    function clearReferences() {
      recordings.remove(id)
      for (const item of jobs.data ?? []) {
        if (item.resourceId === id) jobs.remove(item.id)
      }
      setSelectedId('')
      setPreviewRevision((value) => value + 1)
      setUnconfirmedIds((current) => current.filter((value) => value !== id))
    }
    void task.run(
      async () => {
        try {
          const result = await api.deleteRecording(
            scope,
            id,
            { expectedVersion: selected.version },
            signal(),
          )
          if (result.deleted !== true)
            throw new Error('Deletion was not confirmed. Refresh current server state.')
        } catch (error) {
          // The server explicitly distinguishes a blocked/tombstoned capture from
          // completed physical erasure. Hide content, retain the failure warning.
          if (
            task.isActive() &&
            error instanceof ApiError &&
            error.problem.code === 'audioPurgePending'
          )
            clearReferences()
          throw error
        }
      },
      () => {
        clearReferences()
        task.setMessage(
          'Server confirmed recording deletion. Page audio previews and capture references were cleared; backup/provider retention may still apply.',
        )
      },
    )
  }
  const pending = !!job && isProcessing(jobPhase(job))
  return (
    <section className="stack" aria-labelledby="audio-capture-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">RECORD, REVIEW, THEN UPLOAD</p>
          <h2 id="audio-capture-heading">Private audio capture</h2>
        </div>
        <button type="button" className="button secondary" disabled={task.busy} onClick={refresh}>
          Refresh recordings & jobs
        </button>
      </div>
      <AudioUpload
        key={previewRevision}
        scope={scope}
        onDenied={onDenied}
        disabled={task.busy}
        onUploaded={(recording) => {
          recordings.remember(recording)
          setSelectedId(recording.id)
          setPreviewRevision((value) => value + 1)
        }}
      />
      <TaskFeedback {...task} />
      {recordings.data === null && recordings.remote.status === 'loading' && (
        <Loading label="Loading your private recordings…" />
      )}
      {recordings.remote.status === 'error' && (
        <ErrorNotice error={recordings.remote.error} retry={recordings.reload} />
      )}
      {jobs.remote.status === 'error' && (
        <ErrorNotice error={jobs.remote.error} retry={jobs.reload} />
      )}
      {recordings.data !== null &&
        (recordings.data.length === 0 ? (
          <Empty title="No recordings saved yet">
            Record or upload explicitly above. The written-insight path works without any audio.
          </Empty>
        ) : (
          <Field label="Saved private recording">
            {(id) => (
              <select
                id={id}
                value={selected?.id ?? ''}
                disabled={task.busy}
                onChange={(event) => {
                  setSelectedId(event.target.value)
                }}
              >
                <option value="">Choose a recording to process or review…</option>
                {recordings.data?.map((recording) => (
                  <option key={recording.id} value={recording.id}>
                    {recording.fileName} · {recording.status} · {formatDate(recording.createdAt)}
                  </option>
                ))}
              </select>
            )}
          </Field>
        ))}
      {selected && (
        <article className="panel stack" aria-label="Private recording review">
          <div className="section-topline">
            <h3 className="capture-file-name">{selected.fileName}</h3>
            <span className="badge badge-private" data-testid="recording-state">
              {selected.status} · revision {selected.version}
            </span>
          </div>
          <p className="meta">
            Provider: {selected.provider} · {selected.contentType} ·{' '}
            {Number(selected.size).toLocaleString()} bytes
          </p>
          <p className="subtle">
            Uploaded audio stays private. No server audio playback/download route is available in
            this release. Review its transcript before accepting it.
          </p>
          {selected.errorCode && (
            <Notice tone="warning">
              Recording error: {selected.errorCode}. Refresh the state before trying another
              command.
            </Notice>
          )}
          {selected.status === 'manualTranscriptRequired' && (
            <Notice tone="warning">
              <strong>Manual transcript required.</strong>
              <p>
                No words were recognized. Deterministic processing does not transcribe arbitrary
                audio. Type or paste your transcript below; no synthetic words are substituted.
              </p>
            </Notice>
          )}
          {mustRefresh && (
            <Notice tone="warning">
              Refresh recordings & jobs to confirm the current server revision before editing,
              accepting, deleting, or starting another job.
            </Notice>
          )}
          <div className="actions">
            <button
              type="button"
              className="button secondary"
              disabled={
                task.busy ||
                mustRefresh ||
                pending ||
                isProcessing(selected.status) ||
                selected.status === 'accepted'
              }
              onClick={transcribe}
            >
              Transcribe saved audio
            </button>
            <button
              type="button"
              className="button danger"
              disabled={task.busy || mustRefresh}
              onClick={remove}
            >
              Delete private recording
            </button>
          </div>
          {job && (
            <ProcessingJob
              key={job.id}
              job={job}
              scope={scope}
              onUpdated={jobs.remember}
              refreshRecordings={refreshRecordings}
              onDenied={onDenied}
              disabled={task.busy}
              onCommandStarted={() => markUnconfirmed(selected.id)}
            />
          )}
          <TranscriptReview
            key={selected.id}
            recording={selected}
            scope={scope}
            onUpdated={recordings.remember}
            onDenied={onDenied}
            onLibrary={onLibrary}
            disabled={task.busy || mustRefresh || pending || isProcessing(selected.status)}
            onAccepted={refresh}
          />
        </article>
      )}
    </section>
  )
}

function AudioUpload({
  scope,
  onDenied,
  onUploaded,
  disabled,
}: {
  scope: Scope
  onDenied: CaptureDenial
  onUploaded: (recording: RecordingDto) => void
  disabled: boolean
}) {
  const [file, setFile] = useState<File | null>(null)
  const [fromUpload, setFromUpload] = useState(false)
  const [consent, setConsent] = useState(false)
  const [preview, setPreview] = useState('')
  const [validation, setValidation] = useState('')
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  useUnsavedWarning(file !== null)
  useEffect(() => {
    if (!file || !fromUpload) return
    const url = URL.createObjectURL(file)
    setPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [file, fromUpload])
  function choose(candidate: File | undefined, uploaded: boolean) {
    setPreview('')
    setConsent(false)
    setValidation('')
    setFile(null)
    if (!candidate) return
    if (!/\.(wav|mp3|webm|ogg|mp4|flac)$/i.test(candidate.name)) {
      setValidation('Choose a WAV, MP3, WEBM, OGG, MP4, or FLAC audio file.')
      return
    }
    if (candidate.size < 12 || candidate.size > maximumBytes) {
      setValidation(
        'Audio must be between 12 bytes and 20 MB (20 MiB). Choose a different file or use text.',
      )
      return
    }
    setFile(candidate)
    setFromUpload(uploaded)
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!file || !consent) return
    void task.run(() => api.uploadRecording(scope, file, consent, signal()), onUploaded)
  }
  return (
    <section className="panel stack" aria-label="New private audio">
      <VoiceRecorder
        onRecorded={(recording) => choose(recording, false)}
        disabled={disabled || task.busy}
      />
      <form className="stack" onSubmit={submit} aria-label="Upload private audio">
        <fieldset className="capture-fieldset stack" disabled={disabled || task.busy}>
          <Field
            label="Or choose an existing audio file"
            hint="WAV, MP3, WEBM, OGG, MP4, FLAC · 20 MB (20 MiB) maximum. The server validates the actual audio, not just the name."
          >
            {(id) => (
              <input
                id={id}
                type="file"
                accept=".wav,.mp3,.webm,.ogg,.mp4,.flac"
                onChange={(event) => choose(event.target.files?.[0], true)}
              />
            )}
          </Field>
          {file && <p className="capture-file-name">Ready for review, not uploaded: {file.name}</p>}
          {file && fromUpload && preview && (
            <audio controls src={preview} aria-label="Selected audio file preview" />
          )}
          {validation && <p role="alert">{validation}</p>}
          <p className="subtle">
            Upload saves private audio on the server. Transcription is a separate explicit action.
            Configured external speech providers may process this audio; deterministic local mode
            recognizes only its known labelled fixture and otherwise requires your manual
            transcript.
          </p>
          <label className="check-label">
            <input
              type="checkbox"
              checked={consent}
              onChange={(event) => setConsent(event.target.checked)}
            />
            I consent to upload this audio privately and to processing by the configured speech
            provider.
          </label>
          <button type="submit" className="button primary" disabled={!file || !consent}>
            Upload reviewed audio
          </button>
        </fieldset>
      </form>
      <TaskFeedback {...task} />
    </section>
  )
}

function TranscriptReview({
  recording,
  scope,
  onUpdated,
  onDenied,
  onLibrary,
  disabled,
  onAccepted,
}: {
  recording: RecordingDto
  scope: Scope
  onUpdated: (recording: RecordingDto) => void
  onDenied: CaptureDenial
  onLibrary: () => void
  disabled: boolean
  onAccepted: () => void
}) {
  const [transcript, setTranscript] = useState(recording.transcript ?? '')
  const [baseTranscript, setBaseTranscript] = useState(recording.transcript ?? '')
  const [topic, setTopic] = useState('')
  const [context, setContext] = useState('')
  const [sourceDate, setSourceDate] = useState(today)
  const [accepted, setAccepted] = useState<InsightDto | null>(null)
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  const dirty = transcript !== baseTranscript
  const serverTranscript = recording.transcript ?? ''
  const serverChanged = dirty && baseTranscript !== serverTranscript
  const alreadyAccepted = recording.status === 'accepted' || accepted !== null
  useUnsavedWarning(dirty && !alreadyAccepted)
  useEffect(() => {
    if (!dirty) {
      setTranscript(serverTranscript)
      setBaseTranscript(serverTranscript)
    }
  }, [serverTranscript])
  function correct(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!transcript.trim() || serverChanged) return
    void task.run(
      () =>
        api.correctTranscript(
          scope,
          recording.id,
          { expectedVersion: recording.version, transcript },
          signal(),
        ),
      (updated) => {
        onUpdated(updated)
        setBaseTranscript(updated.transcript ?? '')
        setTranscript(updated.transcript ?? '')
        task.setMessage(
          'Corrected transcript saved privately on the server. It has not been accepted into Library.',
        )
      },
    )
  }
  function accept(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (alreadyAccepted || transcript !== serverTranscript || recording.status !== 'corrected')
      return
    void task.run(
      () =>
        api.acceptRecording(
          scope,
          recording.id,
          { expectedVersion: recording.version, topic, context, sourceDate: utcDate(sourceDate) },
          signal(),
        ),
      (insight) => {
        setAccepted(insight)
        onAccepted()
      },
    )
  }
  return (
    <section className="stack" aria-labelledby="transcript-review-heading">
      <h3 id="transcript-review-heading">Correct & review the private transcript</h3>
      <TaskFeedback {...task} />
      {alreadyAccepted ? (
        <AcceptedCapture insight={accepted} onLibrary={onLibrary} />
      ) : (
        <>
          {serverChanged && (
            <Notice tone="warning">
              <strong>The server transcript changed while you were editing.</strong>
              <p>
                Your correction is kept. Compare the current server transcript before choosing a
                revision.
              </p>
              <Field label="Current server transcript">
                {(id) => <textarea id={id} rows={4} readOnly value={serverTranscript} />}
              </Field>
              <div className="actions">
                <button
                  type="button"
                  className="button secondary"
                  disabled={disabled || task.busy}
                  onClick={() => {
                    setTranscript(serverTranscript)
                    setBaseTranscript(serverTranscript)
                  }}
                >
                  Use server transcript
                </button>
                <button
                  type="button"
                  className="button secondary"
                  disabled={disabled || task.busy}
                  onClick={() => setBaseTranscript(serverTranscript)}
                >
                  Keep my correction against this revision
                </button>
              </div>
            </Notice>
          )}
          <form className="stack" onSubmit={correct} aria-label="Correct private transcript">
            <fieldset disabled={disabled || task.busy} className="capture-fieldset stack">
              <Field
                label="Reviewed recording transcript"
                hint="Type a manual transcript or correct provider output. Saving confirms review, not public clearance."
              >
                {(id) => (
                  <textarea
                    id={id}
                    rows={7}
                    value={transcript}
                    maxLength={50000}
                    onChange={(event) => setTranscript(event.target.value)}
                    required
                  />
                )}
              </Field>
              <button
                type="submit"
                className="button secondary"
                disabled={!transcript.trim() || serverChanged}
              >
                Save reviewed transcript
              </button>
            </fieldset>
          </form>
          <form className="stack" onSubmit={accept} aria-label="Accept reviewed recording">
            <fieldset disabled={disabled || task.busy} className="capture-fieldset stack">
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
              <p className="subtle">
                Save the reviewed transcript first. Acceptance is single-use and creates one private
                insight.
              </p>
              <button
                type="submit"
                className="button primary"
                disabled={
                  recording.status !== 'corrected' ||
                  transcript !== serverTranscript ||
                  !serverTranscript.trim() ||
                  !topic.trim()
                }
              >
                Accept saved transcript as private insight
              </button>
            </fieldset>
          </form>
        </>
      )}
    </section>
  )
}

function ProcessingJob({
  job,
  scope,
  onUpdated,
  refreshRecordings,
  onDenied,
  disabled,
  onCommandStarted,
}: {
  job: JobDto
  scope: Scope
  onUpdated: (job: JobDto) => void
  refreshRecordings: (signal: AbortSignal) => Promise<void>
  onDenied: CaptureDenial
  disabled: boolean
  onCommandStarted: () => void
}) {
  const task = useCaptureTask(onDenied)
  const signal = useCaptureSignal()
  const [pollError, setPollError] = useState<unknown>(null)
  const [pollState, setPollState] = useState<'watching' | 'hidden' | 'stopped'>('watching')
  const [cycle, setCycle] = useState(0)
  const [checking, setChecking] = useState(false)
  const retryKey = useRef<{ version: JobDto['version']; value: string } | null>(null)
  const callbacks = useRef({ onUpdated, refreshRecordings })
  callbacks.current = { onUpdated, refreshRecordings }
  const phase = jobPhase(job)
  const pending = isProcessing(phase)
  useCaptureDenial(pollError, onDenied)

  useEffect(() => {
    if (!pending) return
    const controller = new AbortController()
    let remaining = pollLimit
    let timer: number | undefined
    let inFlight = false
    let halted = false
    setChecking(false)
    setPollError(null)
    function schedule() {
      if (controller.signal.aborted || remaining === 0 || halted) return
      if (document.visibilityState === 'hidden') {
        setPollState('hidden')
        return
      }
      setPollState('watching')
      timer = window.setTimeout(() => void poll(), pollInterval)
    }
    async function poll() {
      if (controller.signal.aborted || inFlight) return
      timer = undefined
      inFlight = true
      setChecking(true)
      try {
        const updated = await api.job(scope, job.id, controller.signal)
        if (controller.signal.aborted) return
        const stillPending = isProcessing(jobPhase(updated))
        // Refresh resource versions BEFORE announcing a terminal job result.
        if (!stillPending) await callbacks.current.refreshRecordings(controller.signal)
        if (controller.signal.aborted) return
        callbacks.current.onUpdated(updated)
        remaining -= 1
        if (stillPending && remaining > 0) schedule()
        else setPollState('stopped')
      } catch (error) {
        if (!controller.signal.aborted) {
          setPollError(error)
          setPollState('stopped')
          halted = true
        }
      } finally {
        inFlight = false
        if (!controller.signal.aborted) setChecking(false)
      }
    }
    function visibility() {
      if (timer !== undefined) window.clearTimeout(timer)
      timer = undefined
      if (!inFlight) schedule()
    }
    document.addEventListener('visibilitychange', visibility)
    schedule()
    return () => {
      controller.abort()
      if (timer !== undefined) window.clearTimeout(timer)
      document.removeEventListener('visibilitychange', visibility)
    }
  }, [scope.workspaceId, scope.executiveId, job.id, pending, cycle])

  function refresh() {
    setPollError(null)
    void task.run(
      async () => {
        const updated = await api.job(scope, job.id, signal())
        await refreshRecordings(signal())
        return updated
      },
      (updated) => {
        onUpdated(updated)
        setChecking(false)
        setCycle((value) => value + 1)
      },
    )
  }
  function retry() {
    if (!retryKey.current || retryKey.current.version !== job.version)
      retryKey.current = { version: job.version, value: crypto.randomUUID() }
    const key = retryKey.current.value
    onCommandStarted()
    void task.run(
      async () => {
        const updated = await api.retryJob(
          scope,
          job.id,
          { expectedVersion: job.version },
          key,
          signal(),
        )
        await refreshRecordings(signal())
        return updated
      },
      (updated) => {
        onUpdated(updated)
        setCycle((value) => value + 1)
        task.setMessage('Server accepted the retry request. Processing has not yet succeeded.')
      },
    )
  }
  return (
    <section className="stack capture-job" aria-label="Transcription processing">
      <h3>Transcription processing</h3>
      <p role="status">
        Job state: <strong>{phase}</strong>
        {phase !== job.status && <> · server state: {job.status}</>}
        {' · '}attempts {job.attempts}/{job.maxAttempts}
      </p>
      <p className="meta">
        Provider: {job.provider} · revision {job.version} · job {job.id}
      </p>
      {job.nextAttemptAt && <p className="subtle">Next scheduled attempt: {job.nextAttemptAt}</p>}
      {job.errorCode && (
        <Notice tone="warning">
          <strong>
            {isProviderUnavailable(job.errorCode)
              ? 'Processing provider unavailable.'
              : 'Processing needs attention.'}
          </strong>
          <p>Server error: {job.errorCode}. No successful transcript is assumed.</p>
        </Notice>
      )}
      {phase === 'succeeded' && (
        <p>
          The job finished. Review the refreshed recording status and transcript; a finished job may
          require a manual transcript.
        </p>
      )}
      {phase === 'needsReconciliation' && (
        <Notice tone="danger">
          The external outcome is unknown. An operator must reconcile it before any resend.
          Automatic retry is unavailable.
        </Notice>
      )}
      {['failed', 'cancelled', 'invalidated'].includes(phase) && (
        <p>
          No new transcript is confirmed. Refresh the recording or use the manual transcript path
          when the server permits.
        </p>
      )}
      {pending && (
        <p className="subtle">
          {pollState === 'hidden'
            ? 'Automatic refresh is paused while this page is hidden.'
            : pollState === 'stopped'
              ? 'Automatic refresh stopped after a bounded check or error. Use Refresh processing status to continue.'
              : checking
                ? 'Checking server processing status…'
                : 'Checking every two seconds, for at most 12 checks. Hidden pages pause checks.'}
        </p>
      )}
      <ErrorNotice error={pollError} />
      <TaskFeedback {...task} />
      <div className="actions">
        <button
          type="button"
          className="button secondary"
          disabled={disabled || task.busy || checking}
          onClick={refresh}
        >
          Refresh processing status
        </button>
        {phase === 'failed' &&
          !isProviderUnavailable(job.errorCode) &&
          Number(job.attempts) < Number(job.maxAttempts) && (
            <button
              type="button"
              className="button secondary"
              disabled={disabled || task.busy}
              onClick={retry}
            >
              Request processing retry
            </button>
          )}
      </div>
      <p className="subtle">
        Retry is explicit. The server rechecks recoverability, attempt limits, permissions, and the
        current job revision.
      </p>
    </section>
  )
}
