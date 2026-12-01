import type { InsightDto } from './api'
import { Field, Notice } from './ui'

export function CaptureMetadata({
  topic,
  context,
  onTopic,
  onContext,
}: {
  topic: string
  context: string
  onTopic: (value: string) => void
  onContext: (value: string) => void
}) {
  return (
    <>
      <Field label="Topic">
        {(id) => (
          <input
            id={id}
            value={topic}
            onChange={(event) => onTopic(event.target.value)}
            required
            maxLength={100}
          />
        )}
      </Field>
      <Field label="Private context" hint="Private context is not public evidence.">
        {(id) => (
          <textarea
            id={id}
            rows={2}
            value={context}
            onChange={(event) => onContext(event.target.value)}
            maxLength={4000}
          />
        )}
      </Field>
    </>
  )
}

export function AcceptedCapture({
  insight,
  onLibrary,
}: {
  insight: InsightDto | null
  onLibrary: () => void
}) {
  return (
    <Notice tone="success">
      <strong>Accepted into the private library.</strong>
      <p role="status">
        The server confirmed acceptance. Nothing has been cleared for public use.
        {insight && (
          <>
            {' '}
            Insight state: {insight.status} · revision {insight.version}.
          </>
        )}
      </p>
      <button type="button" className="button secondary" onClick={onLibrary}>
        Open private Library
      </button>
    </Notice>
  )
}
