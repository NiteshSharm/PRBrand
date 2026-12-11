import { expect, test, type APIResponse, type Page } from '@playwright/test'
import type {
  AcceptInterviewRequest,
  AcceptRecordingRequest,
  CorrectTranscriptRequest,
  InsightDto,
  InterviewDto,
  InterviewStateRequest,
  InterviewTurnRequest,
  JobDto,
  PublicExcerptDto,
  RecordingDto,
  SessionDto,
} from '../src/api'

// Real API/SQL/Worker scenarios using synthetic local identities and content.
// The PCM upload below is an arbitrary generated tone, not a Speech fixture or
// evidence that a microphone/Azure Speech/live transcription path works.
const ids = {
  workspace: '20000000-0000-0000-0000-000000000001',
  otherWorkspace: '20000000-0000-0000-0000-000000000002',
  executive: '30000000-0000-0000-0000-000000000001',
  otherExecutive: '30000000-0000-0000-0000-000000000002',
  foreignExecutive: '30000000-0000-0000-0000-000000000003',
  owner: '40000000-0000-0000-0000-000000000001',
  editor: '40000000-0000-0000-0000-000000000002',
} as const
const E = `/api/workspaces/${ids.workspace}/executives/${ids.executive}`

async function dataOf<T>(
  response: Pick<APIResponse, 'ok' | 'status' | 'url' | 'json'>,
): Promise<T> {
  expect(response.ok(), `${response.status()} ${response.url()}`).toBe(true)
  const body: unknown = await response.json()
  if (typeof body !== 'object' || body === null || !('data' in body))
    throw new Error('The real API did not return the agreed data envelope.')
  return body.data as T
}

async function signIn(page: Page, persona: string = ids.owner) {
  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(persona)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await expect(page.getByLabel('Active workspace')).toHaveValue(ids.workspace)
  await page.locator('.sidebar-communications > summary').click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Overview/ })
    .click()
  await expect(page.getByLabel('Active executive')).toHaveValue(ids.executive)
  const session = await dataOf<SessionDto>(await page.request.get('/api/session'))
  expect(session.demoEnabled).toBe(true)
  return session
}

async function openCapture(page: Page) {
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Capture/ })
    .click()
  await expect(page.getByRole('heading', { name: 'Make space for your thinking.' })).toBeVisible()
}

function responseFor(page: Page, suffix: string, method: string) {
  return page.waitForResponse(
    (response) => response.url().endsWith(suffix) && response.request().method() === method,
  )
}

async function interviewAction(
  page: Page,
  current: InterviewDto,
  action: 'pause' | 'resume' | 'complete',
) {
  const response = responseFor(page, `/interviews/${current.id}/state`, 'POST')
  const label =
    action === 'pause'
      ? 'Pause interview'
      : action === 'resume'
        ? 'Resume interview'
        : 'Complete interview & review'
  await page.getByRole('button', { name: label, exact: true }).click()
  const result = await response
  expect(result.request().postDataJSON() as InterviewStateRequest).toEqual({
    expectedVersion: current.version,
    action,
  })
  return dataOf<InterviewDto>(result)
}

function syntheticToneWav() {
  const samples = 1600
  const buffer = Buffer.alloc(44 + samples * 2)
  buffer.write('RIFF', 0)
  buffer.writeUInt32LE(buffer.length - 8, 4)
  buffer.write('WAVEfmt ', 8)
  buffer.writeUInt32LE(16, 16)
  buffer.writeUInt16LE(1, 20)
  buffer.writeUInt16LE(1, 22)
  buffer.writeUInt32LE(16_000, 24)
  buffer.writeUInt32LE(32_000, 28)
  buffer.writeUInt16LE(2, 32)
  buffer.writeUInt16LE(16, 34)
  buffer.write('data', 36)
  buffer.writeUInt32LE(samples * 2, 40)
  for (let index = 0; index < samples; index += 1)
    buffer.writeInt16LE(
      Math.round(Math.sin((index * 2 * Math.PI * 440) / 16_000) * 1000),
      44 + index * 2,
    )
  return buffer
}

