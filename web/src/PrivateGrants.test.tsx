import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api, type PrivateAccessDto, type SessionDto } from './api'
import { App } from './App'
import { PrivateGrants } from './PrivateGrants'
import { adminProfile, adminSession, editorMember } from './test/access-fixtures'
import {
  editorCapabilities,
  executive,
  executivePath,
  ids,
  insight,
  ownerSession,
  scope,
  workspace,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

describe('owner-only private-reference grants', () => {
  it('uses only owner-authorized candidates, confirms an absent grant at revision zero, and refreshes authorization after success', async () => {
    const user = userEvent.setup({ delay: null })
    const refreshAccess = vi.fn<() => Promise<void>>().mockResolvedValue(undefined)
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/private-access/candidates`)
        return json([editorMember.account])
      if (request.url === `${executivePath}/private-access` && request.method === 'GET')
        return json([])
      if (request.url === `${executivePath}/private-access` && request.method === 'PUT')
        return json({ accountId: ids.editor, granted: true, version: 1 })
      return unexpected(request)
    })
    await api.session()
    render(<PrivateGrants scope={scope} refreshAccess={refreshAccess} />)
    expect(await screen.findByText('Sam Rivera')).toBeVisible()
    expect(screen.getByText('Private reference does not grant Editor or Approver.')).toBeVisible()
    expect(screen.getByText('Grant revision 0 · no grant record yet')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Grant private reference for Sam Rivera' }))
    expect(requests.some((request) => request.method === 'PUT')).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Confirm grant private reference' }))
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    expect(requests.find((request) => request.method === 'PUT')?.body).toEqual({
      accountId: ids.editor,
      granted: true,
      expectedVersion: 0,
    })
    expect(requests.find((request) => request.method === 'PUT')?.headers.get('X-CSRF-TOKEN')).toBe(
      'owner-token',
    )
    expect(requests.some((request) => request.url.includes('/members'))).toBe(false)
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
  })

  it('shows stale private-grant errors, reloads the grant revision, and does not report revocation before confirmation', async () => {
    const user = userEvent.setup({ delay: null })
    const refreshAccess = vi.fn<() => Promise<void>>().mockResolvedValue(undefined)
    let grant: PrivateAccessDto = { accountId: ids.editor, granted: true, version: 7 }
    let first = true
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url.endsWith('/candidates')) return json([editorMember.account])
      if (request.method === 'GET') return json([grant])
      if (request.method === 'PUT') {
        if (first) {
          first = false
          grant = { ...grant, version: 8 }
          return problem(
            409,
            'staleVersion',
            'Private reference changed. Reload the current grant.',
          )
        }
        return json({ ...grant, granted: false, version: 9 })
      }
      return unexpected(request)
    })
    await api.session()
    render(<PrivateGrants scope={scope} refreshAccess={refreshAccess} />)
    await user.click(
      await screen.findByRole('button', { name: 'Revoke private reference for Sam Rivera' }),
    )
    await user.click(screen.getByRole('button', { name: 'Confirm revoke private reference' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('staleVersion')
    expect(screen.getByText('Private reference granted', { exact: true })).toBeVisible()
    expect(refreshAccess).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: 'Reload current grant versions' }))
    await user.click(
      await screen.findByRole('button', { name: 'Revoke private reference for Sam Rivera' }),
    )
    await user.click(screen.getByRole('button', { name: 'Confirm revoke private reference' }))
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    expect(
      requests.filter((request) => request.method === 'PUT').map((request) => request.body),
    ).toEqual([
      { accountId: ids.editor, granted: false, expectedVersion: 7 },
      { accountId: ids.editor, granted: false, expectedVersion: 8 },
    ])
    expect(screen.getByText(/Earlier external copies may still exist/)).toBeVisible()
  })

  it('does not substitute the Admin members route when the owner-only candidate endpoint denies access', async () => {
    const requests = mockApi((request) => {
      if (request.url.endsWith('/candidates'))
        return problem(403, 'capabilityDenied', 'Only the actual owner can list candidates.')
      if (request.url.endsWith('/private-access')) return json([])
      return unexpected(request)
    })
    render(<PrivateGrants scope={scope} refreshAccess={vi.fn()} />)
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Only the actual owner can list candidates.',
    )
    expect(
      screen.queryByRole('button', { name: /^Grant private reference/ }),
    ).not.toBeInTheDocument()
    expect(requests.some((request) => request.url.includes('/members'))).toBe(false)
  })

  it('masks old candidates immediately on a denied workspace change', async () => {
    const requests = mockApi((request) => {
      if (request.url.includes(ids.otherWorkspace))
        return problem(404, 'notFound', 'Private access is unavailable in this workspace.')
      if (request.url.endsWith('/candidates')) return json([editorMember.account])
      return json([])
    })
    const { rerender } = render(<PrivateGrants scope={scope} refreshAccess={vi.fn()} />)
    expect(await screen.findByText('Sam Rivera')).toBeVisible()
    rerender(
      <PrivateGrants
        scope={{ workspaceId: ids.otherWorkspace, executiveId: ids.foreignExecutive }}
        refreshAccess={vi.fn()}
      />,
    )
    expect(screen.queryByText('Sam Rivera')).not.toBeInTheDocument()
    expect(await screen.findByRole('alert')).toHaveTextContent('notFound')
    expect(requests.some((request) => request.url.includes('/members'))).toBe(false)
  })

  it('does not offer owner-only grants to an Admin who can see profile metadata but has no private capability', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session') return json(adminSession)
      if (request.url.endsWith('/executives')) return json([adminProfile])
      if (request.url.endsWith('/excerpts/eligible'))
        return problem(404, 'notFound', 'No editorial scope for this executive.')
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByText('Private intake hidden for this role')).toBeVisible()
    await user.click(screen.getByRole('button', { name: /Library Private to cleared/ }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(
      screen.queryByRole('heading', { name: 'Private-reference access' }),
    ).not.toBeInTheDocument()
    expect(requests.some((request) => request.url.endsWith('/excerpts/eligible'))).toBe(false)
    expect(requests.some((request) => request.url.includes('/private-access'))).toBe(false)
    expect(requests.some((request) => request.url.endsWith('/insights'))).toBe(false)
  })
})

describe('fresh private capabilities', () => {
  it('clears private profile/library state while refreshing and follows the fresh executive capabilities, not the workspace role union', async () => {
    const user = userEvent.setup({ delay: null })
    const storage = vi.spyOn(Storage.prototype, 'setItem')
    const editorSession: SessionDto = {
      ...ownerSession,
      user: editorMember.account,
      workspaces: [{ ...workspace, roles: ['editor', 'approver'] }],
    }
    let reads = 0
    let revoked = false
    let completeRefresh: (response: Response) => void = () => {
      throw new Error('Refresh not started')
    }
    const refreshed = new Promise<Response>((resolve) => {
      completeRefresh = resolve
    })
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session') return ++reads === 1 ? json(editorSession) : refreshed
      if (request.url.endsWith('/executives'))
        return json([
          revoked
            ? { ...adminProfile, capabilities: editorCapabilities }
            : {
                ...executive,
                capabilities: { ...editorCapabilities, readPrivate: true, internalReference: true },
              },
        ])
      if (request.url.endsWith('/insights')) return json([insight])
      if (request.url.endsWith('/excerpts') || request.url.endsWith('/excerpts/eligible'))
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByText(executive.examples)).toBeVisible()
    await user.click(screen.getByRole('button', { name: /Library Private to cleared/ }))
    await user.click(await screen.findByRole('button', { name: /Strategy private/ }))
    expect(screen.getByLabelText('Private insight text — select a passage')).toHaveValue(
      insight.text,
    )
    await user.click(screen.getByRole('button', { name: 'Refresh access' }))
    expect(
      screen.queryByLabelText('Private insight text — select a passage'),
    ).not.toBeInTheDocument()
    expect(screen.queryByText(/PRIVATE TAIL/)).not.toBeInTheDocument()
    revoked = true
    completeRefresh(json({ ...editorSession, csrfToken: 'capabilities-refreshed' }))
    expect(await screen.findByText('Your view: public editorial evidence.')).toBeVisible()
    expect(screen.queryByText(/PRIVATE TAIL/)).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByText('Private intake hidden for this role')).toBeVisible()
    expect(screen.queryByText(executive.examples)).not.toBeInTheDocument()
    expect(requests.filter((request) => request.url.endsWith('/insights'))).toHaveLength(1)
    expect(
      requests.some(
        (request) => request.url.includes('/private-access') || request.url.includes('/members'),
      ),
    ).toBe(false)
    expect(storage).not.toHaveBeenCalled()
  })

  it('keeps private content unavailable after a failed authorization refresh until a retry succeeds', async () => {
    const user = userEvent.setup({ delay: null })
    let fail = false
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return fail
          ? problem(503, 'sessionUnavailable', 'Authorization refresh is unavailable.')
          : json(ownerSession)
      if (request.url.endsWith('/executives')) return json([executive])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByLabelText('Sensitive topics & boundaries')).toHaveValue(
      executive.sensitiveTopics,
    )
    fail = true
    await user.click(screen.getByRole('button', { name: 'Refresh access' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('sessionUnavailable')
    expect(screen.queryByLabelText('Sensitive topics & boundaries')).not.toBeInTheDocument()
    expect(screen.queryByText(/Session refreshed from the server/)).not.toBeInTheDocument()
    fail = false
    await user.click(screen.getByRole('button', { name: 'Retry loading' }))
    expect(await screen.findByLabelText('Sensitive topics & boundaries')).toHaveValue(
      executive.sensitiveTopics,
    )
  })
})
