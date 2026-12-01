import { useCallback, useEffect, useRef, useState } from 'react'

export type Remote<T> =
  { status: 'loading' } | { status: 'error'; error: unknown } | { status: 'ready'; data: T }

/** Callers supply a stable loader. Scope changes mask old data synchronously. */
export function useRemote<T>(key: string, load: (signal: AbortSignal) => Promise<T>) {
  const [attempt, setAttempt] = useState(0)
  const [state, setState] = useState<{ key: string; value: Remote<T> }>({
    key,
    value: { status: 'loading' },
  })
  useEffect(() => {
    const controller = new AbortController()
    setState({ key, value: { status: 'loading' } })
    void load(controller.signal).then(
      (data) => {
        if (!controller.signal.aborted) setState({ key, value: { status: 'ready', data } })
      },
      (error) => {
        if (!controller.signal.aborted) setState({ key, value: { status: 'error', error } })
      },
    )
    return () => controller.abort()
  }, [key, load, attempt])
  const reload = useCallback(() => setAttempt((value) => value + 1), [])
  return { remote: state.key === key ? state.value : ({ status: 'loading' } as const), reload }
}

export function useTask() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const [message, setMessage] = useState('')
  const running = useRef(false)
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
    }
  }, [])
  async function run<T>(task: () => Promise<T>, onSuccess?: (value: T) => void) {
    if (running.current) return
    running.current = true
    setBusy(true)
    setError(null)
    setMessage('')
    try {
      const value = await task()
      if (mounted.current) onSuccess?.(value)
    } catch (cause) {
      if (mounted.current) setError(cause)
    } finally {
      running.current = false
      if (mounted.current) setBusy(false)
    }
  }
  const isActive = useCallback(() => mounted.current, [])
  return { busy, error, message, setError, setMessage, run, isActive }
}

/** Warning only; content is never copied into browser persistence. */
export function useUnsavedWarning(dirty: boolean) {
  useEffect(() => {
    if (!dirty) return
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty])
}
