import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api } from './api'
import { ChiefProjectWebsites } from './ChiefProjectWebsites'
import { ownerSession } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

const workspaceId = '20000000-0000-0000-0000-000000000001'
const projectId = '90000000-0000-0000-0000-000000000004'
const base = `/api/workspaces/${workspaceId}/projects/${projectId}/websites`

describe('project website knowledge', () => {
  it('opens the review control when Researcher requests a source', async () => {
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json([])
      return unexpected(request)
    })
    await api.session()
    const view = render(
      <ChiefProjectWebsites workspaceId={workspaceId} projectId={projectId} requestOpenToken={0} />,
    )
    expect(screen.getByLabelText('Website URL')).not.toBeVisible()
    view.rerender(
      <ChiefProjectWebsites workspaceId={workspaceId} projectId={projectId} requestOpenToken={1} />,
    )
    expect(await screen.findByLabelText('Website URL')).toBeVisible()
  })

  it('prefills a chosen discovery URL without fetching it', async () => {
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json([])
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefProjectWebsites
        workspaceId={workspaceId}
        projectId={projectId}
        requestOpenToken={1}
        suggestedUrl="https://fixtures.example.test/founder-site"
      />,
    )
    expect(await screen.findByLabelText('Website URL')).toHaveValue(
      'https://fixtures.example.test/founder-site',
    )
    expect(requests.filter((item) => item.method === 'POST')).toHaveLength(0)
  })

  it('fetches only after consent and accepts reviewed text as internal context', async () => {
    const user = userEvent.setup({ delay: null })
    const onAccepted = vi.fn()
    let status = 'pendingReview'
    let created = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json(created ? [website()] : [])
      if (request.url === base && request.method === 'POST') {
        created = true
        return json(website())
      }
      if (request.url === `${base}/${website().id}/review`) {
        status = 'accepted'
        return json(website())
      }
      if (request.url.startsWith(`${base}/${website().id}?expectedVersion=`)) {
        created = false
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    function website() {
      return {
        id: '90000000-0000-0000-0000-000000000009',
        workspaceId,
        projectId,
        url: 'https://fixtures.example.test/founder-site',
        title: 'Synthetic founder website',
        summary: 'Synthetic public description of a venture.',
        publisher: 'fixtures.example.test',
        warnings: ['websitePageRequiresReview'],
        status,
        errorCode: null,
        version: status === 'accepted' ? 3 : 2,
        requestedAt: '2026-12-06T12:00:00Z',
        fetchedAt: '2026-12-06T12:00:01Z',
        reviewedAt: status === 'accepted' ? '2026-12-06T12:00:02Z' : null,
      }
    }
    await api.session()
    render(
      <ChiefProjectWebsites
        workspaceId={workspaceId}
        projectId={projectId}
        onAccepted={onAccepted}
      />,
    )
    await user.click(screen.getByText('Project website knowledge'))
    const fetchButton = screen.getByRole('button', { name: 'Fetch for review' })
    expect(fetchButton).toBeDisabled()
    expect(requests.filter((item) => item.method === 'POST')).toHaveLength(0)
    await user.type(screen.getByLabelText('Website URL'), website().url)
    await user.click(screen.getByLabelText('Fetch this website for this project'))
    await user.click(fetchButton)
    expect(await screen.findByText('Synthetic public description of a venture.')).toBeVisible()
    expect(screen.getByText(/not a confirmed founder statement/)).toBeVisible()
    const fetch = requests.find((item) => item.url === base && item.method === 'POST')
    expect(fetch?.body).toMatchObject({ url: website().url, fetchConsent: true })
    await user.click(screen.getByRole('button', { name: 'Accept as internal context' }))
    await waitFor(() => expect(screen.getByText(/accepted/)).toBeVisible())
    expect(onAccepted).toHaveBeenCalledOnce()
    const review = requests.find((item) => item.url.endsWith('/review'))
    expect(review?.body).toMatchObject({ expectedVersion: 2, accept: true })
    await user.click(screen.getByRole('button', { name: 'Remove project website' }))
    await waitFor(() =>
      expect(screen.getByText('No website has been reviewed for this project.')).toBeVisible(),
    )
  })
})
