import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { api, type ChiefProjectDto } from './api'
import { ChiefSiteScout } from './ChiefSiteScout'
import { ownerSession } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

const workspaceId = '20000000-0000-0000-0000-000000000001'
const projectId = '90000000-0000-0000-0000-000000000004'
const runId = '90000000-0000-0000-0000-000000000101'
const pageId = '90000000-0000-0000-0000-000000000102'
const path = `/api/workspaces/${workspaceId}/projects/${projectId}/scout-runs`
const seedUrl = 'https://investor.example.test/'
const pageUrl = 'https://investor.example.test/contact'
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

function page(status: string) {
  return {
    id: pageId,
    url: pageUrl,
    title: 'Contact the investment team',
    text: 'We invest in clean energy infrastructure. Email the investment team.',
    sha256: 'abc123',
    status,
    version: status === 'accepted' ? 2 : 1,
    errorCode: null,
    fetchedAt: '2026-12-13T10:00:00Z',
    contactLinks: [
      {
        kind: 'email',
        value: 'team@investor.example.test',
        label: 'Investment team',
        pageId,
        pageVersion: status === 'accepted' ? 2 : 1,
        pageSha256: 'abc123',
        pageUrl,
      },
    ],
  }
}

function run(status: string, pageStatus = 'pendingReview') {
  return {
    id: runId,
    workspaceId,
    projectId,
    targetName: 'Synthetic Investor',
    seedUrl,
    host: 'investor.example.test',
    status,
    version: status === 'awaitingReview' ? 2 : 3,
    attempts: 1,
    maxPages: 5,
    pages: status === 'queued' ? [] : [page(pageStatus)],
    card:
      pageStatus === 'accepted'
        ? {
            targetName: 'Synthetic Investor',
            host: 'investor.example.test',
            activityQuote: 'We invest in clean energy infrastructure.',
            activityPageId: pageId,
            routes: [page('accepted').contactLinks[0]],
            unknowns: ['Recent investment activity'],
          }
        : null,
    errorCode: null,
    requestedAt: '2026-12-13T09:59:00Z',
    finishedAt: status === 'queued' ? null : '2026-12-13T10:00:00Z',
  }
}

describe('site scout', () => {
  it('requires explicit consent and only shows routes as reviewed source findings after accepting a page', async () => {
    const user = userEvent.setup({ delay: null })
    let runs: unknown[] = []
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === path && request.method === 'GET') return json(runs)
      if (request.url === path && request.method === 'POST') {
        runs = [run('awaitingReview')]
        return json(run('queued'))
      }
      if (request.url === `${path}/${runId}/pages/${pageId}/review` && request.method === 'POST') {
        runs = [run('awaitingReview', 'accepted')]
        return json(runs[0])
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefSiteScout project={project} suggestedUrl={seedUrl} />)
    await screen.findByText('No site scouted yet. Choose a company and its official website.')
    await user.type(
      screen.getByRole('textbox', { name: 'Company or person' }),
      'Synthetic Investor',
    )
    const start = screen.getByRole('button', { name: 'Scout this site' })
    expect(start).toBeDisabled()
    await user.click(screen.getByRole('checkbox', { name: /Read up to five public pages/ }))
    await user.click(start)
    expect(await screen.findByText('Contact the investment team')).toBeVisible()
    expect(
      screen.queryByRole('article', { name: /Reviewed site findings/ }),
    ).not.toBeInTheDocument()
    await user.click(screen.getByText('View extracted text and links'))
    expect(screen.getByText(/Unverified until you accept/)).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Use this page' }))
    const card = await screen.findByRole('article', { name: /Reviewed site findings/ })
    expect(card).toBeVisible()
    expect(within(card).getByText('What this site says')).toBeVisible()
    expect(within(card).queryByText('What they do')).not.toBeInTheDocument()
    expect(within(card).getByText('Investment team: team@investor.example.test')).toBeVisible()
    expect(within(card).getByText('Needs a goal-specific evidence review')).toBeVisible()
    expect(within(card).getByText(/No outreach has been drafted or sent/)).toBeVisible()
    expect(requests.find((x) => x.method === 'POST' && x.url === path)?.body).toMatchObject({
      expectedProjectVersion: 3,
      targetName: 'Synthetic Investor',
      seedUrl,
      maxPages: 5,
      fetchConsent: true,
    })
    expect(requests.find((x) => x.url.endsWith('/review'))?.body).toMatchObject({
      expectedVersion: 1,
      accept: true,
    })
    expect(requests.find((x) => x.url.endsWith('/review'))?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i,
    )
  })

  it('shows saved partial work to a reader without allowing project changes', async () => {
    const user = userEvent.setup({ delay: null })
    let rows: unknown[] = [{ ...run('partial', 'accepted'), errorCode: 'sourceTimedOut' }]
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === path && request.method === 'GET') return json(rows)
      if (request.url === `${path}/${runId}?expectedVersion=3` && request.method === 'DELETE') {
        rows = []
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    const readOnly = { ...project, canManage: false, canExecute: false }
    const { rerender } = render(<ChiefSiteScout project={readOnly} />)
    expect(
      await screen.findByText(
        'Some pages could not be read. Review the available pages; missing details remain unknown.',
      ),
    ).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Scout this site' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete scout' })).not.toBeInTheDocument()
    expect(
      within(screen.getByRole('article', { name: /Reviewed site findings/ })).getByText(
        'Investment team: team@investor.example.test',
      ),
    ).toBeVisible()
    rerender(<ChiefSiteScout project={project} />)
    await user.click(screen.getByRole('button', { name: 'Delete scout' }))
    await user.click(screen.getByRole('button', { name: 'Confirm delete' }))
    await waitFor(() => expect(requests.some((x) => x.method === 'DELETE')).toBe(true))
    expect(
      await screen.findByText('No site scouted yet. Choose a company and its official website.'),
    ).toBeVisible()
  })

  it('shows a stopped run without turning a late page into a finding', async () => {
    const user = userEvent.setup({ delay: null })
    let rows: unknown[] = [{ ...run('fetching'), pages: [], card: null }]
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === path && request.method === 'GET') return json(rows)
      if (request.url === `${path}/${runId}/cancel` && request.method === 'POST') {
        rows = [{ ...run('cancelled'), pages: [], card: null }]
        return json(rows[0])
      }
      return unexpected(request)
    })
    await api.session()
    render(<ChiefSiteScout project={project} />)
    expect(await screen.findByText('Reading pages')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Stop scout' }))
    expect(await screen.findByText('Scout stopped')).toBeVisible()
    expect(screen.getByText('Find pages')).not.toHaveClass('done')
    expect(
      screen.queryByRole('article', { name: /Reviewed site findings/ }),
    ).not.toBeInTheDocument()
    expect(requests.find((x) => x.url.endsWith('/cancel'))?.body).toMatchObject({
      expectedVersion: 3,
    })
  })
})
