import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api, type ChiefProjectDto } from './api'
import { ChiefDiscovery } from './ChiefDiscovery'
import { ownerSession } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

const workspaceId = '20000000-0000-0000-0000-000000000001'
const projectId = '90000000-0000-0000-0000-000000000004'
const path = `/api/workspaces/${workspaceId}/projects/${projectId}/discovery-runs`
const candidateUrl = 'https://fixtures.example.test/founder-site'
const project: ChiefProjectDto = {
  id: projectId,
  workspaceId,
  sourceConversationId: '90000000-0000-0000-0000-000000000001',
  title: 'Fundraising',
  goal: 'Find investors for clean energy infrastructure',
  outcome: 'A reviewed shortlist',
  firstDayPlan: 'Find official investor mandates',
  status: 'active',
  version: 3,
  assignments: [],
  dueBasis: 'unset',
  priorityReason: '',
  canManage: true,
  canExecute: true,
}

describe('public source discovery', () => {
  it('needs explicit search consent and keeps hits unverified until website review', async () => {
    const user = userEvent.setup({ delay: null })
    const onChooseWebsite = vi.fn()
    let runs: unknown[] = []
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === path && request.method === 'GET') return json(runs)
      if (request.url === path && request.method === 'POST') {
        runs = [
          {
            id: '90000000-0000-0000-0000-000000000099',
            workspaceId,
            projectId,
            query: 'Find investors for clean energy infrastructure',
            maxCandidates: 5,
            status: 'completed',
            version: 3,
            attempts: 1,
            candidates: [
              {
                url: candidateUrl,
                title: 'Official mandate',
                foundAt: '2026-12-12T12:00:00Z',
                fetchAvailable: true,
              },
            ],
            errorCode: null,
            requestedAt: '2026-12-12T11:59:00Z',
            finishedAt: '2026-12-12T12:00:00Z',
          },
        ]
        return json(runs[0])
      }
      if (
        request.url.startsWith(`${path}/90000000-0000-0000-0000-000000000099?expectedVersion=`) &&
        request.method === 'DELETE'
      ) {
        runs = []
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefDiscovery project={project} onChooseWebsite={onChooseWebsite} />)
    await user.click(screen.getByText('Run another public search'))
    await user.type(screen.getByLabelText('What should we find?'), project.goal)
    const start = screen.getByRole('button', { name: 'Find sources' })
    expect(start).toBeDisabled()
    await user.click(screen.getByLabelText('Send this query for public web search'))
    await user.click(start)
    expect(await screen.findByText('Official mandate')).toBeVisible()
    expect(screen.getByText(/Unverified search result/)).toBeVisible()
    expect(requests.find((x) => x.method === 'POST')?.body).toMatchObject({
      query: project.goal,
      searchConsent: true,
      expectedProjectVersion: 3,
    })
    await user.click(screen.getByRole('button', { name: 'Investigate this option' }))
    expect(onChooseWebsite).toHaveBeenCalledWith(candidateUrl, 'Official mandate')
    await waitFor(() => expect(requests.filter((x) => x.method === 'POST')).toHaveLength(1))
    await user.click(screen.getByRole('button', { name: 'Delete search history' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete search history' }))
    expect(
      await screen.findByText('No public research has started for this project.'),
    ).toBeVisible()
    expect(requests.filter((x) => x.method === 'DELETE')).toHaveLength(1)
  })
})
