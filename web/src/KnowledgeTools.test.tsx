import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api } from './api'
import { InsightMaintenance, InternalReference } from './KnowledgeTools'
import { executivePath, insight, ownerSession, scope } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

describe('private knowledge correction and reference', () => {
  it('saves an explicit versioned correction without inheriting public clearance', async () => {
    const user = userEvent.setup({ delay: null })
    const current = { ...insight, text: 'Corrected private thought.', version: 2 }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/insights/${insight.id}`) return json(current)
      return unexpected(request)
    })
    await api.session()
    const changed = vi.fn()
    render(<InsightMaintenance insight={insight} scope={scope} onChanged={changed} />)
    await user.click(screen.getByRole('button', { name: 'Correct private insight' }))
    await user.clear(screen.getByLabelText('Corrected private insight'))
    await user.type(screen.getByLabelText('Corrected private insight'), current.text)
    await user.click(
      screen.getByRole('button', { name: 'Save correction & require fresh clearance' }),
    )
    await waitFor(() => expect(changed).toHaveBeenCalledWith(current))
    expect(requests.find((request) => request.method === 'PUT')?.body).toEqual({
      expectedVersion: insight.version,
      text: current.text,
      context: insight.context,
      topic: insight.topic,
    })
    expect(requests.some((request) => request.url.includes('/clear'))).toBe(false)
  })

  it('requires explicit deletion confirmation and keeps errors visible instead of removing the insight optimistically', async () => {
    const requests = mockApi((request) =>
      request.url === '/api/session'
        ? json(ownerSession)
        : problem(409, 'staleVersion', 'Reload the current private insight before deleting.'),
    )
    await api.session()
    const changed = vi.fn()
    render(<InsightMaintenance insight={insight} scope={scope} onChanged={changed} />)
    fireEvent.click(screen.getByRole('button', { name: 'Delete private insight…' }))
    expect(requests.filter((request) => request.method !== 'GET')).toHaveLength(0)
    fireEvent.click(screen.getByRole('button', { name: 'Confirm delete private insight' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('staleVersion')
    expect(changed).not.toHaveBeenCalled()
    expect(requests.find((request) => request.method === 'POST')?.body).toEqual({
      expectedVersion: insight.version,
    })
  })

  it('queries only the separately authorized internal route and hides citations after permission denial', async () => {
    let denied = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/internal/query`)
        return denied
          ? problem(403, 'permissionDenied', 'Private reference was revoked.')
          : json({
              answer: 'Internal reference only.',
              citations: [
                {
                  insightId: insight.id,
                  text: 'Private synthetic context.',
                  source: insight.source,
                  speaker: insight.speaker,
                },
              ],
            })
      return unexpected(request)
    })
    await api.session()
    render(<InternalReference scope={scope} />)
    fireEvent.change(screen.getByLabelText('Private reference question'), {
      target: { value: 'Operational experiments?' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Find authorized internal excerpts' }))
    expect(await screen.findByText('Private synthetic context.')).toBeVisible()
    denied = true
    fireEvent.click(screen.getByRole('button', { name: 'Find authorized internal excerpts' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('permissionDenied')
    expect(screen.queryByText('Private synthetic context.')).not.toBeInTheDocument()
    expect(
      requests
        .filter((request) => request.method === 'POST')
        .every(
          (request) =>
            request.url === `${executivePath}/internal/query` &&
            request.headers.get('X-CSRF-TOKEN') === 'owner-token',
        ),
    ).toBe(true)
    expect(
      requests.some(
        (request) => request.url.includes('/drafts') || request.url.includes('/handoff'),
      ),
    ).toBe(false)
  })
})
