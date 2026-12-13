import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api, type ChiefProjectDto, type ChiefResearchRunDto } from './api'
import { ChiefResearch } from './ChiefResearch'
import { ownerSession } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

const workspaceId = '20000000-0000-0000-0000-000000000001'
const projectId = '90000000-0000-0000-0000-000000000004'
const websiteId = '90000000-0000-0000-0000-000000000009'
const runId = '90000000-0000-0000-0000-000000000099'
const base = `/api/workspaces/${workspaceId}/projects/${projectId}`
const website = {
  id: websiteId,
  workspaceId,
  projectId,
  url: 'https://fixtures.example.test/founder-site',
  title: 'Synthetic founder website',
  summary: 'Synthetic description of a venture.',
  publisher: 'fixtures.example.test',
  warnings: [],
  status: 'accepted',
  errorCode: null,
  version: 3,
  requestedAt: '2026-12-07T12:00:00Z',
  fetchedAt: '2026-12-07T12:01:00Z',
  reviewedAt: '2026-12-07T12:02:00Z',
}
const project: ChiefProjectDto = {
  id: projectId,
  workspaceId,
  sourceConversationId: '90000000-0000-0000-0000-000000000001',
  title: 'Synthetic project',
  goal: 'Find supporting context',
  outcome: 'A reviewed answer',
  firstDayPlan: 'Review websites',
  status: 'active',
  version: 4,
  assignments: [],
  dueBasis: 'unset',
  priorityReason: '',
  canManage: true,
  canExecute: true,
}
const run: ChiefResearchRunDto = {
  id: runId,
  workspaceId,
  projectId,
  question: 'What supports the project goal?',
  timeLimitMinutes: 5,
  deadlineAt: '2026-12-07T12:05:00Z',
  status: 'partial',
  version: 8,
  attempts: 1,
  reviewStatus: 'pending',
  findings: [
    {
      sourceId: websiteId,
      sourceVersion: 3,
      url: website.url,
      title: website.title,
      publisher: website.publisher,
      claim: 'The venture has a synthetic project.',
      supportingText: 'The venture has a synthetic project.',
      status: 'unverified',
      errorCode: null,
    },
    {
      sourceId: '90000000-0000-0000-0000-000000000010',
      sourceVersion: 2,
      url: 'https://fixtures.example.test/other',
      title: 'Other source',
      publisher: 'fixtures.example.test',
      claim: '',
      supportingText: '',
      status: 'unknown',
      errorCode: null,
    },
  ],
  requestedAt: '2026-12-07T12:00:00Z',
  startedAt: '2026-12-07T12:00:30Z',
  finishedAt: '2026-12-07T12:01:00Z',
  reviewedAt: null,
  errorCode: null,
  artifact: null,
}

