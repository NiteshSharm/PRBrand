import { vi } from 'vitest'

export interface TestRequest {
  url: string
  method: string
  headers: Headers
  body: unknown
  credentials: RequestCredentials | undefined
  cache: RequestCache | undefined
  signal: AbortSignal | undefined
}

export function mockApi(handler: (request: TestRequest) => Response | Promise<Response>) {
  const requests: TestRequest[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const request: TestRequest = {
        url: typeof input === 'string' ? input : input instanceof URL ? input.href : input.url,
        method: init?.method ?? 'GET',
        headers: new Headers(init?.headers),
        body:
          init?.body instanceof FormData
            ? init.body
            : typeof init?.body === 'string'
              ? (JSON.parse(init.body) as unknown)
              : undefined,
        credentials: init?.credentials,
        cache: init?.cache,
        signal: init?.signal ?? undefined,
      }
      requests.push(request)
      return handler(request)
    }),
  )
  return requests
}
export function json(data: unknown, status = 200) {
  return new Response(JSON.stringify({ data }), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}
export function problem(
  status: number,
  code: string,
  detail: string,
  errors: Record<string, string[]> = {},
) {
  return new Response(
    JSON.stringify({
      status,
      code,
      title: 'Server rejected the operation',
      detail,
      errors,
      traceId: 'test-trace',
    }),
    {
      status,
      headers: { 'Content-Type': 'application/problem+json' },
    },
  )
}
export function unexpected(request: TestRequest): never {
  throw new Error(`Unexpected test request: ${request.method} ${request.url}`)
}
