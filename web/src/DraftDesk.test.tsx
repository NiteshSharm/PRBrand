import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api } from './api'
import { DraftDesk } from './DraftDesk'
import {
  executive,
  excerpt,
  ids,
  ownerSession,
  publicExcerpt,
  scope,
  signal,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

describe('public drafting brief', () => {
  it('submits only selected eligible IDs and explicit public fields, preserving the brief on server failure', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url.endsWith('/excerpts/eligible')) return json([publicExcerpt])
      if (request.url.endsWith('/signals')) return json([signal])
      if (request.url.endsWith('/drafts') && request.method === 'GET') return json([])
      if (request.url.endsWith('/drafts') && request.method === 'POST')
        return problem(
          409,
          'evidenceRevoked',
          'The selected excerpt was revoked. Reload eligible evidence.',
        )
      return unexpected(request)
    })
    await api.session()
    render(
      <DraftDesk
        executive={executive}
        scope={scope}
        view="editor"
        draftId={null}
        onOpen={vi.fn()}
      />,
    )
    await user.type(await screen.findByLabelText('Draft title'), 'Synthetic considered direction')
    await user.selectOptions(screen.getByLabelText('Content format'), 'newsletter')
    await user.type(
      screen.getByLabelText('Editorial angle'),
      'A useful public perspective for leaders.',
    )
    await user.click(screen.getByRole('checkbox', { name: new RegExp(excerpt.text) }))
    await user.click(screen.getByRole('checkbox', { name: new RegExp(signal.title) }))
    await user.click(screen.getByRole('button', { name: 'Generate evidence-grounded draft' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('selected excerpt was revoked')
    const body = requests.find(
      (request) => request.method === 'POST' && request.url.endsWith('/drafts'),
    )?.body
    expect(body).toEqual({
      title: 'Synthetic considered direction',
      format: 'newsletter',
      audience: executive.audience,
      tone: 'Clear, thoughtful, and direct',
      angle: 'A useful public perspective for leaders.',
      excerptIds: [ids.excerpt],
      signalIds: [ids.signal],
    })
    expect(JSON.stringify(body)).not.toContain('PRIVATE')
    expect(body).not.toHaveProperty('text')
    expect(body).not.toHaveProperty('insightIds')
    expect(screen.getByLabelText('Draft title')).toHaveValue('Synthetic considered direction')
    expect(screen.getByLabelText('Editorial angle')).toHaveValue(
      'A useful public perspective for leaders.',
    )
    expect(
      within(screen.getByLabelText('Content format')).getByRole('option', {
        name: /Internal memo/,
      }),
    ).toBeDisabled()
    expect(requests.some((request) => /\/insights|\/excerpts$/.test(request.url))).toBe(false)
  })
})
