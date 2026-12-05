import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ProfileForm, ProfileOverview } from './Profile'
import { api } from './api'
import { editorCapabilities, executive, scope } from './test/fixtures'
import { json, mockApi, unexpected } from './test/server'

vi.mock('./VoiceRecorder', () => ({
  VoiceRecorder: ({ onRecorded }: { onRecorded: (file: File) => void }) => (
    <button
      type="button"
      onClick={() => onRecorded(new File(['synthetic-audio'], 'voice.wav', { type: 'audio/wav' }))}
    >
      Finish synthetic recording
    </button>
  ),
}))

describe('private profile intake truthfulness', () => {
  it('creates a profile from reviewed speech transcripts without typing its required fields', async () => {
    const user = userEvent.setup()
    const spoken = [
      'Nitesh Synthetic',
      'Founder',
      'Clean energy investors',
      'A measured first plant',
    ]
    let index = 0
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json({ csrfToken: 'synthetic-csrf' })
      if (request.url.endsWith('/profile-dictation') && request.method === 'POST') {
        expect(request.body).toBeInstanceOf(FormData)
        expect((request.body as FormData).get('consentToProcessing')).toBe('true')
        return json({ transcript: spoken[index++] })
      }
      if (request.url.endsWith('/executives') && request.method === 'POST')
        return json({ ...executive, ...(request.body as object) })
      return unexpected(request)
    })
    await api.session()
    const saved = vi.fn()
    render(
      <ProfileForm
        workspaceId={scope.workspaceId}
        owners={[{ id: executive.ownerAccountId, name: 'Owner', email: 'owner@example.test' }]}
        onSaved={saved}
      />,
    )
    await user.selectOptions(screen.getByLabelText('Profile owner'), executive.ownerAccountId)
    for (const [field, label] of [
      ['name', 'Executive name'],
      ['title', 'Title / role'],
      ['audience', 'Primary audience'],
      ['positioning', 'Positioning & point of view'],
    ] as const) {
      await user.selectOptions(screen.getByLabelText('Profile field to dictate'), field)
      await user.click(screen.getByRole('button', { name: 'Finish synthetic recording' }))
      await user.click(screen.getByLabelText(/I consent to send this recording/))
      await user.click(screen.getByRole('button', { name: 'Transcribe into selected field' }))
      await waitFor(() => expect(screen.getByLabelText(label)).toHaveValue(spoken[index - 1]))
    }
    expect(requests.filter((request) => request.url.endsWith('/executives'))).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Create profile' }))
    expect(saved).toHaveBeenCalledOnce()
    expect(requests.find((request) => request.url.endsWith('/executives'))?.body).toMatchObject({
      name: spoken[0],
      title: spoken[1],
      audience: spoken[2],
      positioning: spoken[3],
      ownerAccountId: executive.ownerAccountId,
    })
  })
  it('labels server-redacted private intake as hidden, not missing or unentered', () => {
    render(
      <ProfileOverview
        executive={{
          ...executive,
          audience: '',
          positioning: '',
          examples: '',
          sensitiveTopics: '',
          capabilities: editorCapabilities,
        }}
        scope={scope}
        onSaved={vi.fn()}
        navigate={vi.fn()}
      />,
    )
    expect(screen.getByText('Private intake hidden for this role')).toBeVisible()
    expect(screen.queryByText('Not yet specified')).not.toBeInTheDocument()
    expect(screen.queryByText('Audience', { exact: true })).not.toBeInTheDocument()
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
  })

  it('shows actual authorized readonly intake to a private-reference reader, without an owner editing form', () => {
    render(
      <ProfileOverview
        executive={{
          ...executive,
          capabilities: { ...editorCapabilities, readPrivate: true, internalReference: true },
        }}
        scope={scope}
        onSaved={vi.fn()}
        navigate={vi.fn()}
      />,
    )
    expect(screen.getByText(executive.audience)).toBeVisible()
    expect(screen.getByText(executive.positioning)).toBeVisible()
    expect(screen.getByText(executive.examples)).toBeVisible()
    expect(screen.getByText(executive.sensitiveTopics)).toBeVisible()
    expect(screen.queryByText('Private intake hidden for this role')).not.toBeInTheDocument()
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save profile' })).not.toBeInTheDocument()
  })
})
