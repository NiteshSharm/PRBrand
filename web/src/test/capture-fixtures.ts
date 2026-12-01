import type { InterviewDto, JobDto, RecordingDto } from '../api'
import { date, ids } from './fixtures'

// Synthetic server responses only. None of these fixtures verifies a microphone,
// Azure Speech, or arbitrary-audio recognition.
export const captureIds = {
  interview: '91000000-0000-0000-0000-000000000001',
  recording: '92000000-0000-0000-0000-000000000001',
  job: '93000000-0000-0000-0000-000000000001',
}
export const interview: InterviewDto = {
  id: captureIds.interview,
  executiveId: ids.executive,
  status: 'active',
  currentQuestionIndex: 0,
  questions: ['A question supplied by the server?', 'A later server question?'],
  turns: [],
  transcript: '',
  suggestedInsight: null,
  suggestedPositioning: null,
  provider: 'deterministic',
  version: 1,
}
export const completedInterview: InterviewDto = {
  ...interview,
  status: 'completed',
  currentQuestionIndex: 1,
  turns: [{ questionIndex: 0, question: interview.questions[0] ?? '', answer: 'PRIVATE ANSWER' }],
  transcript: 'PRIVATE SYNTHETIC TRANSCRIPT requiring correction.',
  suggestedInsight: 'UNREVIEWED SYNTHETIC INSIGHT',
  suggestedPositioning: 'UNAPPLIED SYNTHETIC POSITIONING',
  version: 6,
}
export const recording: RecordingDto = {
  id: captureIds.recording,
  executiveId: ids.executive,
  fileName: 'synthetic-arbitrary-audio.wav',
  contentType: 'audio/wav',
  size: 44,
  status: 'uploaded',
  transcript: null,
  provider: 'deterministic',
  errorCode: null,
  version: 2,
  createdAt: date,
  purpose: 'insight',
}
export const job: JobDto = {
  id: captureIds.job,
  executiveId: ids.executive,
  kind: 'transcription',
  resourceId: captureIds.recording,
  status: 'queued',
  attempts: 0,
  maxAttempts: 3,
  nextAttemptAt: null,
  errorCode: null,
  provider: 'deterministic',
  version: 1,
  createdAt: date,
  resultVersionId: null,
}
