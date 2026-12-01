import { describe, expect, it } from 'vitest'
import { ApiError, EditorialApi } from './api'
import {
  anonymousSession,
  approvedDraft,
  executive,
  executivePath,
  ids,
  insight,
  ownerSession,
  scope,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'
import { adminMember, adminSession, invitation, organization } from './test/access-fixtures'

describe('same-origin session and antiforgery lifecycle', () => {
  it('uses the anonymous token for selected-persona login, then refreshes tokens after login and logout', async () => {
    let signedIn = false
    let signedOut = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session')
        return json(
          signedIn
            ? ownerSession
            : {
                ...anonymousSession,
                csrfToken: signedOut ? 'signed-out-token' : 'anonymous-token',
              },
        )
      if (request.url === '/api/auth/demo') {
        signedIn = true
        return json(ownerSession.user)
      }
      if (request.url === `${executivePath}/insights`) return json(insight)
      if (request.url === '/api/auth/logout') {
        signedIn = false
        signedOut = true
        return json({ signedOut: true })
      }
      if (request.url === `/api/workspaces/${ids.workspace}/executives`) return json(executive)
      return unexpected(request)
    })

    const client = new EditorialApi()
    await client.session()
    expect((await client.login(ids.owner)).authenticated).toBe(true)
    await client.createInsight(scope, {
      text: insight.text,
      speaker: insight.speaker,
      context: insight.context,
      source: insight.source,
      sourceDate: insight.sourceDate,
      topic: insight.topic,
    })
    expect((await client.logout()).authenticated).toBe(false)
    await client.createExecutive(ids.workspace, {
      name: 'Synthetic name',
      title: 'CEO',
      audience: 'Leaders',
      positioning: 'Clarity',
      examples: '',
      sensitiveTopics: '',
      ownerAccountId: ids.owner,
    })

    expect(requests.map((request) => `${request.method} ${request.url}`)).toEqual([
      'GET /api/session',
      'POST /api/auth/demo',
      'GET /api/session',
      `POST ${executivePath}/insights`,
      'POST /api/auth/logout',
      'GET /api/session',
      `POST /api/workspaces/${ids.workspace}/executives`,
    ])
    expect(requests[1]?.body).toEqual({ personaId: ids.owner })
    expect(requests[1]?.headers.get('X-CSRF-TOKEN')).toBe('anonymous-token')
    expect(requests[3]?.headers.get('X-CSRF-TOKEN')).toBe('owner-token')
    expect(requests[4]?.headers.get('X-CSRF-TOKEN')).toBe('owner-token')
    expect(requests[6]?.headers.get('X-CSRF-TOKEN')).toBe('signed-out-token')
    for (const request of requests) {
      expect(request.credentials).toBe('same-origin')
      expect(request.cache).toBe('no-store')
      expect(request.headers.has('X-User-Id')).toBe(false)
    }
  })

  it('never sends an unsafe request without a session token', async () => {
    const requests = mockApi(unexpected)
    await expect(new EditorialApi().login(ids.owner)).rejects.toThrow('security token is missing')
    expect(requests).toHaveLength(0)
  })

  it('retains Problem Details including stale revisions, field errors and trace references', async () => {
    mockApi((request) =>
      request.url === '/api/session'
        ? json(ownerSession)
        : problem(409, 'staleVersion', 'Current revision is 19.', {
            expectedVersion: ['Reload before retrying.'],
          }),
    )
    const client = new EditorialApi()
    await client.session()
    const error = await client
      .command(scope, ids.draft, 'approve', {
        expectedVersion: 17,
        versionId: ids.version,
        note: '',
      })
      .catch((cause: unknown) => cause)
    expect(error).toBeInstanceOf(ApiError)
    if (!(error instanceof ApiError)) throw new Error('Expected typed API error')
    expect(error.problem).toMatchObject({
      status: 409,
      code: 'staleVersion',
      traceId: 'test-trace',
      errors: { expectedVersion: ['Reload before retrying.'] },
    })
  })

  describe('Access routes use the same same-origin/CSRF client', () => {
    it('uses exact scoped requests and versions, with tokens only in JSON bodies', async () => {
      const W = `/api/workspaces/${ids.workspace}`
      const token = 'T'.repeat(43)
      const requests = mockApi((request) => {
        if (request.url === '/api/session') return json(adminSession)
        if (request.url === '/api/organizations')
          return json(request.method === 'GET' ? [organization] : organization)
        if (request.url === '/api/workspaces') return json(adminSession.workspaces[0])
        if (request.url === `${W}/members`) return json([adminMember])
        if (request.url === `${W}/members/${ids.admin}`) return json(adminMember)
        if (request.url === `${W}/invitations`)
          return json(request.method === 'GET' ? [invitation] : { invitation, token })
        if (request.url.endsWith('/revoke')) return json({ ...invitation, status: 'revoked' })
        if (request.url === '/api/invitations/accept') return json(adminSession.workspaces[0])
        if (request.url === `${executivePath}/private-access/candidates`)
          return json([adminMember.account])
        if (request.url === `${executivePath}/private-access`)
          return json(
            request.method === 'GET' ? [] : { accountId: ids.admin, granted: true, version: 1 },
          )
        return unexpected(request)
      })
      const client = new EditorialApi()
      await client.session()
      await client.organizations()
      await client.createOrganization({ name: organization.name })
      await client.createWorkspace({
        organizationId: ids.organization,
        name: 'Synthetic workspace',
      })
      expect(await client.members(ids.workspace)).toEqual([adminMember])
      await client.updateMember(ids.workspace, ids.admin, {
        expectedVersion: 8,
        roles: ['admin'],
        executiveIds: [],
        scopedGrants: [{ executiveId: ids.executive, roles: ['editor'] }],
        active: true,
      })
      await client.invitations(ids.workspace)
      await client.createInvitation(ids.workspace, {
        email: invitation.email,
        roles: [],
        executiveIds: [],
        scopedGrants: [{ executiveId: ids.executive, roles: ['approver'] }],
        expiresAt: invitation.expiresAt,
      })
      await client.revokeInvitation(ids.workspace, invitation.id, { expectedVersion: 3 })
      await client.acceptInvitation({ token })
      await client.privateAccess(scope)
      expect(await client.privateAccessCandidates(scope)).toEqual([adminMember.account])
      await client.setPrivateAccess(scope, {
        accountId: ids.admin,
        granted: true,
        expectedVersion: 0,
      })
      expect(requests.filter((request) => request.method !== 'GET')).toHaveLength(7)
      for (const request of requests) {
        expect(request.credentials).toBe('same-origin')
        expect(request.cache).toBe('no-store')
        if (request.method !== 'GET')
          expect(request.headers.get('X-CSRF-TOKEN')).toBe('admin-token')
        expect(request.url).not.toContain(token)
      }
      expect(requests.find((request) => request.url === '/api/invitations/accept')?.body).toEqual({
        token,
      })
      expect(
        requests.find(
          (request) => request.url.endsWith('/private-access') && request.method === 'PUT',
        )?.body,
      ).toEqual({ accountId: ids.admin, granted: true, expectedVersion: 0 })
    })
  })

  it('does not replace malformed successful responses or network errors with sample data', async () => {
    mockApi(() => new Response('<html>proxy failure</html>', { status: 200 }))
    await expect(new EditorialApi().session()).rejects.toThrow('unreadable response')
    mockApi(() => {
      throw new TypeError('network')
    })
    await expect(new EditorialApi().session()).rejects.toThrow('outcome is unconfirmed')
  })

  it('refuses to send string revisions despite the broader generated integer schema', async () => {
    const requests = mockApi((request) =>
      request.url === '/api/session'
        ? json(ownerSession)
        : json({ ...approvedDraft, version: '17' }),
    )
    const client = new EditorialApi()
    await client.session()
    const received = await client.draft(scope, ids.draft)
    expect(() =>
      client.command(scope, ids.draft, 'approve', {
        expectedVersion: received.version,
        versionId: ids.version,
        note: '',
      }),
    ).toThrow('non-integer revision')
    expect(requests).toHaveLength(2)
    expect(requests.every((request) => request.method === 'GET')).toBe(true)
  })
})
