import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { AccessPage } from './Access'
import {
  api,
  type CreateInvitationRequest,
  type InvitationDto,
  type SessionDto,
  type WorkspaceDto,
} from './api'
import { App } from './App'
import {
  adminMember,
  adminProfile,
  adminSession,
  editorMember,
  invitation,
  organization,
  otherProfile,
  ownerMember,
} from './test/access-fixtures'
import { editorCapabilities, ids, ownerSession, workspace } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

const W = `/api/workspaces/${ids.workspace}`
const emptySession: SessionDto = {
  ...ownerSession,
  demoEnabled: false,
  oidcConfigured: true,
  personas: [],
  workspaces: [],
}

function accessView(refreshAccess = vi.fn<() => Promise<void>>().mockResolvedValue(undefined)) {
  return {
    refreshAccess,
    ...render(
      <AccessPage
        workspace={adminSession.workspaces[0]}
        executives={[adminProfile, otherProfile]}
        accountId={ids.admin}
        authorizationReady
        revision={0}
        refreshAccess={refreshAccess}
      />,
    ),
  }
}

describe('workspace onboarding and authoritative access refresh', () => {
  it('lets a signed-in user with zero workspaces create an organization/workspace and selects only the refreshed server grant', async () => {
    const user = userEvent.setup({ delay: null })
    const createdWorkspace: WorkspaceDto = {
      ...workspace,
      id: ids.otherWorkspace,
      name: 'New synthetic workspace',
      roles: ['admin'],
      executiveIds: [],
    }
    let hasOrganization = false
    let hasWorkspace = false
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json({
          ...emptySession,
          csrfToken: hasWorkspace
            ? 'workspace-token'
            : hasOrganization
              ? 'organization-token'
              : 'onboarding-token',
          workspaces: hasWorkspace ? [createdWorkspace] : [],
        })
      if (request.url === '/api/organizations' && request.method === 'GET')
        return json(hasOrganization ? [organization] : [])
      if (request.url === '/api/organizations' && request.method === 'POST') {
        hasOrganization = true
        return json(organization)
      }
      if (request.url === '/api/workspaces') {
        hasWorkspace = true
        return json(createdWorkspace)
      }
      if (request.url.endsWith('/executives')) return json([])
      if (request.url.endsWith('/members'))
        return json([{ ...ownerMember, roles: ['admin'], executiveIds: [], scopedGrants: [] }])
      if (request.url.endsWith('/invitations')) return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Workspace & team/ }))
    expect(await screen.findByText('No authorized workspaces')).toBeVisible()
    const teamNav = screen
      .getByRole('navigation', { name: 'Workspace sections' })
      .querySelector('[aria-current="page"]')
    expect(teamNav).toHaveTextContent('Workspace & team')
    await user.type(await screen.findByLabelText('New organization name'), organization.name)
    await user.click(screen.getByRole('button', { name: 'Create organization' }))
    await waitFor(() =>
      expect(screen.getByLabelText('Organization for new workspace')).toHaveValue(ids.organization),
    )
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Create workspace & switch' })).toBeEnabled(),
    )
    await user.type(screen.getByLabelText('New workspace name'), createdWorkspace.name)
    await user.click(screen.getByRole('button', { name: 'Create workspace & switch' }))
    await waitFor(() =>
      expect(screen.getByLabelText('Active workspace')).toHaveValue(createdWorkspace.id),
    )
    expect(await screen.findByRole('heading', { name: 'Workspace team' })).toBeVisible()
    expect(screen.getByLabelText('Active executive')).toHaveValue('')
    expect(
      requests
        .find((request) => request.url === '/api/organizations' && request.method === 'POST')
        ?.headers.get('X-CSRF-TOKEN'),
    ).toBe('onboarding-token')
    expect(requests.find((request) => request.url === '/api/workspaces')?.body).toEqual({
      organizationId: ids.organization,
      name: createdWorkspace.name,
    })
    expect(
      requests.find((request) => request.url === '/api/workspaces')?.headers.get('X-CSRF-TOKEN'),
    ).toBe('organization-token')
    expect(requests.filter((request) => request.url === '/api/session')).toHaveLength(3)
    expect(screen.queryByLabelText('Private insight')).not.toBeInTheDocument()
  })

  it('accepts a pasted token after sign-in with zero workspaces, but waits for the authoritative session before switching', async () => {
    const user = userEvent.setup({ delay: null })
    const storage = vi.spyOn(Storage.prototype, 'setItem')
    const joined: WorkspaceDto = { ...workspace, roles: ['editor'] }
    let sessionReads = 0
    let completeRefresh: (response: Response) => void = () => {
      throw new Error('Refresh not started')
    }
    const refreshed = new Promise<Response>((resolve) => {
      completeRefresh = resolve
    })
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return ++sessionReads === 1 ? json(emptySession) : refreshed
      if (request.url === '/api/organizations') return json([])
      if (request.url === '/api/invitations/accept') return json(joined)
      if (request.url.endsWith('/executives'))
        return json([{ ...adminProfile, capabilities: editorCapabilities }])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Workspace & team/ }))
    const token = 'T'.repeat(43)
    await user.type(await screen.findByLabelText('Invitation token'), token)
    await user.click(screen.getByRole('button', { name: 'Accept invitation & switch' }))
    expect(await screen.findByText(/Refreshing the session and current permissions/)).toBeVisible()
    expect(screen.getByLabelText('Active workspace')).toHaveValue('')
    expect(screen.queryByRole('option', { name: workspace.name })).not.toBeInTheDocument()
    completeRefresh(json({ ...emptySession, workspaces: [joined], csrfToken: 'joined-token' }))
    await waitFor(() => expect(screen.getByLabelText('Active workspace')).toHaveValue(workspace.id))
    expect(
      await screen.findByText('Team administration requires a workspace Admin grant.'),
    ).toBeVisible()
    expect(requests.find((request) => request.url === '/api/invitations/accept')?.body).toEqual({
      token,
    })
    expect(requests.some((request) => request.url.includes(token))).toBe(false)
    expect(storage).not.toHaveBeenCalled()
    expect(screen.getByLabelText('Invitation token')).toHaveValue('')
  })

  it.each([
    [403, 'capabilityDenied', 'Sign in as the verified invitation recipient.'],
    [409, 'invitationUnavailable', 'This invitation is expired, revoked, or already used.'],
    [404, 'notFound', 'The invitation was not found.'],
  ])(
    'shows invitation failure HTTP %s / %s without granting or discarding the token',
    async (status, code, detail) => {
      const user = userEvent.setup({ delay: null })
      const requests = mockApi((request) => {
        if (request.url === '/api/chief/conversations') return json([])
        if (request.url === '/api/session') return json(emptySession)
        if (request.url === '/api/organizations') return json([])
        if (request.url === '/api/invitations/accept') return problem(status, code, detail)
        return unexpected(request)
      })
      render(<App />)
      await user.click(await screen.findByText('Communications', { selector: 'summary' }))
      await user.click(await screen.findByRole('button', { name: /Workspace & team/ }))
      await user.type(await screen.findByLabelText('Invitation token'), 'T'.repeat(43))
      await user.click(screen.getByRole('button', { name: 'Accept invitation & switch' }))
      expect(await screen.findByRole('alert')).toHaveTextContent(code)
      expect(screen.getByRole('alert')).toHaveTextContent(detail)
      expect(screen.getByLabelText('Invitation token')).toHaveValue('T'.repeat(43))
      expect(screen.getByLabelText('Active workspace')).toHaveValue('')
      expect(requests.filter((request) => request.url === '/api/session')).toHaveLength(1)
      expect(requests.some((request) => request.url.endsWith('/executives'))).toBe(false)
    },
  )

  it('does not turn a successful command followed by failed session refresh into an access success', async () => {
    const user = userEvent.setup({ delay: null })
    let accepted = false
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return accepted
          ? problem(503, 'sessionUnavailable', 'Permissions could not be refreshed.')
          : json(emptySession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === '/api/invitations/accept') {
        accepted = true
        return json(workspace)
      }
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Workspace & team/ }))
    await user.type(await screen.findByLabelText('Invitation token'), 'T'.repeat(43))
    await user.click(screen.getByRole('button', { name: 'Accept invitation & switch' }))
    expect((await screen.findAllByRole('alert'))[0]).toHaveTextContent('sessionUnavailable')
    expect(screen.getByLabelText('Active workspace')).toHaveValue('')
    expect(screen.queryByText(/Session refreshed from the server/)).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Workspace team' })).not.toBeInTheDocument()
  })
})

