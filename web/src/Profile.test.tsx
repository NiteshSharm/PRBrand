import { render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ProfileOverview } from './Profile'
import { editorCapabilities, executive, scope } from './test/fixtures'

describe('private profile intake truthfulness', () => {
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
