import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { api } from './api'
import { ChiefAvailability } from './Chief'
import { ChiefSources } from './ChiefSources'
import { ownerSession } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

const conversationId = '90000000-0000-0000-0000-000000000001'
const sourceId = '90000000-0000-0000-0000-000000000009'
const passageId = '90000000-0000-0000-0000-000000000010'
const selectionId = '90000000-0000-0000-0000-000000000011'
const sourceText = 'Private introduction. Approved planning words. Private ending.'
const selectedText = 'Approved planning words'
const startOffset = sourceText.indexOf(selectedText)

describe('selected private planning context', () => {
  it('explains that a project horizon is not a planning availability window before sending a request', async () => {
    const user = userEvent.setup({ delay: null })
    const base = `/api/chief/conversations/${conversationId}/availability-selections`
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json([])
      return unexpected(request)
    })
    await api.session()
    render(
      <ChiefAvailability
        conversationId={conversationId}
        conversationVersion={1}
        revision={0}
        onPlanningContextChanged={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    fireEvent.change(screen.getByLabelText('Founder-stated start'), {
      target: { value: '2026-12-07T09:00' },
    })
    fireEvent.change(screen.getByLabelText('Founder-stated end'), {
      target: { value: '2027-07-21T09:00' },
    })
    await user.click(
      screen.getByLabelText('I consent to use this founder-stated window in Chief planning.'),
    )
    await user.click(
      screen.getByRole('button', { name: 'Select founder-stated window for planning' }),
    )
    expect(screen.getByRole('alert')).toHaveTextContent('seven days or less')
    expect(requests.some((item) => item.method === 'POST')).toBe(false)
  })

  it('selects and revokes only highlighted source words with separate consent and versioned 204 deletion', async () => {
    const user = userEvent.setup({ delay: null })
    const sha256 = 'a'.repeat(64)
    const source = {
      id: sourceId,
      conversationId,
      fileName: 'synthetic-private.txt',
      mediaType: 'text/plain',
      sha256,
      extractedText: sourceText,
      textLength: sourceText.length,
      origin: 'upload',
      providerResourceId: null,
      createdAt: '2026-12-06T12:00:00Z',
    }
    const passage = {
      id: passageId,
      conversationId,
      sourceId,
      text: selectedText,
      startOffset,
      length: selectedText.length,
      sourceSha256: sha256,
      selectedAt: '2026-12-06T12:00:00Z',
    }
    let selected = false
    let changed = 0
    const base = `/api/chief/conversations/${conversationId}`
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${base}/sources` && request.method === 'GET') return json([source])
      if (request.url === `${base}/sources/${sourceId}`) return json(source)
      if (request.url === `${base}/planning-passages` && request.method === 'GET')
        return json(selected ? [passage] : [])
      if (request.url === `${base}/planning-passages` && request.method === 'POST') {
        selected = true
        return json(passage)
      }
      if (
        request.url === `${base}/planning-passages/${passageId}?expectedVersion=2` &&
        request.method === 'DELETE'
      ) {
        selected = false
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    const props = {
      conversationId,
      onPlanningContextChanged: () => {
        changed += 1
      },
      onRefreshConversation: () => {},
    }
    const { rerender } = render(<ChiefSources {...props} conversationVersion={1} />)
    await user.click(await screen.findByRole('button', { name: 'Review text' }))
    await user.click(screen.getByText('Use an exact passage in Chief planning'))
    const textarea = screen.getByLabelText('Select text for Chief planning') as HTMLTextAreaElement
    textarea.setSelectionRange(startOffset, startOffset + selectedText.length)
    fireEvent.select(textarea)
    const selectButton = screen.getByRole('button', { name: 'Select exact passage for planning' })
    expect(selectButton).toBeDisabled()
    await user.click(
      screen.getByLabelText('I consent to use only these highlighted words in Chief planning.'),
    )
    await user.click(selectButton)
    expect(
      await screen.findByText('The exact passage is selected for Chief planning.'),
    ).toBeVisible()
    expect(
      await screen.findByRole('list', { name: 'Selected planning passages' }),
    ).toHaveTextContent(selectedText)
    const posted = requests.find(
      (item) => item.url === `${base}/planning-passages` && item.method === 'POST',
    )
    expect(posted?.body).toEqual({
      expectedVersion: 1,
      sourceId,
      startOffset,
      length: selectedText.length,
      expectedSourceSha256: sha256,
      useInPlanConsent: true,
    })
    expect(posted?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
    expect(changed).toBe(1)
    rerender(<ChiefSources {...props} conversationVersion={2} />)
    await user.click(screen.getByRole('button', { name: 'Revoke passage from planning' }))
    await waitFor(() =>
      expect(screen.getByText('No private passage is selected for Chief planning.')).toBeVisible(),
    )
    const deleted = requests.find((item) => item.method === 'DELETE')
    expect(deleted?.url).toBe(`${base}/planning-passages/${passageId}?expectedVersion=2`)
    expect(deleted?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
    expect(changed).toBe(2)
  })

  it('selects and revokes a founder-stated window only after separate consent', async () => {
    const user = userEvent.setup({ delay: null })
    const base = `/api/chief/conversations/${conversationId}/availability-selections`
    const selection = {
      id: selectionId,
      conversationId,
      kind: 'manual',
      startUtc: '2026-12-07T09:00:00Z',
      endUtc: '2026-12-07T10:00:00Z',
      checkedAt: null,
      selectedAt: '2026-12-06T12:00:00Z',
    }
    let selected = false
    let changed = 0
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json(selected ? [selection] : [])
      if (request.url === base && request.method === 'POST') {
        selected = true
        return json(selection)
      }
      if (
        request.url === `${base}/${selectionId}?expectedVersion=2` &&
        request.method === 'DELETE'
      ) {
        selected = false
        return new Response(null, { status: 204 })
      }
      return unexpected(request)
    })
    await api.session()
    const props = {
      conversationId,
      revision: 0,
      onPlanningContextChanged: () => {
        changed += 1
      },
      onRefreshConversation: () => {},
    }
    const { rerender } = render(<ChiefAvailability {...props} conversationVersion={1} />)
    fireEvent.change(screen.getByLabelText('Founder-stated start'), {
      target: { value: '2026-12-07T09:00' },
    })
    fireEvent.change(screen.getByLabelText('Founder-stated end'), {
      target: { value: '2026-12-07T10:00' },
    })
    const button = screen.getByRole('button', { name: 'Select founder-stated window for planning' })
    expect(button).toBeDisabled()
    await user.click(
      screen.getByLabelText('I consent to use this founder-stated window in Chief planning.'),
    )
    await user.click(button)
    expect(
      await screen.findByText('This founder-stated window is selected for planning.'),
    ).toBeVisible()
    expect(
      await screen.findByRole('list', { name: 'Selected planning windows' }),
    ).toHaveTextContent('Founder-stated window')
    const posted = requests.find((item) => item.method === 'POST')
    expect(posted?.body).toMatchObject({
      expectedVersion: 1,
      kind: 'manual',
      calendarCheckId: null,
      useInPlanConsent: true,
      calendarReadConsent: false,
    })
    expect((posted?.body as { startUtc: string }).startUtc).toMatch(/2026-12-07T/)
    expect(changed).toBe(1)
    rerender(<ChiefAvailability {...props} conversationVersion={2} />)
    await user.click(screen.getByRole('button', { name: 'Revoke window from planning' }))
    await waitFor(() =>
      expect(
        screen.getByText('No availability window is selected for Chief planning.'),
      ).toBeVisible(),
    )
    expect(requests.find((item) => item.method === 'DELETE')?.url).toBe(
      `${base}/${selectionId}?expectedVersion=2`,
    )
    expect(changed).toBe(2)
  })
})