describe('scoped team management', () => {
  it('serializes the exact per-profile role grid, never the workspace/member role union', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([organization])
      if (request.url === `${W}/members`) return json([adminMember, editorMember])
      if (request.url === `${W}/invitations`) return json([])
      if (request.url === `${W}/members/${ids.editor}`)
        return json({ ...editorMember, version: 20 })
      return unexpected(request)
    })
    await api.session()
    const { refreshAccess } = accessView()
    await user.click(await screen.findByRole('button', { name: 'Manage Sam Rivera' }))
    const form = screen.getByRole('form', { name: 'Roles for Sam Rivera' })
    expect(within(form).getByLabelText('Avery Morgan: Editor')).toBeChecked()
    expect(within(form).getByLabelText('Avery Morgan: Approver')).not.toBeChecked()
    expect(within(form).getByLabelText('Jordan Ellis: Editor')).not.toBeChecked()
    expect(within(form).getByLabelText('Jordan Ellis: Approver')).toBeChecked()
    await user.click(within(form).getByLabelText('Avery Morgan: Approver'))
    await user.click(within(form).getByLabelText(/Workspace Admin —/))
    await user.click(within(form).getByRole('button', { name: 'Save scoped roles' }))
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    const update = requests.find((request) => request.method === 'PUT')
    expect(update?.body).toEqual({
      expectedVersion: 19,
      roles: ['admin'],
      executiveIds: [],
      scopedGrants: [
        { executiveId: ids.executive, roles: ['editor', 'approver'] },
        { executiveId: ids.otherExecutive, roles: ['approver'] },
      ],
      active: true,
    })
    expect(update?.headers.get('X-CSRF-TOKEN')).toBe('admin-token')
    expect(JSON.stringify(update?.body)).not.toContain('privateReference')
    expect(within(form).getByText('Private reference (read-only)')).toBeVisible()
  })

  it('sends an explicit empty scoped array to remove editorial roles, without writing ownership or private reference', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`) return json([ownerMember])
      if (request.url === `${W}/invitations`) return json([])
      if (request.method === 'PUT')
        return json({ ...ownerMember, roles: ['executive'], version: 13 })
      return unexpected(request)
    })
    await api.session()
    const { refreshAccess } = accessView()
    await user.click(await screen.findByRole('button', { name: 'Manage Avery Morgan' }))
    const form = screen.getByRole('form', { name: 'Roles for Avery Morgan' })
    const ownedProfile = within(form).getByRole('row', { name: /Avery Morgan CEO/ })
    expect(within(ownedProfile).getByText('Owner (read-only)')).toBeVisible()
    expect(
      within(form).queryByRole('checkbox', { name: /Executive|Owner/ }),
    ).not.toBeInTheDocument()
    await user.click(within(form).getByLabelText('Avery Morgan: Editor'))
    await user.click(within(form).getByLabelText('Avery Morgan: Approver'))
    await user.click(within(form).getByRole('button', { name: 'Save scoped roles' }))
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    expect(requests.find((request) => request.method === 'PUT')?.body).toEqual({
      expectedVersion: 12,
      roles: [],
      executiveIds: [],
      scopedGrants: [],
      active: true,
    })
  })

  it('requires deactivation confirmation and displays last-Admin 409 without optimistic removal', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`) return json([adminMember])
      if (request.url === `${W}/invitations`) return json([])
      if (request.method === 'PUT')
        return problem(409, 'lastAdmin', 'Keep at least one active workspace administrator.')
      return unexpected(request)
    })
    await api.session()
    const { refreshAccess } = accessView()
    await user.click(await screen.findByRole('button', { name: 'Manage Alex Brooks' }))
    await user.click(screen.getByRole('button', { name: 'Deactivate member…' }))
    expect(requests.some((request) => request.method === 'PUT')).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Confirm deactivate' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('lastAdmin')
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Keep at least one active workspace administrator.',
    )
    expect(screen.getByText('Active', { exact: true })).toBeVisible()
    expect(requests.find((request) => request.method === 'PUT')?.body).toMatchObject({
      active: false,
      expectedVersion: 8,
      roles: ['admin'],
      executiveIds: [],
      scopedGrants: [],
    })
    expect(refreshAccess).not.toHaveBeenCalled()
  })

  it('shows inactive members and confirms reactivation explicitly without pretending removed roles return', async () => {
    const user = userEvent.setup({ delay: null })
    const inactive = {
      ...ownerMember,
      active: false,
      roles: [],
      scopedGrants: [{ executiveId: ids.executive, roles: ['executive'], privateReference: false }],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`) return json([inactive])
      if (request.url === `${W}/invitations`) return json([])
      if (request.method === 'PUT') return json({ ...inactive, active: true, version: 13 })
      return unexpected(request)
    })
    await api.session()
    const { refreshAccess } = accessView()
    expect(await screen.findByText('Inactive', { exact: true })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Manage Avery Morgan' }))
    const form = screen.getByRole('form', { name: 'Roles for Avery Morgan' })
    expect(within(form).getByLabelText('Avery Morgan: Editor')).toBeDisabled()
    await user.click(within(form).getByRole('button', { name: 'Reactivate member…' }))
    expect(requests.some((request) => request.method === 'PUT')).toBe(false)
    await user.click(within(form).getByRole('button', { name: 'Confirm reactivate' }))
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    expect(requests.find((request) => request.method === 'PUT')?.body).toEqual({
      expectedVersion: 12,
      roles: [],
      executiveIds: [],
      scopedGrants: [],
      active: true,
    })
  })

  it('refreshes current session roles/capabilities after a membership update instead of trusting the successful member response', async () => {
    const user = userEvent.setup({ delay: null })
    let updated = false
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json(
          updated
            ? {
                ...adminSession,
                csrfToken: 'fresh-member-token',
                workspaces: [{ ...workspace, roles: ['editor'] }],
              }
            : adminSession,
        )
      if (request.url === '/api/organizations') return json([organization])
      if (request.url === `${W}/executives`)
        return json([
          {
            ...adminProfile,
            capabilities: updated ? editorCapabilities : adminProfile.capabilities,
          },
        ])
      if (request.url === `${W}/members`) return json([adminMember])
      if (request.url === `${W}/invitations`) return json([])
      if (request.url === `${W}/members/${ids.admin}`) {
        updated = true
        return json({ ...adminMember, roles: [], scopedGrants: [], version: 9 })
      }
      if (request.url === '/api/auth/logout') return json({ signedOut: true })
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(await screen.findByRole('button', { name: /Workspace & team/ }))
    await user.click(await screen.findByRole('button', { name: 'Manage Alex Brooks' }))
    const form = screen.getByRole('form', { name: 'Roles for Alex Brooks' })
    await user.click(within(form).getByLabelText(/Workspace Admin —/))
    await user.click(within(form).getByLabelText('Avery Morgan: Editor'))
    await user.click(within(form).getByRole('button', { name: 'Save scoped roles' }))
    expect(
      await screen.findByText('Team administration requires a workspace Admin grant.'),
    ).toBeVisible()
    expect(screen.queryByRole('heading', { name: 'Workspace team' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Sign out' }))
    await waitFor(() =>
      expect(requests.find((request) => request.url === '/api/auth/logout')).toBeDefined(),
    )
    expect(
      requests.find((request) => request.url === '/api/auth/logout')?.headers.get('X-CSRF-TOKEN'),
    ).toBe('fresh-member-token')
    expect(
      requests.filter((request) => request.url === `${W}/executives`).length,
    ).toBeGreaterThanOrEqual(2)
  })

  it('surfaces a denied workspace member endpoint without borrowing another workspace’s team', async () => {
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`)
        return problem(404, 'notFound', 'This workspace team is unavailable.')
      if (request.url === `${W}/invitations`)
        return problem(403, 'capabilityDenied', 'Invitation administration is denied.')
      return unexpected(request)
    })
    await api.session()
    accessView()
    expect(await screen.findByText('This workspace team is unavailable.')).toBeVisible()
    expect(await screen.findByText('Invitation administration is denied.')).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Manage Alex Brooks' })).not.toBeInTheDocument()
    expect(requests.some((request) => request.url.includes(ids.otherWorkspace))).toBe(false)
  })
})

