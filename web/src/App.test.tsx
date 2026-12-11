import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CreateExecutiveRequest, ExecutiveDto } from './api'
import { App } from './App'
import {
  anonymousSession,
  editorCapabilities,
  executive,
  ids,
  ownerSession,
  workspace,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'
import { adminMember, adminSession, noCapabilities, ownerMember } from './test/access-fixtures'

async function expandCommunications() {
  await userEvent
    .setup({ delay: null })
    .click(await screen.findByText('Communications', { selector: 'summary' }))
}

describe('session, capability and scope boundaries', () => {
  it('signs in the selected persona, refreshes CSRF, and never requests private endpoints for an editor', async () => {
    const user = userEvent.setup({ delay: null })
    let authenticated = false
    const editorSession = {
      ...ownerSession,
      csrfToken: 'editor-refreshed-token',
      user: { id: ids.editor, name: 'Sam Rivera', email: 'sam@example.test' },
      workspaces: [{ ...workspace, roles: ['editor'] }],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json(authenticated ? editorSession : anonymousSession)
      if (request.url === '/api/auth/demo') {
        authenticated = true
        return json(editorSession.user)
      }
      if (request.url === '/api/auth/logout') {
        authenticated = false
        return json({ signedOut: true })
      }
      if (request.url === `/api/workspaces/${ids.workspace}/executives`)
        return json([
          { ...executive, sensitiveTopics: '', examples: '', capabilities: editorCapabilities },
        ])
      if (request.url.endsWith('/excerpts/eligible')) return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.selectOptions(await screen.findByLabelText('Local demo persona'), ids.editor)
    await user.click(screen.getByRole('button', { name: /Enter local workspace/ }))
    const communications = await screen.findByText('Communications', { selector: 'summary' })
    expect(communications.closest('details')).not.toHaveAttribute('open')
    await user.click(communications)
    expect(communications.closest('details')).toHaveAttribute('open')
    await user.click(screen.getByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByLabelText('Active executive')).toHaveValue(ids.executive)
    await user.click(screen.getByRole('button', { name: /Library Private to cleared/ }))
    expect(await screen.findByText('Nothing is cleared for public use yet')).toBeVisible()
    expect(screen.queryByLabelText('Private insight')).not.toBeInTheDocument()
    expect(screen.queryByText('PRIVATE PROFILE BOUNDARIES')).not.toBeInTheDocument()
    expect(
      screen.queryByRole('button', { name: /clear this exact excerpt/i }),
    ).not.toBeInTheDocument()
    expect(requests.some((request) => /\/insights|\/excerpts$|\/history/.test(request.url))).toBe(
      false,
    )
    expect(requests.find((request) => request.url === '/api/auth/demo')?.body).toEqual({
      personaId: ids.editor,
    })
    expect(
      requests.find((request) => request.url === '/api/auth/demo')?.headers.get('X-CSRF-TOKEN'),
    ).toBe('anonymous-token')

    await user.click(screen.getByRole('button', { name: 'Sign out' }))
    expect(await screen.findByLabelText('Local demo persona')).toBeVisible()
    expect(
      requests.find((request) => request.url === '/api/auth/logout')?.headers.get('X-CSRF-TOKEN'),
    ).toBe('editor-refreshed-token')
    expect(requests.filter((request) => request.url === '/api/session')).toHaveLength(3)
  })

  it('does not treat workspace admin as private, editing or approval authority', async () => {
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json({
          ...ownerSession,
          user: { id: ids.admin, name: 'Alex Brooks', email: 'alex@example.test' },
          workspaces: [{ ...workspace, roles: ['admin'], executiveIds: [] }],
        })
      if (request.url === `/api/workspaces/${ids.workspace}/executives`) return json([])
      return unexpected(request)
    })
    render(<App />)
    await expandCommunications()
    await userEvent
      .setup({ delay: null })
      .click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByText('No assigned executive profiles')).toBeVisible()
    expect(screen.getByRole('button', { name: '+ Create executive profile' })).toBeVisible()
    expect(screen.queryByLabelText('Private insight')).not.toBeInTheDocument()
    expect(requests).toHaveLength(3)
  })

  it('does not offer Admin-only profile creation to an Executive without Admin membership', async () => {
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `/api/workspaces/${ids.workspace}/executives`) return json([executive])
      return unexpected(request)
    })
    render(<App />)
    await expandCommunications()
    await userEvent
      .setup({ delay: null })
      .click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByLabelText('Active executive')).toHaveValue(ids.executive)
    expect(
      screen.queryByRole('button', { name: /Create.*executive profile/ }),
    ).not.toBeInTheDocument()
  })

  it('lets Admin choose an active different owner without inventing editorial or private rights, then refreshes the session', async () => {
    const user = userEvent.setup({ delay: null })
    const createdId = '30000000-0000-0000-0000-000000000010'
    let created: ExecutiveDto | undefined
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json({ ...adminSession, csrfToken: created ? 'new-admin-token' : 'admin-token' })
      if (request.url === `/api/workspaces/${ids.workspace}/executives` && request.method === 'GET')
        return json(created ? [created] : [])
      if (request.url.endsWith('/members'))
        return json([
          adminMember,
          ownerMember,
          {
            ...ownerMember,
            account: {
              id: ids.approver,
              name: 'Inactive candidate',
              email: 'inactive@example.test',
            },
            active: false,
          },
        ])
      if (
        request.url === `/api/workspaces/${ids.workspace}/executives` &&
        request.method === 'POST'
      ) {
        const body = request.body as CreateExecutiveRequest
        created = {
          ...executive,
          ...body,
          id: createdId,
          version: 1,
          capabilities: {
            ...noCapabilities,
          },
          audience: '',
          positioning: '',
        }
        return json(created)
      }
      return unexpected(request)
    })
    render(<App />)
    await expandCommunications()
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    await user.click(await screen.findByRole('button', { name: '+ Create executive profile' }))
    expect(screen.getByText('Creation does not grant editorial or approval access.')).toBeVisible()
    await user.selectOptions(await screen.findByLabelText('Profile owner'), ids.owner)
    expect(screen.queryByRole('option', { name: /Inactive candidate/ })).not.toBeInTheDocument()
    await user.type(screen.getByLabelText('Executive name'), 'New Avery Synthetic')
    await user.type(screen.getByLabelText('Title / role'), 'CEO')
    await user.type(screen.getByLabelText('Primary audience'), 'Synthetic leaders')
    await user.type(
      screen.getByLabelText('Positioning & point of view'),
      'Evidence-led synthetic decisions.',
    )
    await user.click(screen.getByRole('button', { name: 'Create profile' }))
    await waitFor(() => expect(screen.getByLabelText('Active executive')).toHaveValue(createdId))
    expect(await screen.findByText('Private intake hidden for this role')).toBeVisible()
    expect(screen.queryByLabelText('Primary audience')).not.toBeInTheDocument()
    expect(requests.find((request) => request.method === 'POST')?.body).toMatchObject({
      ownerAccountId: ids.owner,
      name: 'New Avery Synthetic',
    })
    expect(requests.filter((request) => request.url === '/api/session')).toHaveLength(2)
    await user.click(screen.getByRole('button', { name: /Editor The writing desk/ }))
    expect(await screen.findByText('No editorial assignment')).toBeVisible()
    expect(
      screen.queryByRole('button', { name: /Generate evidence-grounded draft/ }),
    ).not.toBeInTheDocument()
    expect(requests.some((request) => request.url.includes('/drafts'))).toBe(false)
  })

  it('keeps new-profile form text and shows server denial rather than implying successful creation or grants', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json({
          ...ownerSession,
          user: { id: ids.admin, name: 'Alex Brooks', email: 'alex@example.test' },
          workspaces: [{ ...workspace, roles: ['admin'], executiveIds: [] }],
        })
      if (request.url === `/api/workspaces/${ids.workspace}/executives` && request.method === 'GET')
        return json([])
      if (request.url.endsWith('/members')) return json([adminMember, ownerMember])
      if (request.method === 'POST')
        return problem(
          403,
          'capabilityDenied',
          'Profile creation permission is no longer available.',
        )
      return unexpected(request)
    })
    render(<App />)
    await expandCommunications()
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    await user.click(await screen.findByRole('button', { name: '+ Create executive profile' }))
    await user.selectOptions(await screen.findByLabelText('Profile owner'), ids.owner)
    await user.type(screen.getByLabelText('Executive name'), 'Synthetic unsaved owner')
    await user.type(screen.getByLabelText('Title / role'), 'CEO')
    await user.type(screen.getByLabelText('Primary audience'), 'Synthetic leaders')
    await user.type(
      screen.getByLabelText('Positioning & point of view'),
      'A retained synthetic brief.',
    )
    await user.click(screen.getByRole('button', { name: 'Create profile' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Profile creation permission is no longer available.',
    )
    expect(screen.getByLabelText('Executive name')).toHaveValue('Synthetic unsaved owner')
    expect(screen.queryByText(/Profile saved to the server/)).not.toBeInTheDocument()
    expect(
      screen.queryByText('Editorial roles need an explicit assignment.'),
    ).not.toBeInTheDocument()
  })

  it('masks the old executive immediately when a different workspace is denied', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/session')
        return json({
          ...ownerSession,
          workspaces: [
            workspace,
            { ...workspace, id: ids.otherWorkspace, name: 'Harbor Analytics (synthetic)' },
          ],
        })
      if (request.url === `/api/workspaces/${ids.workspace}/executives`) return json([executive])
      if (request.url === `/api/workspaces/${ids.otherWorkspace}/executives`)
        return problem(404, 'notFound', 'This workspace is not available.')
      return unexpected(request)
    })
    render(<App />)
    await expandCommunications()
    await user.click(await screen.findByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByLabelText('Sensitive topics & boundaries')).toHaveValue(
      'PRIVATE PROFILE BOUNDARIES',
    )
    await user.selectOptions(screen.getByLabelText('Active workspace'), ids.otherWorkspace)
    expect(await screen.findByRole('alert')).toHaveTextContent('This workspace is not available.')
    expect(screen.queryByLabelText('Sensitive topics & boundaries')).not.toBeInTheDocument()
    expect(screen.queryByRole('option', { name: /Avery Morgan · CEO/ })).not.toBeInTheDocument()
    expect(screen.queryByText('Start with a point of view.')).not.toBeInTheDocument()
  })

  it('surfaces an unavailable backend and retries the anonymous session without a mock-data fallback', async () => {
    const user = userEvent.setup({ delay: null })
    let failed = true
    mockApi(() => {
      if (failed) throw new TypeError('offline')
      return json({ ...anonymousSession, demoEnabled: false, personas: [] })
    })
    render(<App />)
    expect(await screen.findByRole('alert')).toHaveTextContent('port 5180')
    expect(screen.queryByLabelText('Local demo persona')).not.toBeInTheDocument()
    failed = false
    await user.click(screen.getByRole('button', { name: 'Retry loading' }))
    await waitFor(() => expect(screen.getByText('Sign-in is not configured')).toBeVisible())
    expect(screen.queryByLabelText('Local demo persona')).not.toBeInTheDocument()
  })
})