describe('project research', () => {
  it('names the next source needed at the task and opens website review', async () => {
    const user = userEvent.setup({ delay: null })
    const onAddWebsite = vi.fn()
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs` || request.url === `${base}/websites`)
        return json([])
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefResearch
        project={{ ...project, goal: 'Find investors for our venture' }}
        onAddWebsite={onAddWebsite}
      />,
    )
    await user.click(screen.getByText('Research from reviewed websites'))
    expect(await screen.findByText('Review one source to begin')).toBeVisible()
    expect(screen.getByText(/official funder mandate/)).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Add website for review' }))
    expect(onAddWebsite).toHaveBeenCalledOnce()
  })

  it('does not offer research execution without the separate execution permission', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`) return json([])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canExecute: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    expect(await screen.findByText(/need execution permission/)).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Start research' })).not.toBeInTheDocument()
    expect(requests.some((request) => request.url === `${base}/websites`)).toBe(false)
  })

  it('shows a completed answer with exact citations from current findings, never model URLs', async () => {
    const user = userEvent.setup({ delay: null })
    const completed = {
      ...run,
      status: 'completed',
      artifact: {
        id: 'artifact-1',
        attempt: 1,
        answer: 'A synthetic answer.',
        citations: [
          {
            claim: 'A synthetic claim.',
            sourceId: websiteId,
            sourceVersion: 3,
            quote: 'An exact synthetic quote.',
            url: 'https://untrusted.example.test/',
          },
        ],
        gaps: [],
        provider: 'synthetic',
        model: 'fixture',
        promptVersion: '1',
        contentHash: 'hash',
        createdAt: '2026-12-07T12:01:00Z',
      },
    }
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`) return json([completed])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    const result = screen.getByRole('region', { name: 'Researcher result' })
    expect(within(result).getByText('A synthetic answer.')).toBeVisible()
    expect(within(result).getByText('A synthetic claim.')).toBeVisible()
    expect(within(result).getByText('An exact synthetic quote.')).toBeVisible()
    expect(within(result).getByText(new RegExp(`Source ${websiteId} · version 3`))).toBeVisible()
    expect(within(result).getByRole('link', { name: /Source citation/ })).toHaveAttribute(
      'href',
      website.url,
    )
    expect(within(result).getByText(/No gaps were reported/)).toBeVisible()
  })

  it('shows partial gaps but withholds an artifact when a cited source is invalidated', async () => {
    const user = userEvent.setup({ delay: null })
    const partial = {
      ...run,
      artifact: {
        id: 'artifact-1',
        attempt: 1,
        answer: 'Partial answer.',
        citations: [{ claim: 'Claim.', sourceId: websiteId, sourceVersion: 3, quote: 'Quote.' }],
        gaps: ['The market size is unknown.'],
        provider: 'synthetic',
        model: 'fixture',
        promptVersion: '1',
        contentHash: 'hash',
        createdAt: '2026-12-07T12:01:00Z',
      },
    }
    let current = partial
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`) return json([current])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    expect(screen.getByText('Partial answer.')).toBeVisible()
    expect(screen.getByText('The market size is unknown.')).toBeVisible()
    expect(screen.getByText(/This result is partial/)).toBeVisible()
    current = {
      ...partial,
      findings: [{ ...partial.findings[0]!, status: 'invalidated' }],
    }
    await user.click(screen.getByRole('button', { name: 'Refresh runs' }))
    expect(await screen.findByText(/Result unavailable because a cited source/)).toBeVisible()
    expect(screen.queryByText('Partial answer.')).not.toBeInTheDocument()
    expect(screen.queryByText('Quote.')).not.toBeInTheDocument()
  })

  it('confirms cancellation and reloads the durable status, not the command response', async () => {
    const user = userEvent.setup({ delay: null })
    let current = { ...run, status: 'running', findings: [] }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`) return json([current])
      if (request.url === `${base}/research-runs/${runId}/cancel`) {
        current = { ...current, status: 'cancelled', version: 9 }
        return json(current)
      }
      return unexpected(request)
    })
    await api.session()
    const rendered = render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    expect(screen.getByText(/Research is in progress/)).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Stop research' }))
    expect(requests.filter((request) => request.url.endsWith('/cancel'))).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Keep researching' }))
    await user.click(screen.getByRole('button', { name: 'Stop research' }))
    await user.click(screen.getByRole('button', { name: 'Confirm stop research' }))
    expect(await screen.findByText('cancelled')).toBeVisible()
    expect(screen.getByText(/This research was stopped/)).toBeVisible()
    const cancel = requests.find((request) => request.url.endsWith('/cancel'))
    expect(cancel?.body).toEqual({ expectedVersion: 8 })
    expect(cancel?.headers.get('Idempotency-Key')).toMatch(/^[a-f0-9-]{36}$/)
    expect(
      requests.filter((request) => request.url === `${base}/research-runs`).length,
    ).toBeGreaterThan(1)
    rendered.unmount()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    expect(await screen.findByText('cancelled')).toBeVisible()
  })

  it.each([
    [409, 'staleVersion', 'The research changed.', 'completed'],
    [403, 'projectAccessDenied', 'Access was revoked.', 'running'],
    [503, 'unavailable', 'Could not stop research.', 'running'],
  ])(
    'surfaces cancellation error %s and refreshes without claiming success',
    async (status, code, message, nextStatus) => {
      const user = userEvent.setup({ delay: null })
      let current = { ...run, status: 'queued', findings: [] }
      const requests = mockApi((request) => {
        if (request.url === '/api/session') return json(ownerSession)
        if (request.url === `${base}/websites`) return json([website])
        if (request.url === `${base}/research-runs`) return json([current])
        if (request.url === `${base}/research-runs/${runId}/cancel`) {
          current = { ...current, status: nextStatus, version: status === 409 ? 9 : 8 }
          return problem(status, code, message)
        }
        return unexpected(request)
      })
      await api.session()
      render(<ChiefResearch project={project} />)
      await user.click(screen.getByText('Research from reviewed websites'))
      await user.click(await screen.findByText(run.question))
      expect(screen.getByText(/Waiting to start/)).toBeVisible()
      await user.click(screen.getByRole('button', { name: 'Stop research' }))
      await user.click(screen.getByRole('button', { name: 'Confirm stop research' }))
      expect(await screen.findByRole('alert')).toHaveTextContent(message)
      expect(await screen.findByText(nextStatus)).toBeVisible()
      expect(screen.queryByText('cancelled')).not.toBeInTheDocument()
      expect(
        requests.filter((request) => request.url === `${base}/research-runs`).length,
      ).toBeGreaterThan(1)
    },
  )

  it('reuses the cancellation key after an uncertain error and hides content when access is revoked', async () => {
    const user = userEvent.setup({ delay: null })
    let cancelAttempts = 0
    let denied = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`)
        return denied
          ? problem(403, 'projectAccessDenied', 'Access revoked.')
          : json([{ ...run, status: 'running' }])
      if (request.url === `${base}/research-runs/${runId}/cancel`) {
        cancelAttempts++
        if (cancelAttempts === 1) return problem(503, 'unavailable', 'Stop outcome is unknown.')
        denied = true
        return problem(403, 'projectAccessDenied', 'Access revoked.')
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    await user.click(screen.getByRole('button', { name: 'Stop research' }))
    await user.click(screen.getByRole('button', { name: 'Confirm stop research' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Stop outcome is unknown.')
    await waitFor(() =>
      expect(requests.filter((request) => request.url === `${base}/research-runs`)).toHaveLength(2),
    )
    const stop = screen.queryByRole('button', { name: 'Stop research' })
    if (stop) await user.click(stop)
    const retry = await screen.findByRole('button', { name: 'Confirm stop research' })
    await waitFor(() => expect(retry).toBeEnabled())
    await user.click(retry)
    await waitFor(() => expect(screen.queryByText(run.question)).not.toBeInTheDocument())
    expect(
      screen.getAllByRole('alert').some((alert) => alert.textContent?.includes('Access revoked.')),
    ).toBe(true)
    const cancels = requests.filter((request) => request.url.endsWith('/cancel'))
    expect(cancels).toHaveLength(2)
    expect(cancels[0]?.headers.get('Idempotency-Key')).toBe(
      cancels[1]?.headers.get('Idempotency-Key'),
    )
  })

  it('ignores a late refresh after the stop response and displays only reloaded server state', async () => {
    const user = userEvent.setup({ delay: null })
    let resolveCancel!: (response: Response) => void
    let resolveOldRead!: (response: Response) => void
    let reads = 0
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`) {
        reads++
        if (reads === 2)
          return new Promise<Response>((resolve) => {
            resolveOldRead = resolve
          })
        return json([{ ...run, status: reads === 1 ? 'running' : 'cancelled', findings: [] }])
      }
      if (request.url === `${base}/research-runs/${runId}/cancel`)
        return new Promise<Response>((resolve) => {
          resolveCancel = resolve
        })
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    await user.click(screen.getByRole('button', { name: 'Stop research' }))
    await user.click(screen.getByRole('button', { name: 'Confirm stop research' }))
    await user.click(screen.getByRole('button', { name: 'Refresh runs' }))
    await waitFor(() => expect(reads).toBe(2))
    resolveCancel(json({ ...run, status: 'cancelled' }))
    expect(await screen.findByText('cancelled')).toBeVisible()
    resolveOldRead(json([{ ...run, status: 'completed' }]))
    await waitFor(() =>
      expect(requests.filter((request) => request.url === `${base}/research-runs`)).toHaveLength(3),
    )
    expect(screen.getByText('cancelled')).toBeVisible()
    expect(screen.queryByText('completed')).not.toBeInTheDocument()
  })

  it('requires a separate confirmation to delete a run and refreshes the history', async () => {
    const user = userEvent.setup({ delay: null })
    let runs = [run]
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`) return json(runs)
      if (
        request.url === `${base}/research-runs/${runId}?expectedVersion=8` &&
        request.method === 'DELETE'
      ) {
        runs = []
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    await user.click(screen.getByRole('button', { name: 'Delete research history' }))
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Keep history' }))
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Delete research history' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete research history' }))
    expect(await screen.findByText('No research runs have started for this project.')).toBeVisible()
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(1)
  })

  it('surfaces a stale delete and refreshes the current run before another confirmation', async () => {
    const user = userEvent.setup({ delay: null })
    let current = run
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`) return json([current])
      if (request.url === `${base}/research-runs/${runId}?expectedVersion=8`) {
        current = { ...run, version: 9 }
        return problem(409, 'staleVersion', 'The research run changed. Review it again.')
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    await user.click(screen.getByRole('button', { name: 'Delete research history' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete research history' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The research run changed. Review it again.',
    )
    await waitFor(() =>
      expect(
        requests.filter((request) => request.url === `${base}/research-runs`).length,
      ).toBeGreaterThan(1),
    )
    expect(await screen.findByRole('button', { name: 'Delete research history' })).toBeVisible()
  })

  it('starts only when a manager chooses accepted source versions and a bounded question', async () => {
    const user = userEvent.setup({ delay: null })
    let runs: ChiefResearchRunDto[] = []
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs` && request.method === 'GET') return json(runs)
      if (request.url === `${base}/research-runs` && request.method === 'POST') {
        runs = [{ ...run, status: 'queued', findings: [] }]
        return json(runs[0])
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    expect(await screen.findByText('Synthetic founder website')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Start research' })).toBeDisabled()
    expect(requests.filter((request) => request.method === 'POST')).toHaveLength(0)
    await user.click(screen.getByRole('checkbox', { name: /Synthetic founder website/ }))
    await user.type(screen.getByLabelText('Research question'), run.question)
    await user.selectOptions(screen.getByLabelText('Time limit'), '10')
    await user.click(screen.getByRole('button', { name: 'Start research' }))
    await waitFor(() => expect(screen.getByText('queued')).toBeVisible())
    const start = requests.find(
      (request) => request.url === `${base}/research-runs` && request.method === 'POST',
    )
    expect(start?.body).toEqual({
      expectedProjectVersion: 4,
      question: run.question,
      timeLimitMinutes: 10,
      sources: [{ id: websiteId, version: 3 }],
    })
    expect(start?.headers.get('Idempotency-Key')).toMatch(/^[a-f0-9-]{36}$/)
    expect(requests.some((request) => request.url === website.url)).toBe(false)
  })

  it('lets a read-only project reader inspect partial findings without manager controls', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`) return json([run])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    expect(screen.getByText('partial')).toBeVisible()
    expect(screen.getByText(/External, unverified claim/)).toBeVisible()
    expect(screen.getByText(/No supporting passage was found/)).toBeVisible()
    expect(screen.getByRole('link', { name: /Source citation/ })).toHaveAttribute(
      'href',
      website.url,
    )
    expect(screen.queryByRole('button', { name: 'Start research' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Mark findings reviewed' })).not.toBeInTheDocument()
    expect(requests.filter((request) => request.method === 'POST')).toHaveLength(0)
    expect(requests.some((request) => request.url === `${base}/websites`)).toBe(false)
  })

  it('does not offer cancellation to a read-only project reader', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`) return json([{ ...run, status: 'queued' }])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    expect(screen.getByText(/Waiting to start/)).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Stop research' })).not.toBeInTheDocument()
    expect(requests.filter((request) => request.method === 'POST')).toHaveLength(0)
  })

  it('reviews the exact run version and surfaces a rejected retry', async () => {
    const user = userEvent.setup({ delay: null })
    const failedRun = {
      ...run,
      findings: [
        run.findings[0],
        { ...run.findings[1], status: 'failed', errorCode: 'researchDeadlineExceeded' },
      ],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === `${base}/research-runs`) return json([failedRun])
      if (request.url === `${base}/research-runs/${runId}/retry`)
        return problem(409, 'researchNotRetryable', 'This source cannot be retried.')
      if (request.url === `${base}/research-runs/${runId}/review`)
        return json({ ...failedRun, reviewStatus: 'accepted', version: 9 })
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={project} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    await user.click(await screen.findByText(run.question))
    const details = screen.getByText(run.question).closest('details')
    expect(details).not.toBeNull()
    const panel = within(details as HTMLElement)
    expect(panel.getByText(/This source failed: researchDeadlineExceeded/)).toBeVisible()
    await user.click(panel.getByRole('button', { name: 'Retry failed sources' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('This source cannot be retried.')
    expect(requests.find((request) => request.url.endsWith('/retry'))?.body).toEqual({
      expectedVersion: 8,
    })
    await user.click(panel.getByRole('button', { name: 'Mark findings reviewed' }))
    await waitFor(() =>
      expect(requests.find((request) => request.url.endsWith('/review'))?.body).toEqual({
        expectedVersion: 8,
        accept: true,
      }),
    )
  })

  it('shows denied project access without falling back to another project', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/research-runs`)
        return problem(403, 'projectAccessDenied', 'This project is not available to you.')
      return unexpected(request)
    })
    await api.session()
    render(<ChiefResearch project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Research from reviewed websites'))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'This project is not available to you.',
    )
    expect(screen.queryByText(run.question)).not.toBeInTheDocument()
    expect(requests.filter((request) => request.method === 'POST')).toHaveLength(0)
  })
})