describe('one-time invitations', () => {
  it('creates exact scoped grants with bounded expiry, reveals/copies only on request, and keeps tokens out of storage/URLs', async () => {
    const user = userEvent.setup({ delay: null })
    const storage = vi.spyOn(Storage.prototype, 'setItem')
    const clipboard = vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValue(undefined)
    const token = 'C'.repeat(43)
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`) return json([adminMember])
      if (request.url === `${W}/invitations` && request.method === 'GET') return json([])
      if (request.url === `${W}/invitations` && request.method === 'POST')
        return json({ invitation, token })
      return unexpected(request)
    })
    await api.session()
    const { refreshAccess } = accessView()
    const form = screen.getByRole('form', { name: 'Create invitation' })
    await user.type(within(form).getByLabelText('Verified recipient email'), invitation.email)
    await user.selectOptions(within(form).getByLabelText('Invitation expires in'), '1')
    await user.click(within(form).getByLabelText('Avery Morgan: Editor'))
    await user.click(within(form).getByLabelText('Jordan Ellis: Approver'))
    const before = Date.now()
    await user.click(within(form).getByRole('button', { name: 'Create one-time invitation' }))
    expect(await screen.findByLabelText('One-time invitation token')).toHaveValue(token)
    expect(clipboard).not.toHaveBeenCalled()
    await waitFor(() => expect(refreshAccess).toHaveBeenCalledOnce())
    const body = requests.find((request) => request.method === 'POST')
      ?.body as CreateInvitationRequest
    expect(body).toMatchObject({
      email: invitation.email,
      roles: [],
      executiveIds: [],
      scopedGrants: [
        { executiveId: ids.executive, roles: ['editor'] },
        { executiveId: ids.otherExecutive, roles: ['approver'] },
      ],
    })
    const duration = Date.parse(body.expiresAt) - before
    expect(duration).toBeGreaterThanOrEqual(3_660_000)
    expect(duration).toBeLessThan(3_670_000)
    await user.click(screen.getByRole('button', { name: 'Copy invitation token' }))
    expect(clipboard).toHaveBeenCalledWith(token)
    expect(await screen.findByText('Invitation token copied by your request.')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Hide token permanently' }))
    expect(screen.queryByLabelText('One-time invitation token')).not.toBeInTheDocument()
    expect(requests.some((request) => request.url.includes(token))).toBe(false)
    expect(storage).not.toHaveBeenCalled()
  })

  it('shows stale invitation revocation and requires reload/current version before confirmed revocation', async () => {
    const user = userEvent.setup({ delay: null })
    let current: InvitationDto = invitation
    let first = true
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(adminSession)
      if (request.url === '/api/organizations') return json([])
      if (request.url === `${W}/members`) return json([adminMember])
      if (request.url === `${W}/invitations`) return json([current])
      if (request.url.endsWith('/revoke')) {
        if (first) {
          first = false
          current = { ...invitation, version: 4 }
          return problem(409, 'staleVersion', 'Reload the current invitation revision.')
        }
        current = { ...current, status: 'revoked', version: 5 }
        return json(current)
      }
      return unexpected(request)
    })
    await api.session()
    accessView()
    await user.click(
      await screen.findByRole('button', { name: `Revoke invitation for ${invitation.email}` }),
    )
    await user.click(screen.getByRole('button', { name: 'Confirm revoke invitation' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('staleVersion')
    expect(screen.getByText('pending', { exact: true })).toBeVisible()
    expect(screen.queryByText('revoked', { exact: true })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reload invitations' }))
    await user.click(
      await screen.findByRole('button', { name: `Revoke invitation for ${invitation.email}` }),
    )
    await user.click(screen.getByRole('button', { name: 'Confirm revoke invitation' }))
    expect(await screen.findByText('revoked', { exact: true })).toBeVisible()
    expect(
      requests.filter((request) => request.url.endsWith('/revoke')).map((request) => request.body),
    ).toEqual([{ expectedVersion: 3 }, { expectedVersion: 4 }])
  })
})
