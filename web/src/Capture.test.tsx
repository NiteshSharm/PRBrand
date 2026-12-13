import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, type InterviewDto, type JobDto, type RecordingDto } from './api'
import { App } from './App'
import { CapturePage } from './Capture'
import { job, recording, interview, completedInterview } from './test/capture-fixtures'
import {
  editorCapabilities,
  executive,
  executivePath,
  ids,
  insight,
  ownerSession,
  scope,
  workspace,
} from './test/fixtures'
import { json, mockApi, problem, unexpected, type TestRequest } from './test/server'

type CaptureHandler = (request: TestRequest) => Response | Promise<Response> | undefined
function serve(handler: CaptureHandler = () => undefined) {
  return mockApi((request) => {
    if (request.url === '/api/session') return json(ownerSession)
    const response = handler(request)
    if (response !== undefined) return response
    if (request.method === 'GET' && /\/(interviews|recordings|jobs)$/.test(request.url))
      return json([])
    return unexpected(request)
  })
}
async function openCapture(handler?: CaptureHandler) {
  const requests = serve(handler)
  await api.session()
  const navigate = vi.fn()
  const view = render(
    <CapturePage
      executive={executive}
      scope={scope}
      providers={ownerSession.providers}
      navigate={navigate}
    />,
  )
  return { requests, navigate, ...view }
}
function installPreviews() {
  const create = vi.fn(() => 'blob:synthetic-memory-only')
  const revoke = vi.fn()
  Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: create })
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revoke })
  return { create, revoke }
}
async function chooseAudio() {
  const user = userEvent.setup({ delay: null })
  await user.click(screen.getByRole('button', { name: 'Voice note / audio upload' }))
  return user
}
async function selectRecording() {
  const user = await chooseAudio()
  await user.selectOptions(await screen.findByLabelText('Saved private recording'), recording.id)
  return user
}
function deferred<T>() {
  let resolve: (value: T) => void = () => {
    throw new Error('Deferred resolver not initialized')
  }
  const promise = new Promise<T>((complete) => {
    resolve = complete
  })
  return { promise, resolve }
}

// Only a MediaRecorder test double: no real recording or Speech is verified.
class CaptureRecorderFixture {
  static isTypeSupported(type: string) {
    return type.startsWith('audio/webm')
  }
  state: RecordingState = 'inactive'
  mimeType = 'audio/webm;codecs=opus'
  ondataavailable: ((event: { data: Blob }) => void) | null = null
  onstop: (() => void) | null = null
  onerror: (() => void) | null = null
  start() {
    this.state = 'recording'
  }
  pause() {
    this.state = 'paused'
  }
  resume() {
    this.state = 'recording'
  }
  stop() {
    this.state = 'inactive'
    this.ondataavailable?.({
      data: new Blob(['synthetic-browser-capture-only'], { type: this.mimeType }),
    })
    this.onstop?.()
  }
}

afterEach(() => {
  vi.useRealTimers()
})

