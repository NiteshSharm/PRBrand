import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import {
  api,
  type ChiefProjectDto,
  type ChiefWebsiteWatchCheckDto,
  type ChiefWebsiteWatchDto,
} from './api'
import { ChiefWebsiteWatches } from './ChiefWebsiteWatches'
import { ownerSession } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

const workspaceId = '20000000-0000-0000-0000-000000000001'
const projectId = '90000000-0000-0000-0000-000000000004'
const websiteId = '90000000-0000-0000-0000-000000000009'
const watchId = '90000000-0000-0000-0000-000000000080'
const checkId = '90000000-0000-0000-0000-000000000081'
const base = `/api/workspaces/${workspaceId}/projects/${projectId}`
const watchBase = `${base}/website-watches`
const website = {
  id: websiteId,
  workspaceId,
  projectId,
  url: 'https://fixtures.example.test/founder-site',
  title: 'Synthetic founder website',
  summary: 'The current accepted website text.',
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
const watch: ChiefWebsiteWatchDto = {
  id: watchId,
  workspaceId,
  projectId,
  websiteId,
  websiteVersion: 3,
  frequencyMinutes: 1440,
  expiresAt: '2026-12-14T12:00:00Z',
  status: 'active',
  version: 5,
  nextCheckAt: '2026-12-08T12:00:00Z',
  lastCheckAt: '2026-12-07T12:00:00Z',
  lastErrorCode: null,
  createdAt: '2026-12-07T12:00:00Z',
}
const check: ChiefWebsiteWatchCheckDto = {
  id: checkId,
  watchId,
  websiteVersion: 3,
  slotAt: '2026-12-07T12:00:00Z',
  status: 'pendingReview',
  version: 2,
  url: website.url,
  title: website.title,
  summary: 'The new synthetic website text.',
  publisher: website.publisher,
  warnings: ['websitePageRequiresReview'],
  errorCode: null,
  startedAt: '2026-12-07T12:00:00Z',
  finishedAt: '2026-12-07T12:01:00Z',
  reviewedAt: null,
}

describe('project website watches', () => {
  it('keeps Stop separate from confirmed deletion of watch and check history', async () => {
    const user = userEvent.setup({ delay: null })
    let watches = [watch]
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json(watches)
      if (request.url === `${watchBase}/${watchId}/checks`) return json([check])
      if (
        request.url === `${watchBase}/${watchId}?expectedVersion=5` &&
        request.method === 'DELETE'
      ) {
        watches = []
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    expect(screen.getByRole('button', { name: 'Stop watch' })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Delete watch history' }))
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Keep watch history' }))
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Delete watch history' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete watch history' }))
    expect(
      await screen.findByText('No website watches have started for this project.'),
    ).toBeVisible()
    expect(requests.filter((request) => request.method === 'DELETE')).toHaveLength(1)
    expect(requests.filter((request) => request.url.endsWith('/stop'))).toHaveLength(0)
  })

  it('shows a stale watch delete failure and reloads the watch list', async () => {
    const user = userEvent.setup({ delay: null })
    let current = watch
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([current])
      if (request.url === `${watchBase}/${watchId}/checks`) return json([])
      if (request.url === `${watchBase}/${watchId}?expectedVersion=5`) {
        current = { ...watch, version: 6 }
        return problem(409, 'staleVersion', 'The watch changed. Review it again.')
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    await user.click(screen.getByRole('button', { name: 'Delete watch history' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete watch history' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The watch changed. Review it again.',
    )
    await waitFor(() =>
      expect(requests.filter((request) => request.url === watchBase).length).toBeGreaterThan(1),
    )
    expect(await screen.findByRole('button', { name: 'Delete watch history' })).toBeVisible()
  })

  it('creates a bounded watch only with explicit recurring-fetch consent', async () => {
    const user = userEvent.setup({ delay: null })
    let created = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase && request.method === 'GET') return json(created ? [watch] : [])
      if (request.url === watchBase && request.method === 'POST') {
        created = true
        return json(watch)
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await screen.findByRole('option', { name: website.title })
    const start = screen.getByRole('button', { name: 'Start website watch' })
    expect(start).toBeDisabled()
    await user.selectOptions(screen.getByLabelText('Accepted website'), websiteId)
    await user.clear(screen.getByLabelText('Check frequency in minutes'))
    await user.type(screen.getByLabelText('Check frequency in minutes'), '60')
    expect(start).toBeDisabled()
    await user.click(screen.getByRole('checkbox', { name: /I consent to recurring fetches/ }))
    await user.click(start)
    await waitFor(() => expect(screen.getByText('active')).toBeVisible())
    const post = requests.find((request) => request.url === watchBase && request.method === 'POST')
    expect(post?.body).toMatchObject({
      expectedProjectVersion: 4,
      websiteId,
      expectedWebsiteVersion: 3,
      frequencyMinutes: 60,
      fetchConsent: true,
    })
    expect(post?.headers.get('Idempotency-Key')).toMatch(/^[a-f0-9-]{36}$/)
    expect(
      new Date((post?.body as { expiresAt: string }).expiresAt).getTime() - Date.now(),
    ).toBeGreaterThan(6 * 86400000)
    expect(requests.some((request) => request.url === website.url)).toBe(false)
  })

  it('lets a reader inspect checks but denies all manager controls', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([watch])
      if (request.url === `${watchBase}/${watchId}/checks`) return json([check])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    expect(await screen.findByText('The new synthetic website text.')).toBeVisible()
    expect(screen.getByText(/External website text · unverified/)).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Start website watch' })).not.toBeInTheDocument()
    expect(
      screen.queryByRole('button', { name: 'Accept as internal website update' }),
    ).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Pause watch' })).not.toBeInTheDocument()
    expect(requests.filter((request) => request.method === 'POST')).toHaveLength(0)
  })

  it('compares source text and reviews the exact check and website versions', async () => {
    const user = userEvent.setup({ delay: null })
    let reviewed = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([watch])
      if (request.url === `${watchBase}/${watchId}/checks`)
        return json([{ ...check, status: reviewed ? 'dismissed' : 'pendingReview' }])
      if (request.url === `${watchBase}/${watchId}/checks/${checkId}/review`) {
        reviewed = true
        return json({ ...check, status: 'dismissed', version: 3 })
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    expect(await screen.findByText('The new synthetic website text.')).toBeVisible()
    expect(screen.getByText('The current accepted website text.')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Dismiss check' }))
    await waitFor(() => expect(screen.getByText('dismissed')).toBeVisible())
    const post = requests.find((request) => request.url.endsWith('/review'))
    expect(post?.body).toEqual({ expectedVersion: 2, expectedWebsiteVersion: 3, accept: false })
    expect(post?.headers.get('Idempotency-Key')).toMatch(/^[a-f0-9-]{36}$/)
  })

  it('pauses and resumes with fresh consent, and stops an active watch', async () => {
    const user = userEvent.setup({ delay: null })
    let state: ChiefWebsiteWatchDto = watch
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([state])
      if (request.url === `${watchBase}/${watchId}/checks`) return json([])
      if (request.url === `${watchBase}/${watchId}/pause`) {
        state = { ...state, status: 'paused', version: state.version + 1 }
        return json(state)
      }
      if (request.url === `${watchBase}/${watchId}/resume`) {
        state = { ...state, status: 'active', version: state.version + 1 }
        return json(state)
      }
      if (request.url === `${watchBase}/${watchId}/stop`) {
        state = { ...state, status: 'stopped', version: state.version + 1 }
        return json(state)
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    await user.click(screen.getByRole('button', { name: 'Pause watch' }))
    await waitFor(() => expect(screen.getByText('paused')).toBeVisible())
    expect(requests.find((request) => request.url.endsWith('/pause'))?.body).toEqual({
      expectedVersion: 5,
    })
    expect(screen.getByRole('button', { name: 'Resume watch' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Stop watch' })).toBeEnabled()
    await user.click(screen.getByRole('checkbox', { name: /Resume fetching/ }))
    await user.click(screen.getByRole('button', { name: 'Resume watch' }))
    await waitFor(() => expect(screen.getByText('active')).toBeVisible())
    expect(requests.find((request) => request.url.endsWith('/resume'))?.body).toEqual({
      expectedVersion: 6,
      expectedWebsiteVersion: 3,
      fetchConsent: true,
    })
    await user.click(screen.getByRole('button', { name: 'Stop watch' }))
    await waitFor(() => expect(screen.getByText('stopped')).toBeVisible())
    expect(requests.find((request) => request.url.endsWith('/stop'))?.body).toEqual({
      expectedVersion: 7,
    })
  })

  it('retries a stale pause once only when a background check changed the watch version', async () => {
    const user = userEvent.setup({ delay: null })
    let state: ChiefWebsiteWatchDto = watch
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([state])
      if (request.url === `${watchBase}/${watchId}/checks`) return json([])
      if (request.url === `${watchBase}/${watchId}`)
        return json({ ...watch, version: 6, lastCheckAt: '2026-12-07T12:05:00Z' })
      if (request.url === `${watchBase}/${watchId}/pause`) {
        if ((request.body as { expectedVersion: number }).expectedVersion === 5)
          return problem(409, 'staleVersion', 'The Worker updated this watch.')
        state = { ...watch, status: 'paused', version: 7 }
        return json(state)
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={project} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    await user.click(screen.getByRole('button', { name: 'Pause watch' }))
    await waitFor(() => expect(screen.getByText('paused')).toBeVisible())
    expect(
      requests
        .filter((request) => request.url.endsWith('/pause'))
        .map((request) => (request.body as { expectedVersion: number }).expectedVersion),
    ).toEqual([5, 6])
    expect(requests.filter((request) => request.url === `${watchBase}/${watchId}`)).toHaveLength(1)
  })

  it('surfaces denied access without fallback watch data', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase)
        return problem(403, 'projectAccessDenied', 'This project is not available to you.')
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Recurring website watches'))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'This project is not available to you.',
    )
    expect(screen.queryByText('active')).not.toBeInTheDocument()
  })

  it('keeps a failed check and its error visible without inventing a source citation', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/websites`) return json([website])
      if (request.url === watchBase) return json([{ ...watch, lastErrorCode: 'watchFetchFailed' }])
      if (request.url === `${watchBase}/${watchId}/checks`)
        return json([
          {
            ...check,
            status: 'failed',
            url: '',
            title: '',
            summary: '',
            publisher: '',
            errorCode: 'watchFetchFailed',
          },
        ])
      return unexpected(request)
    })
    await api.session()
    render(<ChiefWebsiteWatches project={{ ...project, canManage: false }} />)
    await user.click(screen.getByText('Recurring website watches'))
    await user.click(await screen.findByText(website.title, { selector: 'summary span' }))
    expect(await screen.findByText(/Check failed: watchFetchFailed/)).toBeVisible()
    expect(screen.getByText(/Latest check error: watchFetchFailed/)).toBeVisible()
    expect(screen.queryByRole('link', { name: /Source citation/ })).not.toBeInTheDocument()
  })
})
