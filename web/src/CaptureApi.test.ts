import { describe, expect, it } from 'vitest'
import { EditorialApi } from './api'
import { completedInterview, job, recording } from './test/capture-fixtures'
import { executivePath, ids, insight, ownerSession, scope } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

describe('typed Capture and private Knowledge API transport', () => {
  it('sends multipart audio with CSRF, a browser boundary, same-origin cookies and no identity headers', async () => {
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/recordings`) return json(recording)
      return unexpected(request)
    })
    const client = new EditorialApi()
    await client.session()
    const file = new File(['synthetic-arbitrary-audio-bytes'], 'synthetic.wav', {
      type: 'audio/wav',
    })
    const controller = new AbortController()
    await client.uploadRecording(scope, file, true, controller.signal)
    const upload = requests[1]
    expect(upload?.body).toBeInstanceOf(FormData)
    if (!(upload?.body instanceof FormData)) throw new Error('Expected actual multipart body')
    const sentFile = upload.body.get('file')
    expect(sentFile).toBeInstanceOf(File)
    if (!(sentFile instanceof File)) throw new Error('Expected uploaded File')
    expect(sentFile.name).toBe(file.name)
    expect(sentFile.size).toBe(file.size)
    expect(sentFile.type).toBe(file.type)
    expect(upload.body.get('consentToProcessing')).toBe('true')
    expect(Array.from(upload.body.keys())).toEqual(['file', 'consentToProcessing'])
    expect(upload.headers.has('Content-Type')).toBe(false)
    expect(upload.headers.get('X-CSRF-TOKEN')).toBe(ownerSession.csrfToken)
    expect(upload.headers.has('X-User-Id')).toBe(false)
    expect(upload.headers.has('X-Workspace-Id')).toBe(false)
    expect(upload.cache).toBe('no-store')
    expect(upload.credentials).toBe('same-origin')
    expect(upload.signal).toBe(controller.signal)
    expect(() => client.uploadRecording(scope, file, false)).toThrow('Explicit consent')
    expect(requests).toHaveLength(2)
    await expect(new EditorialApi().uploadRecording(scope, file, true)).rejects.toThrow(
      'security token',
    )
    expect(requests).toHaveLength(2)
  })

  it('uses the frozen interview, recording, job and Knowledge routes and exact concurrency bodies', async () => {
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url.endsWith('/accept') || request.url.endsWith(`/insights/${ids.insight}`))
        return json(insight)
      if (request.url.endsWith('/delete')) return json({ deleted: true })
      if (request.url.endsWith('/internal/library-export')) return json([insight])
      if (request.url.endsWith('/internal/query'))
        return json({ answer: 'Synthetic private answer', citations: [] })
      if (request.url.includes('/interviews')) return json(completedInterview)
      if (request.url.includes('/jobs') || request.url.endsWith('/transcribe')) return json(job)
      if (request.url.includes('/recordings')) return json(recording)
      return unexpected(request)
    })
    const client = new EditorialApi()
    await client.session()
    await client.createInterview(scope, { consentToProcessing: true })
    await client.saveInterviewTurn(scope, completedInterview.id, {
      expectedVersion: 1,
      questionIndex: 0,
      answer: 'A synthetic answer',
    })
    await client.interviewState(scope, completedInterview.id, {
      expectedVersion: 2,
      action: 'pause',
    })
    await client.acceptInterview(scope, completedInterview.id, {
      expectedVersion: 6,
      correctedTranscript: 'Reviewed private transcript',
      topic: 'Strategy',
      context: '',
    })
    const transcriptionKey = crypto.randomUUID()
    await client.transcribeRecording(scope, recording.id, { expectedVersion: 2 }, transcriptionKey)
    await client.correctTranscript(scope, recording.id, {
      expectedVersion: 5,
      transcript: 'Reviewed',
    })
    await client.acceptRecording(scope, recording.id, {
      expectedVersion: 6,
      topic: 'Strategy',
      context: '',
      sourceDate: insight.sourceDate,
    })
    await client.deleteRecording(scope, recording.id, { expectedVersion: 7 })
    const key = crypto.randomUUID()
    await client.retryJob(scope, job.id, { expectedVersion: 4 }, key)
    await client.correctInsight(scope, ids.insight, {
      expectedVersion: 7,
      text: insight.text,
      topic: insight.topic,
      context: insight.context,
    })
    await client.deleteInsight(scope, ids.insight, { expectedVersion: 8 })
    await client.internalQuery(scope, { question: 'Synthetic private question?' })
    expect(await client.exportInternalLibrary(scope)).toEqual([insight])
    expect(requests.slice(1).map((request) => `${request.method} ${request.url}`)).toEqual([
      `POST ${executivePath}/interviews`,
      `POST ${executivePath}/interviews/${completedInterview.id}/turns`,
      `POST ${executivePath}/interviews/${completedInterview.id}/state`,
      `POST ${executivePath}/interviews/${completedInterview.id}/accept`,
      `POST ${executivePath}/recordings/${recording.id}/transcribe`,
      `PUT ${executivePath}/recordings/${recording.id}/transcript`,
      `POST ${executivePath}/recordings/${recording.id}/accept`,
      `POST ${executivePath}/recordings/${recording.id}/delete`,
      `POST ${executivePath}/jobs/${job.id}/retry`,
      `PUT ${executivePath}/insights/${ids.insight}`,
      `POST ${executivePath}/insights/${ids.insight}/delete`,
      `POST ${executivePath}/internal/query`,
      `POST ${executivePath}/internal/library-export`,
    ])
    expect(requests[2]?.body).toEqual({
      expectedVersion: 1,
      questionIndex: 0,
      answer: 'A synthetic answer',
    })
    expect(requests[9]?.headers.get('Idempotency-Key')).toBe(key)
    expect(requests[5]?.headers.get('Idempotency-Key')).toBe(transcriptionKey)
    expect(requests[13]?.body).toBeUndefined()
    for (const request of requests) {
      expect(request.credentials).toBe('same-origin')
      expect(request.cache).toBe('no-store')
      if (request.method !== 'GET')
        expect(request.headers.get('X-CSRF-TOKEN')).toBe(ownerSession.csrfToken)
    }
  })
})