describe('private Capture authorization and navigation', () => {
  it.each([
    ['Editor', editorCapabilities],
    ['Admin', { ...editorCapabilities, draft: false }],
    [
      'private-reference reader',
      { ...editorCapabilities, readPrivate: true, internalReference: true },
    ],
  ])('does not request private Capture endpoints for %s alone', (_role, capabilities) => {
    const requests = mockApi(unexpected)
    render(
      <CapturePage
        executive={{ ...executive, capabilities }}
        scope={scope}
        providers={[]}
        navigate={vi.fn()}
      />,
    )
    expect(screen.getByText('Capture is executive-private.')).toBeVisible()
    expect(
      screen.queryByRole('button', { name: 'Start private interview' }),
    ).not.toBeInTheDocument()
    expect(requests).toHaveLength(0)
  })

  it('opens Capture from the profile and primary navigation, retaining scope and unmounting on access refresh', async () => {
    const user = userEvent.setup({ delay: null })
    let revoked = false
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `/api/workspaces/${ids.workspace}/executives`)
        return json([
          { ...executive, capabilities: revoked ? editorCapabilities : executive.capabilities },
        ])
      if (request.url === `${executivePath}/interviews`) return json([completedInterview])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    await user.click(await screen.findByRole('button', { name: 'Start private capture →' }))
    await user.selectOptions(await screen.findByLabelText('Saved private interview'), interview.id)
    expect(await screen.findByLabelText('Corrected interview transcript')).toHaveValue(
      completedInterview.transcript,
    )
    expect(screen.getByLabelText('Active workspace')).toHaveValue(ids.workspace)
    expect(screen.getByLabelText('Active executive')).toHaveValue(ids.executive)
    expect(screen.getByRole('button', { name: /Capture Interview, voice & text/ })).toHaveAttribute(
      'aria-current',
      'page',
    )
    revoked = true
    await user.click(screen.getByRole('button', { name: 'Refresh access' }))
    expect(screen.queryByLabelText('Corrected interview transcript')).not.toBeInTheDocument()
    expect(await screen.findByText('Capture is executive-private.')).toBeVisible()
    expect(
      requests.filter((request) => request.url === `${executivePath}/interviews`),
    ).toHaveLength(1)
  })

  it('aborts an old-scope read and never renders its late private response in the next executive', async () => {
    const late = deferred<Response>()
    const otherScope = { ...scope, executiveId: ids.otherExecutive }
    const requests = serve((request) => {
      if (request.url === `${executivePath}/interviews`) return late.promise
      return undefined
    })
    const { rerender } = render(
      <CapturePage executive={executive} scope={scope} providers={[]} navigate={vi.fn()} />,
    )
    await waitFor(() => expect(requests).toHaveLength(1))
    rerender(
      <CapturePage
        executive={{ ...executive, id: ids.otherExecutive }}
        scope={otherScope}
        providers={[]}
        navigate={vi.fn()}
      />,
    )
    expect(requests[0]?.signal?.aborted).toBe(true)
    await act(async () => late.resolve(json([completedInterview])))
    expect(await screen.findByText('No interviews saved yet')).toBeVisible()
    expect(screen.queryByLabelText('Saved private interview')).not.toBeInTheDocument()
    expect(screen.queryByText(completedInterview.transcript)).not.toBeInTheDocument()
  })

  it('aborts an in-flight acceptance on workspace switch and does not announce late success', async () => {
    const user = userEvent.setup({ delay: null })
    const accepted = deferred<Response>()
    const requests = serve((request) => {
      if (request.url === `${executivePath}/interviews`) return json([completedInterview])
      if (request.url.endsWith('/accept')) return accepted.promise
      return undefined
    })
    await api.session()
    const navigate = vi.fn()
    const { rerender } = render(
      <CapturePage executive={executive} scope={scope} providers={[]} navigate={navigate} />,
    )
    await user.selectOptions(await screen.findByLabelText('Saved private interview'), interview.id)
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    await user.click(
      screen.getByRole('button', { name: 'Accept corrected interview as private insight' }),
    )
    const command = requests.find((request) => request.url.endsWith('/accept'))
    rerender(
      <CapturePage
        executive={{ ...executive, workspaceId: workspace.id, id: ids.foreignExecutive }}
        scope={{ workspaceId: ids.otherWorkspace, executiveId: ids.foreignExecutive }}
        providers={[]}
        navigate={navigate}
      />,
    )
    expect(command?.signal?.aborted).toBe(true)
    await act(async () => accepted.resolve(json(insight)))
    expect(await screen.findByText('No interviews saved yet')).toBeVisible()
    expect(screen.queryByText('Accepted into the private library.')).not.toBeInTheDocument()
    expect(screen.queryByDisplayValue(completedInterview.transcript)).not.toBeInTheDocument()
    expect(navigate).not.toHaveBeenCalled()
  })

  it('surfaces wrong-workspace denial without private fallback', async () => {
    await openCapture((request) =>
      request.url.endsWith('/interviews')
        ? problem(404, 'notFound', 'This workspace is not available.')
        : undefined,
    )
    expect(await screen.findByRole('alert')).toHaveTextContent('This workspace is not available.')
    await screen.findByText(/Capture content has been hidden/)
    expect(screen.queryByLabelText('Saved private interview')).not.toBeInTheDocument()
  })
})

