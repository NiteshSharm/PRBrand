import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ChiefSources } from './ChiefSources'
import { json, mockApi, unexpected } from './test/server'

const conversationId = '90000000-0000-0000-0000-000000000001'

describe('private source provenance', () => {
  it('distinguishes Gmail, Drive, and user-supplied text in list and review', async () => {
    const user = userEvent.setup({ delay: null })
    const sources = [
      { id: 'mail', fileName: 'mail.txt', origin: 'googleGmail' },
      { id: 'drive', fileName: 'drive.txt', origin: 'googleDrive' },
      { id: 'manual', fileName: 'manual.txt', origin: 'upload' },
    ].map((item) => ({
      ...item,
      conversationId,
      mediaType: 'text/plain',
      sha256: 'synthetic-digest',
      extractedText: 'Private synthetic text',
      textLength: 22,
      providerResourceId: null,
      createdAt: '2026-12-05T12:00:00Z',
    }))
    mockApi((request) => {
      if (request.url === `/api/chief/conversations/${conversationId}/planning-passages`)
        return json([])
      if (request.url === `/api/chief/conversations/${conversationId}/sources`) return json(sources)
      if (request.url === `/api/chief/conversations/${conversationId}/sources/mail`)
        return json(sources[0])
      return unexpected(request)
    })
    const { container } = render(
      <ChiefSources
        conversationId={conversationId}
        conversationVersion={1}
        onPlanningContextChanged={() => {}}
        onRefreshConversation={() => {}}
      />,
    )
    const region = await screen.findByRole('region', { name: 'Private conversation sources' })
    await screen.findByText('mail.txt')
    expect(region).toHaveTextContent('mail.txt · Gmail message')
    expect(region).toHaveTextContent('drive.txt · Google Drive')
    expect(region).toHaveTextContent('manual.txt · User-supplied file')
    await user.click(within(region).getAllByRole('button', { name: 'Review text' })[0]!)
    expect(container.querySelector('.chief-source-detail')).toHaveTextContent(
      'Private extracted text · Gmail message',
    )
  })
})
