import { useEffect, useRef, useState } from 'react'
import { Notice } from './ui'

const maximumBytes = 20 * 1024 * 1024
const maximumSeconds = 300

export function VoiceRecorder({
  onRecorded,
  onStart,
  disabled = false,
}: {
  onRecorded: (file: File) => void
  onStart?: () => void
  disabled?: boolean
}) {
  const [consent, setConsent] = useState(false)
  const [state, setState] = useState<'idle' | 'requesting' | 'recording' | 'paused' | 'ready'>(
    'idle',
  )
  const [error, setError] = useState('')
  const [seconds, setSeconds] = useState(0)
  const [preview, setPreview] = useState('')
  const recorder = useRef<MediaRecorder | null>(null)
  const stream = useRef<MediaStream | null>(null)
  const chunks = useRef<Blob[]>([])
  const byteCount = useRef(0)
  const abandoned = useRef(false)
  const mounted = useRef(true)
  const onRecordedRef = useRef(onRecorded)
  onRecordedRef.current = onRecorded
  const available =
    typeof MediaRecorder !== 'undefined' &&
    typeof navigator.mediaDevices?.getUserMedia === 'function'

  function releaseMicrophone() {
    stream.current?.getTracks().forEach((track) => track.stop())
    stream.current = null
  }

  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
      abandoned.current = true
      if (recorder.current?.state !== 'inactive') recorder.current?.stop()
      releaseMicrophone()
      chunks.current = []
    }
  }, [])
  useEffect(() => {
    if (!preview) return
    return () => URL.revokeObjectURL(preview)
  }, [preview])
  useEffect(() => {
    if (state !== 'recording') return
    const timer = window.setInterval(() => setSeconds((value) => value + 1), 1000)
    return () => window.clearInterval(timer)
  }, [state])
  useEffect(() => {
    if (seconds >= maximumSeconds && recorder.current?.state === 'recording')
      recorder.current.stop()
  }, [seconds])

  async function start() {
    if (!available || !consent || disabled || state === 'requesting') return
    onStart?.()
    setError('')
    setState('requesting')
    setPreview('')
    abandoned.current = false
    chunks.current = []
    byteCount.current = 0
    try {
      const acquired = await navigator.mediaDevices.getUserMedia({ audio: true, video: false })
      if (!mounted.current || abandoned.current) {
        acquired.getTracks().forEach((track) => track.stop())
        return
      }
      stream.current = acquired
      const mimeType = ['audio/webm;codecs=opus', 'audio/ogg;codecs=opus', 'audio/mp4'].find(
        (type) => MediaRecorder.isTypeSupported(type),
      )
      const next = new MediaRecorder(acquired, mimeType ? { mimeType } : undefined)
      recorder.current = next
      next.ondataavailable = (event) => {
        if (abandoned.current || event.data.size === 0) return
        byteCount.current += event.data.size
        if (byteCount.current > maximumBytes) {
          abandoned.current = true
          chunks.current = []
          if (mounted.current)
            setError('Recording exceeded 20 MB. Record a shorter note or use text.')
          if (next.state !== 'inactive') next.stop()
          return
        }
        chunks.current.push(event.data)
      }
      next.onerror = () => {
        abandoned.current = true
        chunks.current = []
        releaseMicrophone()
        if (mounted.current) {
          setState('idle')
          setError(
            'The browser could not finish recording. No audio was uploaded. Retry or use text.',
          )
        }
      }
      next.onstop = () => {
        releaseMicrophone()
        if (!mounted.current) return
        if (abandoned.current) {
          setState('idle')
          return
        }
        const type = next.mimeType || chunks.current[0]?.type
        if (!type || chunks.current.length === 0 || byteCount.current < 12) {
          setState('idle')
          setError('The recording is empty or has no supported media type. Retry or use text.')
          return
        }
        const extension = type.includes('ogg') ? 'ogg' : type.includes('mp4') ? 'mp4' : 'webm'
        const file = new File(chunks.current, `private-voice-note.${extension}`, { type })
        chunks.current = []
        setPreview(URL.createObjectURL(file))
        setState('ready')
        onRecordedRef.current(file)
      }
      next.start(1000)
      setSeconds(0)
      setState('recording')
    } catch (cause) {
      releaseMicrophone()
      if (!mounted.current) return
      setState('idle')
      setError(
        cause instanceof DOMException && cause.name === 'NotAllowedError'
          ? 'Microphone permission was denied. Allow it in your browser or use the equivalent text path.'
          : 'Microphone recording is unavailable. No audio was uploaded. Check your device or use text.',
      )
    }
  }

  function stop() {
    if (recorder.current && recorder.current.state !== 'inactive') recorder.current.stop()
  }
  function pauseOrResume() {
    const current = recorder.current
    if (!current) return
    if (current.state === 'recording') {
      current.pause()
      setState('paused')
    } else if (current.state === 'paused') {
      current.resume()
      setState('recording')
    }
  }
  const capturing = state === 'recording' || state === 'paused'
  return (
    <section className="stack" aria-labelledby="voice-recorder-heading">
      <h3 id="voice-recorder-heading">Private voice note</h3>
      <p className="subtle">
        Review before upload. Maximum five minutes or 20 MB. Audio stays in this page until you
        explicitly upload it; transcription and any external processing use the provider shown by
        the server.
      </p>
      {!available && (
        <Notice tone="warning">
          Recording is not supported in this browser. Upload an existing audio file or use text.
        </Notice>
      )}
      <label className="check-label">
        <input
          type="checkbox"
          checked={consent}
          disabled={capturing || state === 'requesting' || disabled}
          onChange={(event) => setConsent(event.target.checked)}
        />
        I consent to capture audio for private review. Upload and provider processing are separate
        explicit actions.
      </label>
      <div className="actions">
        <button
          type="button"
          className="button primary"
          disabled={!available || !consent || capturing || state === 'requesting' || disabled}
          onClick={() => void start()}
        >
          {state === 'requesting'
            ? 'Requesting microphone…'
            : state === 'ready'
              ? 'Record again'
              : 'Start recording'}
        </button>
        {capturing && (
          <>
            <button type="button" className="button secondary" onClick={pauseOrResume}>
              {state === 'paused' ? 'Resume recording' : 'Pause recording'}
            </button>
            <button type="button" className="button secondary" onClick={stop}>
              Stop & review recording
            </button>
          </>
        )}
      </div>
      <p role="status">
        {state === 'recording'
          ? 'Recording'
          : state === 'paused'
            ? 'Paused'
            : state === 'ready'
              ? 'Ready for review, not uploaded'
              : 'Not recording'}
        {' · '}
        {Math.floor(seconds / 60)}:{String(seconds % 60).padStart(2, '0')}
      </p>
      {preview && <audio controls src={preview} aria-label="Private voice note preview" />}
      {error && <p role="alert">{error}</p>}
    </section>
  )
}