async function uploadTone(page: Page) {
  await page.getByRole('button', { name: 'Voice note / audio upload', exact: true }).click()
  await page.getByLabel('Or choose an existing audio file').setInputFiles({
    name: `synthetic-arbitrary-tone-${Date.now()}.wav`,
    mimeType: 'audio/wav',
    buffer: syntheticToneWav(),
  })
  await expect(page.getByLabel('Selected audio file preview')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Upload reviewed audio' })).toBeDisabled()
  await page.getByLabel(/I consent to upload this audio privately/).check()
  const response = responseFor(page, `${E}/recordings`, 'POST')
  await page.getByRole('button', { name: 'Upload reviewed audio', exact: true }).click()
  const result = await response
  await expect(result.request().headerValue('content-type')).resolves.toMatch(
    /^multipart\/form-data; boundary=/,
  )
  const saved = await dataOf<RecordingDto>(result)
  await expect(page.getByLabel('Saved private recording')).toHaveValue(saved.id)
  await expect(page.getByLabel('Selected audio file preview')).toHaveCount(0)
  return saved
}

async function currentRecording(page: Page, id: string) {
  const recordings = await dataOf<RecordingDto[]>(await page.request.get(`${E}/recordings`))
  const current = recordings.find((item) => item.id === id)
  if (!current) throw new Error('The synthetic recording is not available in its authorized scope.')
  return current
}

test('real API: guided private interview saves before advancing, resumes from the server, and accepts only corrected text', async ({
  page,
}) => {
  await signIn(page)
  await page.getByRole('button', { name: 'Start private capture →', exact: true }).click()
  const acceptedRequests: string[] = []
  page.on('request', (request) => {
    if (
      request.method() === 'POST' &&
      request.url().includes('/interviews/') &&
      request.url().endsWith('/accept')
    )
      acceptedRequests.push(request.url())
  })
  await expect(
    page.getByRole('button', { name: 'Start private interview', exact: true }),
  ).toBeDisabled()
  await page
    .getByLabel('I consent to private interview processing by the configured provider.')
    .check()
  const creation = responseFor(page, `${E}/interviews`, 'POST')
  await page.getByRole('button', { name: 'Start private interview', exact: true }).click()
  const createdResponse = await creation
  expect(createdResponse.request().postDataJSON()).toEqual({ consentToProcessing: true })
  let current = await dataOf<InterviewDto>(createdResponse)
  expect(current.provider).toMatch(/deterministic/i)
  const initialQuestion = current.questions[Number(current.currentQuestionIndex)]
  if (!initialQuestion) throw new Error('The server did not supply the current interview question.')
  await expect(page.getByRole('heading', { name: initialQuestion, exact: true })).toBeVisible()
  const answer = `PRIVATE SYNTHETIC interview answer ${Date.now()}. A first-person opinion, not an external factual claim.`
  await page.getByLabel('Your answer', { exact: true }).fill(answer)
  const turn = responseFor(page, `/interviews/${current.id}/turns`, 'POST')
  await page.getByRole('button', { name: 'Save answer & continue', exact: true }).click()
  const savedTurn = await turn
  expect(savedTurn.request().postDataJSON() as InterviewTurnRequest).toEqual({
    expectedVersion: current.version,
    questionIndex: current.currentQuestionIndex,
    answer,
  })
  current = await dataOf<InterviewDto>(savedTurn)
  const nextQuestion = current.questions[Number(current.currentQuestionIndex)]
  if (!nextQuestion) throw new Error('Expected the server-supplied follow-up/current question.')
  await expect(page.getByRole('heading', { name: nextQuestion, exact: true })).toBeVisible()
  current = await interviewAction(page, current, 'pause')
  expect(current.status).toBe('paused')
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Overview/ })
    .click()
  await openCapture(page)
  await page.getByLabel('Saved private interview').selectOption(current.id)
  await expect(page.getByRole('button', { name: 'Resume interview', exact: true })).toBeVisible()
  current = await interviewAction(page, current, 'resume')
  current = await interviewAction(page, current, 'complete')
  await expect(page.getByLabel('Corrected interview transcript')).toHaveValue(current.transcript)
  await expect(
    page.getByText('Suggestions are not accepted knowledge or a profile update.', { exact: true }),
  ).toBeVisible()
  expect(acceptedRequests).toEqual([])
  const corrected = `PRIVATE REVIEWED INTERVIEW ${Date.now()}: my corrected firsthand perspective.`
  await page.getByLabel('Corrected interview transcript').fill(corrected)
  await page.getByLabel('Topic', { exact: true }).fill('Synthetic capture interview')
  await page
    .getByLabel('Private context', { exact: true })
    .fill('Private synthetic interview context.')
  const acceptance = responseFor(page, `/interviews/${current.id}/accept`, 'POST')
  await page
    .getByRole('button', { name: 'Accept corrected interview as private insight', exact: true })
    .click()
  const acceptedResponse = await acceptance
  expect(acceptedResponse.request().postDataJSON() as AcceptInterviewRequest).toEqual({
    expectedVersion: current.version,
    correctedTranscript: corrected,
    topic: 'Synthetic capture interview',
    context: 'Private synthetic interview context.',
  })
  const accepted = await dataOf<InsightDto>(acceptedResponse)
  expect(accepted.text).toBe(corrected)
  expect(accepted.status).toBe('private')
  expect(acceptedRequests).toHaveLength(1)
  const excerpts = await dataOf<PublicExcerptDto[]>(
    await page.request.get(`${E}/excerpts/eligible`),
  )
  expect(excerpts.some((item) => item.text.includes(corrected))).toBe(false)
  await expect(page.getByText('Accepted into the private library.', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Open private Library', exact: true }).click()
  await page.getByLabel('Search private insights', { exact: true }).fill(corrected)
  await page.getByRole('button', { name: 'Search', exact: true }).click()
  await expect(page.locator('.insight-list')).toContainText(corrected)
})

test('real API + Worker: arbitrary synthetic audio requires a manual transcript; correction, single-use acceptance and deletion use current versions', async ({
  page,
}) => {
  test.setTimeout(100_000)
  const session = await signIn(page)
  expect(session.providers.find((provider) => provider.name === 'speech')?.mode).toBe(
    'deterministic',
  )
  await openCapture(page)
  const saved = await uploadTone(page)
  const enqueue = responseFor(page, `/recordings/${saved.id}/transcribe`, 'POST')
  await page.getByRole('button', { name: 'Transcribe saved audio', exact: true }).click()
  const enqueueResponse = await enqueue
  expect(enqueueResponse.request().postDataJSON()).toEqual({ expectedVersion: saved.version })
  const queued = await dataOf<JobDto>(enqueueResponse)
  expect(queued.resourceId).toBe(saved.id)
  await expect(page.getByRole('region', { name: 'Transcription processing' })).toBeVisible()
  await page.getByRole('button', { name: 'Refresh processing status', exact: true }).click()
  // Real separate Worker must finish. No route mocks, fixture transcript, or
  // synthetic client success is substituted if the Worker/provider is absent.
  await expect(page.getByTestId('recording-state')).toContainText('manualTranscriptRequired', {
    timeout: 35_000,
  })
  await expect(page.getByLabel('Reviewed recording transcript')).toHaveValue('')
  const ready = await currentRecording(page, saved.id)
  const transcript = `PRIVATE MANUAL AUDIO REVIEW ${Date.now()}: text supplied by a human, not recognized speech.`
  await page.getByLabel('Reviewed recording transcript').fill(transcript)
  await page.getByLabel('Topic', { exact: true }).fill('Synthetic manually transcribed note')
  await expect(
    page.getByRole('button', { name: 'Accept saved transcript as private insight' }),
  ).toBeDisabled()
  const correction = responseFor(page, `/recordings/${saved.id}/transcript`, 'PUT')
  await page.getByRole('button', { name: 'Save reviewed transcript', exact: true }).click()
  const correctionResponse = await correction
  expect(correctionResponse.request().postDataJSON() as CorrectTranscriptRequest).toEqual({
    expectedVersion: ready.version,
    transcript,
  })
  const corrected = await dataOf<RecordingDto>(correctionResponse)
  expect(corrected.status).toBe('corrected')
  const acceptance = responseFor(page, `/recordings/${saved.id}/accept`, 'POST')
  await page
    .getByRole('button', { name: 'Accept saved transcript as private insight', exact: true })
    .click()
  const acceptanceResponse = await acceptance
  expect(acceptanceResponse.request().postDataJSON() as AcceptRecordingRequest).toMatchObject({
    expectedVersion: corrected.version,
    topic: 'Synthetic manually transcribed note',
  })
  const accepted = await dataOf<InsightDto>(acceptanceResponse)
  expect(accepted.text).toBe(transcript)
  expect(accepted.status).toBe('private')
  await expect(page.getByTestId('recording-state')).toContainText('accepted')
  const acceptedRecording = await currentRecording(page, saved.id)
  const duplicate = await page.request.post(`${E}/recordings/${saved.id}/accept`, {
    headers: { 'X-CSRF-TOKEN': session.csrfToken },
    data: {
      expectedVersion: acceptedRecording.version,
      topic: 'Duplicate blocked',
      context: '',
      sourceDate: accepted.sourceDate,
    } satisfies AcceptRecordingRequest,
  })
  expect(duplicate.status()).toBe(409)
  page.once('dialog', (dialog) => void dialog.accept())
  const deletion = responseFor(page, `/recordings/${saved.id}/delete`, 'POST')
  await page.getByRole('button', { name: 'Delete private recording', exact: true }).click()
  const deletionResponse = await deletion
  expect(deletionResponse.request().postDataJSON()).toEqual({
    expectedVersion: acceptedRecording.version,
  })
  expect(await dataOf<unknown>(deletionResponse)).toEqual({ deleted: true })
  await expect(page.getByRole('article', { name: 'Private recording review' })).toHaveCount(0)
  const remaining = await dataOf<RecordingDto[]>(await page.request.get(`${E}/recordings`))
  expect(remaining.some((item) => item.id === saved.id)).toBe(false)
})

test('real API: stale transcript and duplicate acceptance errors keep corrections and never announce optimistic success', async ({
  page,
}) => {
  const session = await signIn(page)
  await openCapture(page)
  const saved = await uploadTone(page)
  await page.getByLabel('Reviewed recording transcript').fill('Synthetic initial manual review.')
  const firstSave = responseFor(page, `/recordings/${saved.id}/transcript`, 'PUT')
  await page.getByRole('button', { name: 'Save reviewed transcript', exact: true }).click()
  const current = await dataOf<RecordingDto>(await firstSave)
  const retained = `PRIVATE RETAINED CORRECTION ${Date.now()}`
  await page.getByLabel('Reviewed recording transcript').fill(retained)
  await page.getByLabel('Topic', { exact: true }).fill('Synthetic conflict review')
  const concurrent = await dataOf<RecordingDto>(
    await page.request.put(`${E}/recordings/${saved.id}/transcript`, {
      headers: { 'X-CSRF-TOKEN': session.csrfToken },
      data: {
        expectedVersion: current.version,
        transcript: 'Synthetic correction from another authorized session.',
      } satisfies CorrectTranscriptRequest,
    }),
  )
  const staleSave = responseFor(page, `/recordings/${saved.id}/transcript`, 'PUT')
  await page.getByRole('button', { name: 'Save reviewed transcript', exact: true }).click()
  expect((await staleSave).status()).toBe(409)
  await expect(page.getByRole('alert')).toContainText('This version is out of date.')
  await expect(page.getByLabel('Reviewed recording transcript')).toHaveValue(retained)
  await expect(page.getByRole('button', { name: 'Open private Library' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Refresh recordings & jobs', exact: true }).click()
  await expect(page.getByLabel('Current server transcript')).toHaveValue(
    concurrent.transcript ?? '',
  )
  await page
    .getByRole('button', { name: 'Keep my correction against this revision', exact: true })
    .click()
  const correctedResponse = responseFor(page, `/recordings/${saved.id}/transcript`, 'PUT')
  await page.getByRole('button', { name: 'Save reviewed transcript', exact: true }).click()
  const corrected = await dataOf<RecordingDto>(await correctedResponse)
  await dataOf<InsightDto>(
    await page.request.post(`${E}/recordings/${saved.id}/accept`, {
      headers: { 'X-CSRF-TOKEN': session.csrfToken },
      data: {
        expectedVersion: corrected.version,
        topic: 'Synthetic concurrent accept',
        context: '',
        sourceDate: new Date().toISOString(),
      } satisfies AcceptRecordingRequest,
    }),
  )
  const staleAccept = responseFor(page, `/recordings/${saved.id}/accept`, 'POST')
  await page
    .getByRole('button', { name: 'Accept saved transcript as private insight', exact: true })
    .click()
  expect((await staleAccept).status()).toBe(409)
  await expect(page.getByRole('alert')).toContainText('This version is out of date.')
  await expect(page.getByText('Accepted into the private library.', { exact: true })).toHaveCount(0)
  const latest = await currentRecording(page, saved.id)
  expect(
    await dataOf<unknown>(
      await page.request.post(`${E}/recordings/${saved.id}/delete`, {
        headers: { 'X-CSRF-TOKEN': session.csrfToken },
        data: { expectedVersion: latest.version },
      }),
    ),
  ).toEqual({ deleted: true })
})

test('real API: Editor cannot retrieve private interviews/audio; wrong workspace and executive requests are denied server-side', async ({
  page,
}) => {
  const session = await signIn(page, ids.editor)
  const browserCaptureReads: string[] = []
  page.on('request', (request) => {
    if (request.method() === 'GET' && /\/(recordings|interviews)(\/|$)/.test(request.url()))
      browserCaptureReads.push(request.url())
  })
  await openCapture(page)
  await expect(page.getByText('Capture is executive-private.', { exact: true })).toBeVisible()
  expect(browserCaptureReads).toEqual([])
  for (const resource of ['recordings', 'interviews']) {
    expect((await page.request.get(`${E}/${resource}`)).status()).toBe(403)
    expect(
      (
        await page.request.get(
          `/api/workspaces/${ids.otherWorkspace}/executives/${ids.foreignExecutive}/${resource}`,
        )
      ).status(),
    ).toBe(404)
    expect(
      (
        await page.request.get(
          `/api/workspaces/${ids.workspace}/executives/${ids.otherExecutive}/${resource}`,
        )
      ).status(),
    ).toBe(404)
  }
  const forbiddenUpload = await page.request.post(`${E}/recordings`, {
    headers: { 'X-CSRF-TOKEN': session.csrfToken },
    multipart: {
      file: { name: 'synthetic-forbidden.wav', mimeType: 'audio/wav', buffer: syntheticToneWav() },
      consentToProcessing: 'true',
    },
  })
  expect(forbiddenUpload.status()).toBe(403)
})

test('real API: mobile keyboard Capture navigation keeps the active workspace and executive visible and offers text without a microphone', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await signIn(page)
  const capture = page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Capture/ })
  await capture.focus()
  await page.keyboard.press('Enter')
  await expect(page.locator('#main-content')).toBeFocused()
  const text = page.getByRole('button', { name: 'Write an insight', exact: true })
  await text.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByLabel('Private insight', { exact: true })).toBeVisible()
  await expect(
    page.getByRole('button', { name: 'Save private insight', exact: true }),
  ).toBeDisabled()
  await expect(page.getByLabel('Active workspace')).toBeInViewport()
  await expect(page.getByLabel('Active executive')).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  )
})
