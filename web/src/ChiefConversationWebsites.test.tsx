import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api } from './api'
import { ChiefConversationWebsites } from './ChiefConversationWebsites'
import { ownerSession } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

const conversationId = '90000000-0000-0000-0000-000000000001'
const base = `/api/chief/conversations/${conversationId}/websites`
const site = 'https://fixtures.example.test/founder-site'

describe('conversation website reference', () => {
  it('suggests a typed URL without fetching and requires review before it becomes a source', async () => {
    const user = userEvent.setup({ delay: null })
    const onAccepted = vi.fn()
    let status = 'pendingReview'
    let created = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === base && request.method === 'GET') return json(created ? [website()] : [])
      if (request.url === base && request.method === 'POST') {
        created = true
        return json(website())
      }
      if (request.url === `${base}/${website().id}/review`) {
        status = 'accepted'
        return json(website())
      }
      return unexpected(request)
    })
    function website() {
      return {
        id: '90000000-0000-0000-0000-000000000009',
        conversationId,
        url: site,
        title: 'Synthetic founder website',
        text: status === 'accepted' ? '' : 'Synthetic source description for review.',
        warnings: ['websitePageRequiresReview'],
        status,
        errorCode: null,
        sourceId: status === 'accepted' ? '90000000-0000-0000-0000-000000000010' : null,
        version: status === 'accepted' ? 3 : 2,
        requestedAt: '2026-12-06T12:00:00Z',
      }
    }
    await api.session()
    render(
      <ChiefConversationWebsites
        conversationId={conversationId}
        suggestedUrls={[site]}
        onAccepted={onAccepted}
      />,
    )
    await user.click(screen.getByText('Website references in this conversation'))
    expect(requests.filter((item) => item.method === 'POST')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: `Use ${site}` }))
    expect(screen.getByLabelText('Conversation website URL')).toHaveValue(site)
    expect(screen.getByRole('button', { name: 'Fetch website for review' })).toBeDisabled()
    await user.click(screen.getByLabelText('Fetch this website for private review'))
    await user.click(screen.getByRole('button', { name: 'Fetch website for review' }))
    expect(await screen.findByText('Synthetic source description for review.')).toBeVisible()
    expect(screen.getByText(/still outside Chief planning/)).toBeVisible()
    const fetch = requests.find((item) => item.method === 'POST' && item.url === base)
    expect(fetch?.body).toMatchObject({ url: site, fetchConsent: true })
    await user.click(screen.getByRole('button', { name: 'Accept as private reference' }))
    await waitFor(() => expect(onAccepted).toHaveBeenCalledOnce())
    expect(
      await screen.findByText(/select only the passage you want in Chief planning/),
    ).toBeVisible()
    const review = requests.find((item) => item.url.endsWith('/review'))
    expect(review?.body).toMatchObject({ expectedVersion: 2, accept: true })
  })
})
