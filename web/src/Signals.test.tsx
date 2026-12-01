import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { api } from './api'
import { SignalsPage } from './Signals'
import { executive, ownerSession, scope, signal } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

describe('manual source evidence', () => {
  it('requires an actual passage, uses safe links, and retains material edits on a stale response', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json([signal])
      if (request.method === 'PUT')
        return problem(409, 'staleVersion', 'The evidence changed in another session.')
      return unexpected(request)
    })
    await api.session()
    render(<SignalsPage executive={executive} scope={scope} />)
    const sourceLink = await screen.findByRole('link', { name: /Synthetic publisher/ })
    expect(sourceLink).toHaveAttribute('href', signal.sourceUrl)
    expect(sourceLink).toHaveAttribute('target', '_blank')
    expect(sourceLink).toHaveAttribute('rel', 'noopener noreferrer')
    expect(screen.getByLabelText('Supporting source passage')).toBeRequired()
    expect(screen.getByText(/Submitting a URL does not fetch it/)).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Edit signal evidence' }))
    expect(
      screen.getByText(/A material evidence edit invalidates dependent approval/),
    ).toBeVisible()
    const revised = screen.getByLabelText('Revised supporting passage')
    await user.clear(revised)
    await user.type(revised, 'Revised synthetic supporting evidence.')
    await user.click(screen.getByRole('button', { name: 'Save evidence changes' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The evidence changed in another session.',
    )
    expect(revised).toHaveValue('Revised synthetic supporting evidence.')
    expect(requests.find((request) => request.method === 'PUT')?.body).toMatchObject({
      expectedVersion: 2,
      supportingPassage: 'Revised synthetic supporting evidence.',
    })
    expect(screen.queryByText(/Signal updated/)).not.toBeInTheDocument()
    const card = sourceLink.closest('article')
    if (!card) throw new Error('Expected signal article')
    expect(
      within(card).getByText(signal.supportingPassage, { normalizer: (text) => text }),
    ).toBeVisible()
    expect(requests.every((request) => request.url.startsWith('/api/'))).toBe(true)
  })
})
