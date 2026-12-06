import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { api } from './api'
import { ChiefGoogleContext } from './ChiefGoogleContext'
import { ownerSession } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

const conversationId = '90000000-0000-0000-0000-000000000001'
const base = `/api/chief/conversations/${conversationId}/google`

describe('optional Google context', () => {
  it('uses a checked Calendar window in planning only after separate consent', async () => {
    const user = userEvent.setup({ delay: null })
    const checkId = '90000000-0000-0000-0000-000000000022'
    let selected = 0
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connections')
        return json([
          { capability: 'gmail', connected: false, grantedScopes: [], connectedAt: null },
          {
            capability: 'calendar',
            connected: true,
            grantedScopes: ['calendar.freebusy'],
            connectedAt: null,
          },
        ])
      if (request.url === `${base}/calendar/freebusy`)
        return json({ checkedAt: '2026-12-06T12:00:00Z', busy: [], checkId })
      if (request.url === `/api/chief/conversations/${conversationId}/availability-selections`) {
        selected += 1
        return json({
          id: '90000000-0000-0000-0000-000000000023',
          conversationId,
          kind: 'calendar',
          startUtc: '2026-12-07T09:00:00Z',
          endUtc: '2026-12-07T10:00:00Z',
          checkedAt: '2026-12-06T12:00:00Z',
          selectedAt: '2026-12-06T12:00:00Z',
        })
      }
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefGoogleContext
        conversationId={conversationId}
        conversationVersion={4}
        onImported={() => {}}
        onDisconnected={() => {}}
        onAvailabilitySelected={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    await user.click(screen.getByText('Optional Gmail and Calendar context'))
    fireEvent.change(await screen.findByLabelText('Availability start'), {
      target: { value: '2026-12-07T09:00' },
    })
    fireEvent.change(screen.getByLabelText('Availability end'), {
      target: { value: '2026-12-07T10:00' },
    })
    await user.click(screen.getByLabelText('I consent to read busy times for this range.'))
    await user.click(screen.getByRole('button', { name: 'Check busy times' }))
    const selectButton = await screen.findByRole('button', {
      name: 'Select checked window for planning',
    })
    expect(selectButton).toBeDisabled()
    expect(selected).toBe(0)
    await user.click(
      screen.getByLabelText('I separately consent to use this checked range in Chief planning.'),
    )
    expect(selectButton).toBeDisabled()
    expect(selected).toBe(0)
    await user.click(
      screen.getByLabelText(
        'I consent to re-read Calendar free/busy for this range when selecting it.',
      ),
    )
    fireEvent.change(screen.getByLabelText('Availability end'), {
      target: { value: '2026-12-07T11:00' },
    })
    expect(selected).toBe(0)
    await user.click(screen.getByLabelText('I consent to read busy times for this range.'))
    await user.click(screen.getByRole('button', { name: 'Check busy times' }))
    const refreshedButton = await screen.findByRole('button', {
      name: 'Select checked window for planning',
    })
    expect(refreshedButton).toBeDisabled()
    expect(
      screen.getByLabelText('I separately consent to use this checked range in Chief planning.'),
    ).not.toBeChecked()
    expect(
      screen.getByLabelText(
        'I consent to re-read Calendar free/busy for this range when selecting it.',
      ),
    ).not.toBeChecked()
    await user.click(
      screen.getByLabelText('I separately consent to use this checked range in Chief planning.'),
    )
    await user.click(
      screen.getByLabelText(
        'I consent to re-read Calendar free/busy for this range when selecting it.',
      ),
    )
    await user.click(refreshedButton)
    expect(
      await screen.findByText('This checked window is selected for Chief planning.'),
    ).toBeVisible()
    const posted = requests.find((item) => item.url.endsWith('/availability-selections'))
    expect(posted?.body).toMatchObject({
      expectedVersion: 4,
      kind: 'calendar',
      calendarCheckId: checkId,
      useInPlanConsent: true,
      calendarReadConsent: true,
    })
    expect(posted?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
    expect(selected).toBe(1)
    expect(
      screen.getByLabelText('I separately consent to use this checked range in Chief planning.'),
    ).not.toBeChecked()
    expect(
      screen.getByLabelText(
        'I consent to re-read Calendar free/busy for this range when selecting it.',
      ),
    ).not.toBeChecked()
  })

  it('loads connections only when expanded and connects capabilities separately', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connections')
        return json([
          { capability: 'gmail', connected: false, grantedScopes: [], connectedAt: null },
          { capability: 'calendar', connected: false, grantedScopes: [], connectedAt: null },
        ])
      if (request.url === '/api/chief/google/capabilities/gmail/connect')
        return problem(503, 'providerUnavailable', 'Google sign-in is unavailable.')
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefGoogleContext
        conversationId={conversationId}
        conversationVersion={1}
        onImported={() => {}}
        onDisconnected={() => {}}
        onAvailabilitySelected={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    expect(requests.some((item) => item.url === '/api/chief/google/connections')).toBe(false)
    await user.click(screen.getByText('Optional Gmail and Calendar context'))
    expect(await screen.findByRole('button', { name: 'Connect Gmail read-only' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Connect Calendar free/busy' })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Connect Gmail read-only' }))
    expect(await screen.findByText('Google sign-in is unavailable.')).toBeVisible()
    expect(requests.find((item) => item.url.endsWith('/gmail/connect'))?.body).toEqual({
      conversationId,
    })
    expect(requests.some((item) => item.url.endsWith('/calendar/connect'))).toBe(false)
  })

  it('searches IDs, previews metadata, and imports one Gmail body only after consent', async () => {
    const user = userEvent.setup({ delay: null })
    const imported: string[] = []
    const messageId = 'syntheticMessage123'
    let importFails = true
    const source = {
      id: '90000000-0000-0000-0000-000000000008',
      conversationId,
      fileName: 'Synthetic Gmail message',
      mediaType: 'text/plain',
      sha256: 'synthetic-digest',
      extractedText: 'Private synthetic email body',
      textLength: 28,
      origin: 'googleGmail',
      providerResourceId: messageId,
      createdAt: '2026-12-05T12:00:00Z',
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connections')
        return json([
          {
            capability: 'gmail',
            connected: true,
            grantedScopes: ['gmail.readonly'],
            connectedAt: null,
          },
          { capability: 'calendar', connected: false, grantedScopes: [], connectedAt: null },
        ])
      if (request.url === `${base}/gmail/search`) return json({ messageIds: [messageId] })
      if (request.url === `${base}/gmail/preview`)
        return json({
          id: messageId,
          from: 'Founder <synthetic@example.test>',
          date: '2026-12-05',
          subject: 'Investor update',
        })
      if (request.url === `${base}/gmail/import`) {
        if (importFails) return problem(503, 'providerUnavailable', 'Gmail import is unavailable.')
        return json(source)
      }
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefGoogleContext
        conversationId={conversationId}
        conversationVersion={1}
        onImported={() => imported.push('yes')}
        onDisconnected={() => {}}
        onAvailabilitySelected={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    await user.click(screen.getByText('Optional Gmail and Calendar context'))
    await user.type(
      await screen.findByLabelText('Gmail search query'),
      'from:synthetic@example.test',
    )
    await user.click(screen.getByRole('button', { name: 'Search message IDs' }))
    const results = await screen.findByRole('list', { name: 'Gmail search results' })
    expect(results).toHaveTextContent(messageId)
    expect(requests.find((item) => item.url.endsWith('/gmail/search'))?.body).toEqual({
      query: 'from:synthetic@example.test',
    })
    expect(requests.some((item) => item.url.endsWith('/gmail/preview'))).toBe(false)
    await user.click(within(results).getByRole('button', { name: 'Preview sender and subject' }))
    const preview = await screen.findByLabelText('Gmail message preview')
    expect(preview).toHaveTextContent('Investor update')
    expect(preview).not.toHaveTextContent(source.extractedText)
    expect(requests.find((item) => item.url.endsWith('/gmail/preview'))?.body).toEqual({
      messageId,
    })
    expect(screen.getByRole('button', { name: 'Import this message privately' })).toBeDisabled()
    expect(requests.some((item) => item.url.endsWith('/gmail/import'))).toBe(false)
    await user.click(
      screen.getByLabelText(
        'I consent to import this message body as a private source for this conversation.',
      ),
    )
    await user.click(screen.getByRole('button', { name: 'Import this message privately' }))
    expect(await screen.findByText('Gmail import is unavailable.')).toBeVisible()
    expect(imported).toEqual([])
    importFails = false
    await user.click(screen.getByRole('button', { name: 'Import this message privately' }))
    expect(
      await screen.findByText(/Imported Synthetic Gmail message into private reference documents/),
    ).toBeVisible()
    const importRequests = requests.filter((item) => item.url.endsWith('/gmail/import'))
    expect(importRequests).toHaveLength(2)
    expect(importRequests[0]?.body).toEqual({ messageId, importConsent: true })
    expect(importRequests[0]?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
    expect(importRequests[1]?.headers.get('Idempotency-Key')).toBe(
      importRequests[0]?.headers.get('Idempotency-Key'),
    )
    expect(imported).toEqual(['yes'])
    expect(preview).not.toHaveTextContent(source.extractedText)
  })

  it('reads Calendar busy times for an explicitly consented range and surfaces errors', async () => {
    const user = userEvent.setup({ delay: null })
    let fail = true
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connections')
        return json([
          { capability: 'gmail', connected: false, grantedScopes: [], connectedAt: null },
          {
            capability: 'calendar',
            connected: true,
            grantedScopes: ['calendar.freebusy'],
            connectedAt: null,
          },
        ])
      if (request.url === `${base}/calendar/freebusy`) {
        if (fail) return problem(503, 'providerUnavailable', 'Calendar is temporarily unavailable.')
        return json({
          checkedAt: '2026-12-05T12:00:00Z',
          busy: [{ start: '2026-12-06T09:00:00Z', end: '2026-12-06T10:00:00Z' }],
        })
      }
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefGoogleContext
        conversationId={conversationId}
        conversationVersion={1}
        onImported={() => {}}
        onDisconnected={() => {}}
        onAvailabilitySelected={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    await user.click(screen.getByText('Optional Gmail and Calendar context'))
    const button = await screen.findByRole('button', { name: 'Check busy times' })
    expect(button).toBeDisabled()
    fireEvent.change(screen.getByLabelText('Availability start'), {
      target: { value: '2026-12-06T09:00' },
    })
    fireEvent.change(screen.getByLabelText('Availability end'), {
      target: { value: '2026-12-06T11:00' },
    })
    await user.click(screen.getByLabelText('I consent to read busy times for this range.'))
    await user.click(button)
    expect(await screen.findByText('Calendar is temporarily unavailable.')).toBeVisible()
    fireEvent.change(screen.getByLabelText('Availability end'), {
      target: { value: '2026-12-06T12:00' },
    })
    expect(screen.getByLabelText('I consent to read busy times for this range.')).not.toBeChecked()
    expect(button).toBeDisabled()
    await user.click(screen.getByLabelText('I consent to read busy times for this range.'))
    fireEvent.change(screen.getByLabelText('Availability start'), {
      target: { value: '2026-12-06T08:00' },
    })
    expect(screen.getByLabelText('I consent to read busy times for this range.')).not.toBeChecked()
    expect(button).toBeDisabled()
    await user.click(screen.getByLabelText('I consent to read busy times for this range.'))
    fail = false
    await user.click(button)
    await waitFor(() =>
      expect(screen.getByLabelText('Calendar busy times')).toHaveTextContent('to'),
    )
    expect(screen.getByLabelText('I consent to read busy times for this range.')).not.toBeChecked()
    expect(button).toBeDisabled()
    fireEvent.change(screen.getByLabelText('Availability end'), {
      target: { value: '2026-12-06T13:00' },
    })
    expect(screen.queryByLabelText('Calendar busy times')).not.toBeInTheDocument()
    const calls = requests.filter((item) => item.url.endsWith('/calendar/freebusy'))
    expect(calls).toHaveLength(2)
    expect(calls[0]?.body).toMatchObject({ readConsent: true })
    expect((calls[0]?.body as { timeMin: string }).timeMin).toMatch(/2026-12-06T/)
    expect(requests.some((item) => item.url.endsWith('/gmail/search'))).toBe(false)
  })
})
