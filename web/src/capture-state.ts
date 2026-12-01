import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError } from './api'
import { useRemote, useTask } from './hooks'

export type CaptureDenial = (error: unknown) => void

export function isCaptureDenied(error: unknown) {
  return error instanceof ApiError && [401, 403, 404].includes(error.problem.status)
}

export function useCaptureDenial(error: unknown, onDenied: CaptureDenial) {
  useEffect(() => {
    if (isCaptureDenied(error)) onDenied(error)
  }, [error, onDenied])
}

export function useCaptureTask(onDenied: CaptureDenial) {
  const task = useTask()
  useCaptureDenial(task.error, onDenied)
  return task
}

/** A new controller per mount, including StrictMode's effect replay. */
export function useCaptureSignal() {
  const controller = useRef<AbortController | null>(null)
  useEffect(() => {
    const current = new AbortController()
    controller.current = current
    return () => current.abort()
  }, [])
  return useCallback(() => {
    if (!controller.current) throw new Error('Capture is not mounted. No request was sent.')
    return controller.current.signal
  }, [])
}

/**
 * Initial reads use useRemote's key/abort protection. Subsequent authorized
 * responses replace the collection without unmounting unsaved correction forms.
 * Selection is always an ID into this collection, never a saved DTO reference.
 */
export function useCaptureRecords<T extends { id: string; version: number | string }>(
  key: string,
  load: (signal: AbortSignal) => Promise<T[]>,
  onDenied: CaptureDenial,
) {
  const initial = useRemote(key, load)
  const [snapshot, setSnapshot] = useState<T[] | null>(null)
  const initialData = initial.remote.status === 'ready' ? initial.remote.data : null
  const current = useRef<T[]>([])
  const data = snapshot ?? initialData
  current.current = data ?? []
  useCaptureDenial(initial.remote.status === 'error' ? initial.remote.error : null, onDenied)
  const replace = useCallback((records: T[]) => {
    setSnapshot(
      records.map((record) => {
        const previous = current.current.find((item) => item.id === record.id)
        return previous && Number(previous.version) > Number(record.version) ? previous : record
      }),
    )
  }, [])
  const remember = useCallback((record: T) => {
    setSnapshot((previous) => {
      const source = previous ?? current.current
      const existing = source.find((item) => item.id === record.id)
      if (existing && Number(existing.version) > Number(record.version)) return source
      return existing
        ? source.map((item) => (item.id === record.id ? record : item))
        : [record, ...source]
    })
  }, [])
  const remove = useCallback((id: string) => {
    setSnapshot((previous) => (previous ?? current.current).filter((item) => item.id !== id))
  }, [])
  return { ...initial, data, replace, remember, remove }
}

export function isProcessing(status: string) {
  return ['queued', 'running', 'processing', 'retryScheduled'].includes(status)
}

export function jobPhase(job: { status: string; nextAttemptAt: string | null }) {
  // Preserve the raw server state alongside these readable phases. SQL jobs
  // currently use processing and failed + nextAttemptAt for these two phases.
  if (job.status === 'processing') return 'running'
  if (job.status === 'failed' && job.nextAttemptAt) return 'retryScheduled'
  return job.status
}

export function isProviderUnavailable(errorCode: string | null | undefined) {
  return /notConfigured|unconfigured|providerUnavailable/i.test(errorCode ?? '')
}