describe('guided interview with explicit private acceptance', () => {
  it('offers saved HTTPS references to Intelligence without fetching them from Capture', async () => {
    const user = userEvent.setup({ delay: null })
    const onWebsiteReference = vi.fn()
    const requests = serve((request) => {
      if (request.url === `${executivePath}/interviews`)
        return json([
          {
            ...completedInterview,
            turns: [
              {
                questionIndex: 0,
                question: 'Reference?',
                answer: 'See https://www.haritikagroup.com/ for background.',
              },
            ],
          },
        ])
      return undefined
    })
    await api.session()
    render(
      <CapturePage
        executive={executive}
        scope={scope}
        providers={[]}
        navigate={vi.fn()}
        onWebsiteReference={onWebsiteReference}
      />,
    )
    await user.selectOptions(await screen.findByLabelText('Saved private interview'), interview.id)
    await user.click(await screen.findByRole('button', { name: 'Add in Intelligence →' }))
    expect(onWebsiteReference).toHaveBeenCalledWith('https://www.haritikagroup.com/')
    expect(requests.every((request) => request.url.startsWith('/api/'))).toBe(true)
  })

  it('saves before advancing, follows dynamic questions, persists pause/resume, then accepts only the corrected transcript', async () => {
    const user = userEvent.setup({ delay: null })
    const firstTurn = deferred<Response>()
    let current: InterviewDto = interview
    let first = true
    const { requests, navigate } = await openCapture((request) => {
      if (request.url.endsWith('/interviews')) {
        return request.method === 'GET'
          ? json(current === interview ? [] : [current])
          : json(current)
      }
      if (request.url.endsWith('/turns')) {
        if (first) {
          first = false
          return firstTurn.promise
        }
        current = {
          ...current,
          version: 5,
          currentQuestionIndex: 2,
          turns: [
            ...current.turns,
            {
              questionIndex: 1,
              question: 'DYNAMIC FOLLOW-UP FROM SERVER?',
              answer: 'Second private answer.',
            },
          ],
          transcript: 'Two saved private answers.',
        }
        return json(current)
      }
      if (request.url.endsWith('/state')) {
        const action =
          typeof request.body === 'object' && request.body !== null && 'action' in request.body
            ? request.body.action
            : ''
        if (action === 'pause') current = { ...current, status: 'paused', version: 3 }
        if (action === 'resume') current = { ...current, status: 'active', version: 4 }
        if (action === 'complete')
          current = { ...completedInterview, transcript: current.transcript }
        return json(current)
      }
      if (request.url.endsWith('/accept'))
        return json({ ...insight, text: 'My corrected, private meaning.' })
      return undefined
    })
    expect(screen.getByRole('button', { name: 'Start private interview' })).toBeDisabled()
    await user.click(
      screen.getByLabelText(
        'I consent to private interview processing by the configured provider.',
      ),
    )
    await user.click(screen.getByRole('button', { name: 'Start private interview' }))
    expect(await screen.findByRole('heading', { name: interview.questions[0] ?? '' })).toBeVisible()
    await user.type(screen.getByLabelText('Your answer'), 'First private answer.')
    await user.click(screen.getByRole('button', { name: 'Save answer & continue' }))
    expect(screen.getByRole('heading', { name: interview.questions[0] ?? '' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Save answer & continue' })).toBeDisabled()
    expect(screen.queryByText('DYNAMIC FOLLOW-UP FROM SERVER?')).not.toBeInTheDocument()
    current = {
      ...interview,
      version: 2,
      currentQuestionIndex: 1,
      questions: [
        interview.questions[0] ?? '',
        'DYNAMIC FOLLOW-UP FROM SERVER?',
        'A later question',
      ],
      turns: [
        {
          questionIndex: 0,
          question: interview.questions[0] ?? '',
          answer: 'First private answer.',
        },
      ],
      transcript: 'First saved private answer.',
    }
    await act(async () => firstTurn.resolve(json(current)))
    expect(
      await screen.findByRole('heading', { name: 'DYNAMIC FOLLOW-UP FROM SERVER?' }),
    ).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Pause interview' }))
    expect(await screen.findByRole('button', { name: 'Resume interview' })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Refresh interviews' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Resume interview' })).toBeEnabled(),
    )
    await user.click(screen.getByRole('button', { name: 'Resume interview' }))
    await user.type(screen.getByLabelText('Your answer'), 'Second private answer.')
    await user.click(screen.getByRole('button', { name: 'Save answer & continue' }))
    await user.click(await screen.findByRole('button', { name: 'Complete interview & review' }))
    const transcript = await screen.findByLabelText('Corrected interview transcript')
    expect(screen.getByText(completedInterview.suggestedInsight ?? '')).toBeVisible()
    expect(screen.getByText(completedInterview.suggestedPositioning ?? '')).toBeVisible()
    expect(requests.some((request) => request.url.endsWith('/accept'))).toBe(false)
    await user.clear(transcript)
    await user.type(transcript, 'My corrected, private meaning.')
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    await user.type(screen.getByLabelText('Private context'), 'Private interview context.')
    await user.click(
      screen.getByRole('button', { name: 'Accept corrected interview as private insight' }),
    )
    expect(await screen.findByText('Accepted into the private library.')).toBeVisible()
    expect(
      requests.filter((request) => request.url.endsWith('/turns')).map((request) => request.body),
    ).toEqual([
      { expectedVersion: 1, questionIndex: 0, answer: 'First private answer.' },
      { expectedVersion: 4, questionIndex: 1, answer: 'Second private answer.' },
    ])
    expect(
      requests.filter((request) => request.url.endsWith('/state')).map((request) => request.body),
    ).toEqual([
      { expectedVersion: 2, action: 'pause' },
      { expectedVersion: 3, action: 'resume' },
      { expectedVersion: 5, action: 'complete' },
    ])
    expect(requests.find((request) => request.url.endsWith('/accept'))?.body).toEqual({
      expectedVersion: 6,
      correctedTranscript: 'My corrected, private meaning.',
      topic: 'Strategy',
      context: 'Private interview context.',
    })
    expect(
      requests.some(
        (request) => /\/excerpts|\/drafts/.test(request.url) || request.method === 'PUT',
      ),
    ).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Open private Library' }))
    expect(navigate).toHaveBeenCalledWith('library')
  })

  it.each([
    ['staleVersion', 'This interview changed in another session.'],
    ['invalidTransition', 'This completed interview was already accepted once.'],
  ])('keeps corrections and shows %s instead of optimistic acceptance', async (code, detail) => {
    const user = userEvent.setup({ delay: null })
    await openCapture((request) => {
      if (request.url.endsWith('/interviews')) return json([completedInterview])
      if (request.url.endsWith('/accept')) return problem(409, code, detail)
      return undefined
    })
    await user.selectOptions(await screen.findByLabelText('Saved private interview'), interview.id)
    await user.type(screen.getByLabelText('Corrected interview transcript'), ' My correction.')
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    await user.click(
      screen.getByRole('button', { name: 'Accept corrected interview as private insight' }),
    )
    expect(await screen.findByRole('alert')).toHaveTextContent(detail)
    expect(screen.getByLabelText('Corrected interview transcript')).toHaveValue(
      `${completedInterview.transcript} My correction.`,
    )
    expect(screen.queryByText('Accepted into the private library.')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Open private Library' })).not.toBeInTheDocument()
  })

  it('offers the equivalent direct text path without provider calls or private browser persistence', async () => {
    const local = vi.spyOn(Storage.prototype, 'setItem')
    const user = userEvent.setup({ delay: null })
    const { requests } = await openCapture((request) =>
      request.url.endsWith('/insights') ? json(insight) : undefined,
    )
    await user.click(screen.getByRole('button', { name: 'Write an insight' }))
    await user.type(screen.getByLabelText('Private insight'), 'My private opinion.')
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    expect(screen.getByRole('button', { name: 'Save private insight' })).toBeDisabled()
    await user.click(screen.getByLabelText(/I consent to save this reviewed text privately/))
    await user.click(screen.getByRole('button', { name: 'Save private insight' }))
    expect(await screen.findByText('Accepted into the private library.')).toBeVisible()
    expect(
      requests.filter((request) => request.method !== 'GET').map((request) => request.url),
    ).toEqual([`${executivePath}/insights`])
    expect(local).not.toHaveBeenCalled()
  })
})

describe('audio upload, jobs, manual correction and exact resource revisions', () => {
  it('reuses the existing recorder File callback without automatically uploading or processing it', async () => {
    const { revoke } = installPreviews()
    const stop = vi.fn()
    vi.stubGlobal('MediaRecorder', CaptureRecorderFixture)
    vi.stubGlobal('navigator', {
      mediaDevices: { getUserMedia: vi.fn().mockResolvedValue({ getTracks: () => [{ stop }] }) },
    })
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings') && request.method === 'POST')
        return json({
          ...recording,
          fileName: 'private-voice-note.webm',
          contentType: 'audio/webm',
        })
      return undefined
    })
    fireEvent.click(screen.getByRole('button', { name: 'Voice note / audio upload' }))
    fireEvent.click(screen.getByLabelText(/^I consent to capture audio/))
    fireEvent.click(screen.getByRole('button', { name: 'Start recording' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Stop & review recording' }))
    expect(await screen.findByLabelText('Private voice note preview')).toBeVisible()
    expect(stop).toHaveBeenCalledOnce()
    expect(requests.some((request) => request.method !== 'GET')).toBe(false)
    fireEvent.click(screen.getByLabelText(/I consent to upload this audio privately/))
    fireEvent.click(screen.getByRole('button', { name: 'Upload reviewed audio' }))
    expect(await screen.findByTestId('recording-state')).toHaveTextContent('uploaded')
    const upload = requests.find((request) => request.method === 'POST')
    expect(upload?.body).toBeInstanceOf(FormData)
    if (!(upload?.body instanceof FormData))
      throw new Error('Expected actual multipart File callback')
    const file = upload.body.get('file')
    if (!(file instanceof File)) throw new Error('Expected actual recorded File')
    expect(file.name).toBe('private-voice-note.webm')
    expect(file.type).toBe('audio/webm;codecs=opus')
    await waitFor(() => expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only'))
    expect(requests.some((request) => request.url.endsWith('/transcribe'))).toBe(false)
  })

  it('uploads multipart explicitly, handles arbitrary audio without fake words, and chains the refreshed version into correction and acceptance', async () => {
    const { revoke } = installPreviews()
    let current: RecordingDto = recording
    let currentJob: JobDto = job
    const { requests } = await openCapture((request) => {
      if (request.url === `${executivePath}/recordings`)
        return json(request.method === 'GET' ? (current === recording ? [] : [current]) : recording)
      if (request.url.endsWith('/transcribe')) {
        current = { ...recording, version: 3, status: 'queued' }
        return json(currentJob, 202)
      }
      if (request.url.endsWith(`/jobs/${job.id}`)) {
        current = { ...recording, version: 8, status: 'manualTranscriptRequired' }
        currentJob = { ...job, status: 'succeeded', version: 4, attempts: 1 }
        return json(currentJob)
      }
      if (request.url.endsWith('/transcript')) {
        current = {
          ...current,
          transcript: 'My manually reviewed transcript.',
          status: 'corrected',
          version: 9,
        }
        return json(current)
      }
      if (request.url.endsWith('/accept')) return json({ ...insight, text: current.transcript })
      return undefined
    })
    const user = await chooseAudio()
    await user.upload(
      screen.getByLabelText('Or choose an existing audio file'),
      new File(['synthetic-arbitrary-audio'], recording.fileName, { type: 'audio/wav' }),
    )
    expect(screen.getByLabelText('Selected audio file preview')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Upload reviewed audio' })).toBeDisabled()
    expect(requests.some((request) => request.method === 'POST')).toBe(false)
    await user.click(screen.getByLabelText(/I consent to upload this audio privately/))
    await user.click(screen.getByRole('button', { name: 'Upload reviewed audio' }))
    expect(await screen.findByTestId('recording-state')).toHaveTextContent('uploaded · revision 2')
    expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only')
    expect(screen.queryByLabelText('Selected audio file preview')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Transcribe saved audio' }))
    expect(await screen.findByText(/Job state:/)).toHaveTextContent('queued')
    await user.click(screen.getByRole('button', { name: 'Refresh processing status' }))
    expect(await screen.findByText('Manual transcript required.')).toBeVisible()
    expect(screen.getByLabelText('Reviewed recording transcript')).toHaveValue('')
    expect(screen.getByTestId('recording-state')).toHaveTextContent('revision 8')
    await user.type(
      screen.getByLabelText('Reviewed recording transcript'),
      'My manually reviewed transcript.',
    )
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    expect(
      screen.getByRole('button', { name: 'Accept saved transcript as private insight' }),
    ).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Save reviewed transcript' }))
    await waitFor(() =>
      expect(screen.getByTestId('recording-state')).toHaveTextContent('revision 9'),
    )
    await user.click(
      screen.getByRole('button', { name: 'Accept saved transcript as private insight' }),
    )
    expect(await screen.findByText('Accepted into the private library.')).toBeVisible()
    expect(requests.find((request) => request.url.endsWith('/transcript'))?.body).toEqual({
      expectedVersion: 8,
      transcript: 'My manually reviewed transcript.',
    })
    expect(requests.find((request) => request.url.endsWith('/accept'))?.body).toMatchObject({
      expectedVersion: 9,
      topic: 'Strategy',
    })
    const upload = requests.find(
      (request) => request.url.endsWith('/recordings') && request.method === 'POST',
    )
    expect(upload?.body).toBeInstanceOf(FormData)
    expect(upload?.headers.has('Content-Type')).toBe(false)
    expect(upload?.headers.get('X-CSRF-TOKEN')).toBe(ownerSession.csrfToken)
    expect(requests.some((request) => /\/excerpts|\/drafts/.test(request.url))).toBe(false)
  })

  it('retries a failed job explicitly with its current version and a UUID, and surfaces an unconfigured provider without a fake transcript', async () => {
    let currentJob: JobDto = {
      ...job,
      status: 'failed',
      attempts: 1,
      version: 5,
      errorCode: 'speechRateLimited',
    }
    let currentRecording: RecordingDto = {
      ...recording,
      status: 'failed',
      errorCode: 'speechRateLimited',
      version: 6,
    }
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([currentRecording])
      if (request.url.endsWith('/jobs')) return json([currentJob])
      if (request.url.endsWith('/retry')) {
        currentJob = { ...currentJob, status: 'queued', errorCode: null, version: 6 }
        currentRecording = { ...currentRecording, status: 'queued', errorCode: null, version: 7 }
        return json(currentJob)
      }
      if (request.url.endsWith(`/jobs/${job.id}`)) {
        currentJob = {
          ...currentJob,
          status: 'failed',
          errorCode: 'speechNotConfigured',
          version: 7,
        }
        currentRecording = {
          ...currentRecording,
          status: 'failed',
          errorCode: 'speechNotConfigured',
          version: 8,
        }
        return json(currentJob)
      }
      return undefined
    })
    const user = await selectRecording()
    expect(await screen.findByText(/Server error: speechRateLimited/)).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Request processing retry' }))
    await waitFor(() => expect(screen.getByText(/Job state:/)).toHaveTextContent('queued'))
    const retry = requests.find((request) => request.url.endsWith('/retry'))
    expect(retry?.body).toEqual({ expectedVersion: 5 })
    expect(retry?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
    )
    await user.click(screen.getByRole('button', { name: 'Refresh processing status' }))
    expect(await screen.findByText('Processing provider unavailable.')).toBeVisible()
    expect(screen.getByLabelText('Reviewed recording transcript')).toHaveValue('')
    expect(
      screen.queryByRole('button', { name: 'Request processing retry' }),
    ).not.toBeInTheDocument()
    expect(screen.queryByText('Accepted into the private library.')).not.toBeInTheDocument()
    expect(screen.getByTestId('recording-state')).toHaveTextContent('revision 8')
  })

  it('shows enqueue unavailable errors, requires server refresh after an unconfirmed command and still permits manual text review', async () => {
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([recording])
      if (request.url.endsWith('/transcribe'))
        return problem(
          503,
          'speechNotConfigured',
          'The selected speech provider is not configured.',
        )
      return undefined
    })
    const user = await selectRecording()
    await user.click(screen.getByRole('button', { name: 'Transcribe saved audio' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('speechNotConfigured')
    expect(screen.getByLabelText('Reviewed recording transcript')).toBeDisabled()
    expect(screen.queryByText(/The server queued a transcription job/)).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Refresh recordings & jobs' }))
    await waitFor(() =>
      expect(screen.getByLabelText('Reviewed recording transcript')).toBeEnabled(),
    )
    expect(requests.filter((request) => request.url.endsWith('/transcribe'))).toHaveLength(1)
  })

  it('keeps stale corrections, makes changed server text review explicit, and never accepts unsaved transcript edits', async () => {
    let current: RecordingDto = {
      ...recording,
      status: 'corrected',
      transcript: 'Original server transcript',
      version: 4,
    }
    let stale = true
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([current])
      if (request.url.endsWith('/transcript')) {
        if (stale)
          return problem(409, 'staleVersion', 'Recording revision changed; refresh before saving.')
        current = { ...current, transcript: 'My retained correction', version: 6 }
        return json(current)
      }
      if (request.url.endsWith('/accept'))
        return problem(
          409,
          'transcriptReviewRequired',
          'This transcript was already accepted or is no longer reviewable.',
        )
      return undefined
    })
    const user = await selectRecording()
    const textarea = screen.getByLabelText('Reviewed recording transcript')
    await user.clear(textarea)
    await user.type(textarea, 'My retained correction')
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    expect(
      screen.getByRole('button', { name: 'Accept saved transcript as private insight' }),
    ).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Save reviewed transcript' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('This version is out of date.')
    expect(textarea).toHaveValue('My retained correction')
    current = { ...current, transcript: 'Changed by another authorized session', version: 5 }
    await user.click(screen.getByRole('button', { name: 'Refresh recordings & jobs' }))
    expect(await screen.findByLabelText('Current server transcript')).toHaveValue(
      current.transcript,
    )
    expect(textarea).toHaveValue('My retained correction')
    expect(screen.getByRole('button', { name: 'Save reviewed transcript' })).toBeDisabled()
    stale = false
    await user.click(
      screen.getByRole('button', { name: 'Keep my correction against this revision' }),
    )
    await user.click(screen.getByRole('button', { name: 'Save reviewed transcript' }))
    await waitFor(() =>
      expect(screen.getByTestId('recording-state')).toHaveTextContent('revision 6'),
    )
    expect(
      requests
        .filter((request) => request.url.endsWith('/transcript'))
        .map((request) => request.body),
    ).toEqual([
      { expectedVersion: 4, transcript: 'My retained correction' },
      { expectedVersion: 5, transcript: 'My retained correction' },
    ])
    await user.click(
      screen.getByRole('button', { name: 'Accept saved transcript as private insight' }),
    )
    expect(await screen.findByRole('alert')).toHaveTextContent('already accepted')
    expect(screen.queryByText('Accepted into the private library.')).not.toBeInTheDocument()
  })

  it('requires deletion confirmation, retains failed-delete state, then clears page audio and recording references only after server confirmation', async () => {
    const { revoke } = installPreviews()
    const confirm = vi.fn(() => false)
    vi.stubGlobal('confirm', confirm)
    let stale = true
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([recording])
      if (request.url.endsWith('/delete'))
        return stale
          ? problem(409, 'staleVersion', 'Reload the recording before deleting it.')
          : json({ deleted: true })
      return undefined
    })
    const user = await selectRecording()
    await user.upload(
      screen.getByLabelText('Or choose an existing audio file'),
      new File(['synthetic-audio-for-preview'], 'preview.wav', { type: 'audio/wav' }),
    )
    await user.click(screen.getByRole('button', { name: 'Delete private recording' }))
    expect(requests.some((request) => request.url.endsWith('/delete'))).toBe(false)
    confirm.mockReturnValue(true)
    await user.click(screen.getByRole('button', { name: 'Delete private recording' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Reload the recording before deleting it.',
    )
    expect(screen.getByLabelText('Selected audio file preview')).toBeVisible()
    expect(screen.queryByText(/Server confirmed recording deletion/)).not.toBeInTheDocument()
    stale = false
    await user.click(screen.getByRole('button', { name: 'Delete private recording' }))
    expect(await screen.findByText('No recordings saved yet')).toBeVisible()
    expect(screen.queryByLabelText('Selected audio file preview')).not.toBeInTheDocument()
    expect(
      screen.queryByRole('article', { name: 'Private recording review' }),
    ).not.toBeInTheDocument()
    expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only')
  })

  it('hides tombstoned capture and clears previews when physical deletion is pending, without claiming erasure success', async () => {
    const { revoke } = installPreviews()
    vi.stubGlobal(
      'confirm',
      vi.fn(() => true),
    )
    await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([recording])
      if (request.url.endsWith('/delete'))
        return problem(
          503,
          'audioPurgePending',
          'Capture is tombstoned and blocked. Physical audio deletion is pending operator/worker retry.',
        )
      return undefined
    })
    const user = await selectRecording()
    await user.upload(
      screen.getByLabelText('Or choose an existing audio file'),
      new File(['synthetic-preview-only'], 'private.wav', { type: 'audio/wav' }),
    )
    await user.click(screen.getByRole('button', { name: 'Delete private recording' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('audioPurgePending')
    expect(
      screen.queryByRole('article', { name: 'Private recording review' }),
    ).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Selected audio file preview')).not.toBeInTheDocument()
    expect(screen.queryByText(/Server confirmed recording deletion/)).not.toBeInTheDocument()
    expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only')
  })

  it('unmounts all private audio and transcript state when a saved correction is denied', async () => {
    const { revoke } = installPreviews()
    await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([recording])
      if (request.url.endsWith('/transcript'))
        return problem(403, 'capabilityDenied', 'Capture permission was removed.')
      return undefined
    })
    const user = await selectRecording()
    await user.upload(
      screen.getByLabelText('Or choose an existing audio file'),
      new File(['synthetic-preview-only'], 'private.wav', { type: 'audio/wav' }),
    )
    expect(await screen.findByLabelText('Selected audio file preview')).toBeVisible()
    await user.type(
      screen.getByLabelText('Reviewed recording transcript'),
      'PRIVATE CORRECTION BEFORE DENIAL',
    )
    await user.click(screen.getByRole('button', { name: 'Save reviewed transcript' }))
    expect(await screen.findByText(/Capture content has been hidden/)).toBeVisible()
    expect(screen.getByRole('alert')).toHaveTextContent('Capture permission was removed.')
    expect(screen.queryByLabelText('Saved private recording')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Reviewed recording transcript')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Selected audio file preview')).not.toBeInTheDocument()
    await waitFor(() => expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only'))
  })

  it('validates actual file size and supported extensions before any upload, and revokes unsaved previews on navigation', async () => {
    const { revoke } = installPreviews()
    const { requests, unmount } = await openCapture()
    await chooseAudio()
    const input = screen.getByLabelText('Or choose an existing audio file')
    fireEvent.change(input, {
      target: { files: [new File(['not audio text'], 'private.txt', { type: 'text/plain' })] },
    })
    expect(screen.getByRole('alert')).toHaveTextContent('Choose a WAV')
    const tooBig = new File(['synthetic-size-fixture'], 'large.wav', { type: 'audio/wav' })
    Object.defineProperty(tooBig, 'size', { value: 20 * 1024 * 1024 + 1 })
    fireEvent.change(input, { target: { files: [tooBig] } })
    expect(screen.getByRole('alert')).toHaveTextContent('20 MB')
    expect(screen.getByRole('button', { name: 'Upload reviewed audio' })).toBeDisabled()
    fireEvent.change(input, {
      target: {
        files: [new File(['synthetic-preview-only'], 'private.ogg', { type: 'audio/ogg' })],
      },
    })
    expect(screen.getByLabelText('Selected audio file preview')).toBeVisible()
    unmount()
    expect(revoke).toHaveBeenCalledWith('blob:synthetic-memory-only')
    expect(requests.some((request) => request.method !== 'GET')).toBe(false)
  })

  it('stops polling when hidden, bounds automatic checks, and leaves an explicit manual refresh path', async () => {
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([{ ...recording, status: 'queued' }])
      if (request.url.endsWith('/jobs')) return json([job])
      if (request.url.endsWith(`/jobs/${job.id}`)) return json(job)
      return undefined
    })
    await selectRecording()
    const processing = screen.getByRole('region', { name: 'Transcription processing' })
    expect(within(processing).getByText(/paused while this page is hidden/)).toBeVisible()
    vi.useFakeTimers()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000)
    })
    expect(requests.filter((request) => request.url.endsWith(`/jobs/${job.id}`))).toHaveLength(0)
    visibility.mockReturnValue('visible')
    fireEvent(document, new Event('visibilitychange'))
    for (let count = 0; count < 12; count += 1) {
      await act(async () => {
        await vi.advanceTimersByTimeAsync(2000)
      })
    }
    expect(requests.filter((request) => request.url.endsWith(`/jobs/${job.id}`))).toHaveLength(12)
    expect(within(processing).getByText(/Automatic refresh stopped/)).toBeVisible()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(60_000)
    })
    expect(requests.filter((request) => request.url.endsWith(`/jobs/${job.id}`))).toHaveLength(12)
    vi.useRealTimers()
    expect(
      within(processing).getByRole('button', { name: 'Refresh processing status' }),
    ).toBeEnabled()
  })

  it('stops automatic status checks after a server error, including visibility changes, with no claimed completion', async () => {
    const { requests } = await openCapture((request) => {
      if (request.url.endsWith('/recordings')) return json([{ ...recording, status: 'queued' }])
      if (request.url.endsWith('/jobs')) return json([job])
      if (request.url.endsWith(`/jobs/${job.id}`))
        return problem(503, 'jobStoreUnavailable', 'Processing status is temporarily unavailable.')
      return undefined
    })
    await selectRecording()
    expect(await screen.findByText(/Job state:/)).toBeVisible()
    vi.useFakeTimers()
    fireEvent(document, new Event('visibilitychange'))
    await act(async () => {
      await vi.advanceTimersByTimeAsync(2000)
    })
    expect(screen.getByRole('alert')).toHaveTextContent('jobStoreUnavailable')
    fireEvent(document, new Event('visibilitychange'))
    await act(async () => {
      await vi.advanceTimersByTimeAsync(20_000)
    })
    expect(requests.filter((request) => request.url.endsWith(`/jobs/${job.id}`))).toHaveLength(1)
    expect(screen.getByRole('button', { name: 'Refresh processing status' })).toBeEnabled()
    expect(screen.queryByText('The job finished.')).not.toBeInTheDocument()
  })

  it.each([
    ['processing', null, 'running'],
    ['failed', '2026-12-01T12:00:00Z', 'retryScheduled'],
    ['cancelled', null, 'cancelled'],
    ['invalidated', null, 'invalidated'],
    ['needsReconciliation', null, 'needsReconciliation'],
  ])(
    'shows the %s state truthfully without automatically retrying',
    async (status, nextAttemptAt, expected) => {
      const { requests } = await openCapture((request) => {
        if (request.url.endsWith('/recordings')) return json([recording])
        if (request.url.endsWith('/jobs')) return json([{ ...job, status, nextAttemptAt }])
        if (request.url.endsWith(`/jobs/${job.id}`)) return json({ ...job, status, nextAttemptAt })
        return undefined
      })
      await selectRecording()
      expect(await screen.findByText(/Job state:/)).toHaveTextContent(expected)
      expect(requests.some((request) => request.url.endsWith('/retry'))).toBe(false)
      if (status === 'needsReconciliation') {
        expect(screen.getByText(/An operator must reconcile/)).toBeVisible()
        expect(
          screen.queryByRole('button', { name: 'Request processing retry' }),
        ).not.toBeInTheDocument()
      }
    },
  )
})
