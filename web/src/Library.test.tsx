import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api } from './api'
import { LibraryPage } from './Library'
import {
  date,
  executive,
  executivePath,
  excerpt,
  ids,
  insight,
  ownerSession,
  publicExcerpt,
  scope,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

describe('private insight and exact clearance', () => {
  it('uses the exact UTF-16 selection and insight revision, then explicitly clears/revokes with history', async () => {
    const user = userEvent.setup({ delay: null })
    const storage = vi.spyOn(Storage.prototype, 'setItem')
    let current = excerpt
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/insights`) return json([insight])
      if (request.url === `${executivePath}/excerpts` && request.method === 'GET') return json([])
      if (request.url === `${executivePath}/excerpts` && request.method === 'POST')
        return json(current)
      if (request.url.endsWith('/excerpts/eligible'))
        return json(current.cleared ? [publicExcerpt] : [])
      if (request.url.endsWith(`/${ids.excerpt}/clear`)) {
        current = { ...excerpt, cleared: true, version: 2 }
        return json(current)
      }
      if (request.url.endsWith(`/${ids.excerpt}/revoke`)) {
        current = { ...excerpt, cleared: false, version: 3 }
        return json(current)
      }
      if (request.url.endsWith('/history'))
        return json([
          {
            id: 'audit-1',
            excerptId: ids.excerpt,
            revision: 1,
            action: current.cleared ? 'cleared' : 'revoked',
            actorId: ids.owner,
            reason: 'Reviewed for synthetic public use',
            at: date,
          },
        ])
      return unexpected(request)
    })
    await api.session()
    render(<LibraryPage executive={executive} scope={scope} />)
    await user.click(await screen.findByRole('button', { name: /Strategy private/ }))
    const source = screen.getByLabelText('Private insight text — select a passage')
    if (!(source instanceof HTMLTextAreaElement)) throw new Error('Expected source textarea')
    const start = insight.text.indexOf(excerpt.text)
    await user.click(source)
    source.setSelectionRange(start, start + excerpt.text.length)
    fireEvent.select(source)
    fireEvent.keyUp(source, { key: 'Shift' })
    expect(
      screen.getByText(`Start ${start} · length ${excerpt.text.length} UTF-16 units`),
    ).toBeVisible()
    await user.type(screen.getByLabelText('Public context for this excerpt'), excerpt.publicContext)
    await user.click(screen.getByRole('button', { name: 'Save exact excerpt privately' }))
    const card = await screen.findByTestId('clearance-excerpt')
    expect(within(card).getByText('Private · not cleared')).toBeVisible()
    const creation = requests.find(
      (request) => request.method === 'POST' && request.url.endsWith('/excerpts'),
    )
    expect(creation?.body).toEqual({
      insightId: insight.id,
      insightVersion: 7,
      start,
      length: excerpt.text.length,
      publicContext: excerpt.publicContext,
    })
    expect(creation?.body).not.toHaveProperty('text')
    expect(JSON.stringify(creation?.body)).not.toContain('PRIVATE PARENT CONTEXT')
    await user.type(
      within(card).getByLabelText('Reason for clearance'),
      'Reviewed for synthetic public use',
    )
    await user.click(within(card).getByRole('button', { name: 'Clear this exact excerpt' }))
    expect(await within(card).findByText('Cleared for public use')).toBeVisible()
    expect(requests.find((request) => request.url.endsWith('/clear'))?.body).toEqual({
      expectedVersion: 1,
      reason: 'Reviewed for synthetic public use',
    })
    await user.click(within(card).getByRole('button', { name: 'View clearance history' }))
    expect(await within(card).findByText('cleared · revision 1')).toBeVisible()
    await user.type(
      within(card).getByLabelText('Reason for revocation'),
      'Position no longer current',
    )
    await user.click(within(card).getByRole('button', { name: 'Revoke clearance' }))
    expect(await within(card).findByText('Private · not cleared')).toBeVisible()
    expect(await within(card).findByText('revoked · revision 1')).toBeVisible()
    expect(within(card).getByRole('status')).toHaveTextContent(
      'earlier external copies may still exist',
    )
    expect(requests.find((request) => request.url.endsWith('/revoke'))?.body).toEqual({
      expectedVersion: 2,
      reason: 'Position no longer current',
    })
    expect(storage).not.toHaveBeenCalled()
  })

  it('keeps unsaved private capture and surfaces field validation when persistence fails', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url.endsWith('/insights') && request.method === 'POST')
        return problem(400, 'validation', 'The insight could not be saved.', {
          text: ['A longer insight is required.'],
        })
      if (request.method === 'GET') return json([])
      return unexpected(request)
    })
    await api.session()
    render(<LibraryPage executive={executive} scope={scope} />)
    await user.type(screen.getByLabelText('Private insight'), 'Synthetic private unsaved thought')
    await user.type(screen.getByLabelText('Private context'), 'Keep this context private')
    await user.type(screen.getByLabelText('Source / provenance'), 'Written synthetic intake')
    await user.type(screen.getByLabelText('Topic'), 'Strategy')
    await user.click(screen.getByRole('button', { name: 'Save private insight' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('A longer insight is required.')
    expect(screen.getByLabelText('Private insight')).toHaveValue(
      'Synthetic private unsaved thought',
    )
    expect(screen.getByLabelText('Private context')).toHaveValue('Keep this context private')
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Save private insight' })).toBeEnabled(),
    )
    expect(screen.queryByText(/Insight saved privately to the server/)).not.toBeInTheDocument()
  })
})
