import { useId, type ReactNode } from 'react'
import { ApiError, type ContentFormat, type DraftState, type ProviderDto } from './api'

export function Notice({
  children,
  tone = 'info',
}: {
  children: ReactNode
  tone?: 'info' | 'warning' | 'danger' | 'success'
}) {
  return <div className={`notice notice-${tone}`}>{children}</div>
}

export function ErrorNotice({ error, retry }: { error: unknown; retry?: () => void }) {
  if (!error) return null
  const problem = error instanceof ApiError ? error.problem : null
  const message =
    error instanceof Error ? error.message : 'Something went wrong. Retry the request.'
  return (
    <div className="notice notice-danger" role="alert">
      <strong>
        {problem?.code === 'staleVersion'
          ? 'This version is out of date.'
          : (problem?.title ?? 'Unable to complete this step.')}
      </strong>
      <p>{message}</p>
      {problem?.code === 'staleVersion' && (
        <p>
          Reload the current server state and review the changes before retrying. Unsaved form text
          is kept unless evidence has been revoked.
        </p>
      )}
      {problem && [401, 403, 404].includes(problem.status) && (
        <p>
          This session may not have access to the selected workspace or executive. No fallback
          content is shown.
        </p>
      )}
      {problem && Object.entries(problem.errors).length > 0 && (
        <ul>
          {Object.entries(problem.errors).flatMap(([field, messages]) =>
            messages.map((value, index) => (
              <li key={`${field}-${index}`}>
                {field}: {value}
              </li>
            )),
          )}
        </ul>
      )}
      {problem && (
        <small>
          HTTP {problem.status} · {problem.code}
          {problem.traceId && <> · Reference {problem.traceId}</>}
        </small>
      )}
      {retry && (
        <div className="actions">
          <button type="button" className="button secondary" onClick={retry}>
            Retry loading
          </button>
        </div>
      )}
    </div>
  )
}

export function TaskFeedback({
  busy,
  error,
  message,
}: {
  busy: boolean
  error: unknown
  message: string
}) {
  return (
    <>
      {busy && (
        <p className="subtle" role="status">
          Saving with the server…
        </p>
      )}
      <ErrorNotice error={error} />
      {message && (
        <p className="success-text" role="status">
          {message}
        </p>
      )}
    </>
  )
}

export function Loading({ label = 'Loading authorized content…' }: { label?: string }) {
  return (
    <div className="loading" role="status">
      <span className="spinner" aria-hidden="true" />
      {label}
    </div>
  )
}

export function Empty({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="empty">
      <span className="empty-rule" aria-hidden="true" />
      <h3>{title}</h3>
      <p>{children}</p>
    </div>
  )
}

export function Field({
  label,
  hint,
  children,
  className = '',
}: {
  label: string
  hint?: string
  children: (id: string) => ReactNode
  className?: string
}) {
  const id = useId()
  return (
    <div className={`field ${className}`}>
      <label htmlFor={id}>{label}</label>
      {children(id)}
      {hint && <p className="field-hint">{hint}</p>}
    </div>
  )
}

export function PageHeading({
  number,
  title,
  children,
}: {
  number: string
  title: string
  children: ReactNode
}) {
  return (
    <div className="page-heading">
      <p className="eyebrow">{number} / THE EDITORIAL WORKSPACE</p>
      <h1>{title}</h1>
      <p className="lede">{children}</p>
    </div>
  )
}

export function SafeSourceLink({ url, children }: { url: string | null; children: ReactNode }) {
  const safe = safeHttpUrl(url ?? '')
  return safe ? (
    <a href={safe} target="_blank" rel="noopener noreferrer">
      {children}
      <span className="sr-only"> (opens in a new tab)</span>
      <span aria-hidden="true"> ↗</span>
    </a>
  ) : (
    <span>
      {children} <small className="subtle">(no safe source link)</small>
    </span>
  )
}

export function safeHttpUrl(value: string) {
  try {
    const url = new URL(value)
    return ['http:', 'https:'].includes(url.protocol) && !url.username && !url.password
      ? url.href
      : null
  } catch {
    return null
  }
}

export function formatDate(value: string | null) {
  if (value === null) return 'Publication date unknown — verify freshness'
  const date = new Date(value)
  return Number.isNaN(date.valueOf())
    ? 'Date unavailable'
    : new Intl.DateTimeFormat('en', {
        year: 'numeric',
        month: 'short',
        day: 'numeric',
        timeZone: 'UTC',
      }).format(date)
}
export function today() {
  return new Date().toISOString().slice(0, 10)
}
export function utcDate(value: string) {
  const date = new Date(`${value}T00:00:00Z`)
  if (Number.isNaN(date.valueOf())) throw new Error('Choose a valid date before saving.')
  return date.toISOString()
}

export const formatLabels: Record<ContentFormat, string> = {
  linkedin: 'LinkedIn',
  x: 'X',
  newsletter: 'Newsletter',
  internalMemo: 'Internal memo',
}
export const stateLabels: Record<DraftState, string> = {
  draft: 'Draft',
  inReview: 'In review',
  changesRequested: 'Changes requested',
  approved: 'Approved',
  invalidated: 'Invalidated',
}

export function StateBadge({ state }: { state: DraftState }) {
  return <span className={`badge state-${state}`}>{stateLabels[state]}</span>
}

export function Providers({ providers }: { providers: ProviderDto[] }) {
  return (
    <details className="providers">
      <summary>
        Provider status <span aria-hidden="true">↗</span>
      </summary>
      <div className="provider-list">
        {providers.length === 0 ? (
          <p>No provider status was returned by the server.</p>
        ) : (
          providers.map((provider) => (
            <div key={provider.name}>
              <strong>{provider.name}</strong>{' '}
              <span className="badge">
                {provider.mode} · {provider.status}
              </span>
              <p>{provider.detail}</p>
            </div>
          ))
        )}
        <p className="subtle">
          Local deterministic output is not live Azure generation or transcription.
        </p>
      </div>
    </details>
  )
}
