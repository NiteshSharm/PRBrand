import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { api, type DraftDto, type EditDraftRequest, type ResolveClaimRequest } from './api'
import { DraftDetail } from './DraftDetail'
import {
  approval,
  approvedDraft,
  approverCapabilities,
  claim,
  evidence,
  executivePath,
  exported,
  ids,
  ownerCapabilities,
  ownerSession,
  scope,
} from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

async function showDraft(view: 'editor' | 'review' = 'editor', capabilities = ownerCapabilities) {
  await api.session()
  const changed = vi.fn()
  render(
    <DraftDetail
      scope={scope}
      id={ids.draft}
      capabilities={capabilities}
      view={view}
      onChanged={changed}
    />,
  )
  await screen.findByRole('heading', { name: approvedDraft.title })
  return changed
}
function clipboardMock() {
  const writeText = vi.fn<(text: string) => Promise<void>>().mockResolvedValue(undefined)
  Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText } })
  return writeText
}

describe('immutable version editing and approval', () => {
  it('immediately blocks export for unsaved edits and saves with row version, not content version number', async () => {
    const user = userEvent.setup({ delay: null })
    let current = approvedDraft
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === `${executivePath}/drafts/${ids.draft}` && request.method === 'GET')
        return json(current)
      if (request.method === 'PUT') {
        const body = request.body as EditDraftRequest
        current = {
          ...approvedDraft,
          text: body.text,
          version: 18,
          currentVersionId: ids.nextVersion,
          currentVersionNumber: 4,
          state: 'draft',
          approval: null,
        }
        return json(current)
      }
      return unexpected(request)
    })
    await showDraft()
    const manuscript = screen.getByLabelText('Draft text')
    await user.clear(manuscript)
    await user.type(manuscript, 'A revised, synthetic point of view.')
    await user.type(
      screen.getByLabelText('Revision instruction / what changed'),
      'Make the perspective more specific.',
    )
    expect(screen.getByText('Unsaved changes are not approved.')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Copy approved text' })).toBeDisabled()
    expect(screen.getByRole('button', { name: /Approve saved version/ })).toBeDisabled()
    await user.click(
      screen.getByRole('button', { name: 'Save new version — require fresh approval' }),
    )
    expect(await screen.findByText('Saved version 4')).toBeVisible()
    expect(requests.find((request) => request.method === 'PUT')?.body).toEqual({
      expectedVersion: 17,
      versionId: ids.version,
      text: 'A revised, synthetic point of view.',
      revisionInstruction: 'Make the perspective more specific.',
    })
    expect(screen.getByTestId('current-version-id')).toHaveTextContent(ids.nextVersion)
    expect(screen.getByRole('button', { name: 'Download approved text' })).toBeDisabled()
    expect(screen.queryByText(/Saved version approved by/)).not.toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent('previous approval no longer applies')
  })

  it('retains failed edit text and requires explicit comparison/rebase after a stale version reload', async () => {
    const user = userEvent.setup({ delay: null })
    let current = approvedDraft
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(current)
      if (request.method === 'PUT') {
        current = {
          ...approvedDraft,
          text: 'Another editor’s current server text.',
          currentVersionId: ids.nextVersion,
          currentVersionNumber: 4,
          version: 20,
          state: 'draft',
          approval: null,
        }
        return problem(409, 'staleVersion', 'Another editor saved a new version.')
      }
      return unexpected(request)
    })
    await showDraft()
    await user.clear(screen.getByLabelText('Draft text'))
    await user.type(screen.getByLabelText('Draft text'), 'My unsaved synthetic revision.')
    await user.type(
      screen.getByLabelText('Revision instruction / what changed'),
      'Clarify the point.',
    )
    await user.click(
      screen.getByRole('button', { name: 'Save new version — require fresh approval' }),
    )
    expect(await screen.findByRole('alert')).toHaveTextContent('This version is out of date.')
    expect(screen.getByLabelText('Draft text')).toHaveValue('My unsaved synthetic revision.')
    await user.click(screen.getByRole('button', { name: 'Reload current server state' }))
    expect(await screen.findByText('The saved content version changed.')).toBeVisible()
    expect(screen.getByLabelText('Draft text')).toHaveValue('My unsaved synthetic revision.')
    expect(screen.getByLabelText('Revision instruction / what changed')).toHaveValue(
      'Clarify the point.',
    )
    expect(
      screen.getByRole('button', { name: 'Save new version — require fresh approval' }),
    ).toBeDisabled()
    await user.click(screen.getByText('Compare current stored text'))
    expect(screen.getByText('Another editor’s current server text.')).toBeVisible()
    await user.click(
      screen.getByRole('button', { name: 'I reviewed the current version; keep my edits' }),
    )
    expect(
      screen.getByRole('button', { name: 'Save new version — require fresh approval' }),
    ).toBeEnabled()
    expect(screen.getByRole('button', { name: 'Copy approved text' })).toBeDisabled()
  })

  it('requires selected evidence and rationale before approval, then binds sign-off to the exact current version', async () => {
    const user = userEvent.setup({ delay: null })
    let current: DraftDto = {
      ...approvedDraft,
      state: 'inReview',
      approval: null,
      claims: [{ ...claim, evidenceIds: [], check: 'unreviewed', rationale: '' }],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(current)
      if (request.url.endsWith('/claims/check')) {
        const body = request.body as ResolveClaimRequest
        current = {
          ...current,
          version: 18,
          currentVersionId: ids.nextVersion,
          currentVersionNumber: 4,
          claims: [
            {
              ...claim,
              check: body.check,
              evidenceIds: body.evidenceIds,
              rationale: body.rationale,
            },
          ],
        }
        return json(current)
      }
      if (request.url.endsWith('/approve')) {
        current = {
          ...current,
          version: 19,
          state: 'approved',
          approval: { ...approval, versionId: current.currentVersionId },
        }
        return json(current)
      }
      return unexpected(request)
    })
    await showDraft('review')
    expect(screen.getByRole('button', { name: 'Approve saved version 3' })).toBeDisabled()
    const card = screen.getByRole('group', { name: 'Claim review 1' })
    await user.selectOptions(within(card).getByLabelText('Evidence decision'), 'supported')
    await user.type(
      within(card).getByLabelText('Support rationale'),
      'The passage specifically describes this investment pattern.',
    )
    await user.click(within(card).getByRole('button', { name: 'Save evidence decision' }))
    expect(await within(card).findByRole('alert')).toHaveTextContent(
      'Select at least one eligible evidence item',
    )
    await user.click(within(card).getByRole('checkbox'))
    await user.click(within(card).getByRole('button', { name: 'Save evidence decision' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Approve saved version 4' })).toBeEnabled(),
    )
    expect(screen.getByTestId('current-version-id')).toHaveTextContent(ids.nextVersion)
    expect(requests.find((request) => request.url.endsWith('/claims/check'))?.body).toEqual({
      expectedVersion: 17,
      versionId: ids.version,
      claimId: ids.claim,
      check: 'supported',
      evidenceIds: [evidence.id],
      rationale: 'The passage specifically describes this investment pattern.',
    })
    await user.type(
      screen.getByLabelText('Review note / revision request'),
      'Checked the exact version and source.',
    )
    await user.click(screen.getByRole('button', { name: 'Approve saved version 4' }))
    expect(await screen.findByText('Saved version approved by Quinn Taylor')).toBeVisible()
    expect(requests.find((request) => request.url.endsWith('/approve'))?.body).toEqual({
      expectedVersion: 18,
      versionId: ids.nextVersion,
      note: 'Checked the exact version and source.',
    })
    expect(screen.getByRole('button', { name: 'Copy approved text' })).toBeEnabled()
  })

  it('adopts every check’s new immutable version and selects only claim-matching evidence through submit, approval and export', async () => {
    const user = userEvent.setup({ delay: null })
    const copy = clipboardMock()
    const secondClaimId = '83000000-0000-0000-0000-000000000002'
    const secondEvidenceId = '70000000-0000-0000-0000-000000000002'
    const unrelatedId = '70000000-0000-0000-0000-000000000003'
    const lastVersionId = '81000000-0000-0000-0000-000000000005'
    const opinion = 'In my opinion, careful progress is worthwhile.'
    const secondEvidence = {
      ...evidence,
      id: secondEvidenceId,
      kind: 'excerpt',
      attribution: 'Executive perspective',
      text: opinion,
    }
    let checks = 0
    let current: DraftDto = {
      ...approvedDraft,
      state: 'draft',
      approval: null,
      text: `${claim.text}\n${opinion}`,
      evidence: [
        {
          ...evidence,
          text: 'Investment   is becoming\nmore considered. Additional source context.',
        },
        secondEvidence,
        {
          ...evidence,
          id: unrelatedId,
          attribution: 'Unrelated research',
          text: 'An unrelated synthetic passage.',
        },
      ],
      claims: [
        { ...claim, check: 'unreviewed', rationale: '' },
        {
          ...claim,
          id: secondClaimId,
          text: opinion,
          start: claim.text.length + 1,
          length: opinion.length,
          kind: 'executiveOpinion',
          evidenceIds: [secondEvidenceId],
          check: 'unreviewed',
          rationale: '',
        },
      ],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(current)
      if (request.url.endsWith('/claims/check')) {
        const body = request.body as ResolveClaimRequest
        if (body.versionId !== current.currentVersionId || body.expectedVersion !== current.version)
          return problem(
            409,
            'staleVersion',
            'Use the returned immutable version after each check.',
          )
        checks += 1
        current = {
          ...current,
          version: Number(current.version) + 1,
          currentVersionId: checks === 1 ? ids.nextVersion : lastVersionId,
          currentVersionNumber: Number(current.currentVersionNumber) + 1,
          // Also rotate claim IDs to ensure the UI does not hold a prior version's card.
          claims: current.claims.map((item, index) => ({
            ...item,
            id: `83000000-0000-0000-0000-0000000000${checks}${index + 1}`,
            ...(item.id === body.claimId
              ? { check: body.check, evidenceIds: body.evidenceIds, rationale: body.rationale }
              : {}),
          })),
        }
        return json(current)
      }
      if (request.url.endsWith('/submit')) {
        current = { ...current, version: 20, state: 'inReview' }
        return json(current)
      }
      if (request.url.endsWith('/approve')) {
        current = {
          ...current,
          version: 21,
          state: 'approved',
          approval: { ...approval, versionId: current.currentVersionId },
        }
        return json(current)
      }
      if (request.url.endsWith('/export'))
        return json({ ...exported, versionId: current.currentVersionId })
      return unexpected(request)
    })
    await showDraft()
    const first = screen.getByRole('group', { name: 'Claim review 1' })
    expect(within(first).getByRole('checkbox', { name: /Synthetic publisher/ })).toBeChecked()
    expect(within(first).getByRole('checkbox', { name: /Executive perspective/ })).not.toBeChecked()
    const unrelated = within(first).getByRole('checkbox', { name: /Unrelated research/ })
    expect(unrelated).not.toBeChecked()
    await user.selectOptions(within(first).getByLabelText('Evidence decision'), 'supported')
    await user.type(
      within(first).getByLabelText('Support rationale'),
      'The passage contains this exact claim after whitespace normalization.',
    )
    await user.click(unrelated)
    await user.click(within(first).getByRole('button', { name: 'Save evidence decision' }))
    expect(await within(first).findByRole('alert')).toHaveTextContent(
      'Every selected evidence passage must be eligible',
    )
    expect(requests.filter((request) => request.url.endsWith('/claims/check'))).toHaveLength(0)
    await user.click(unrelated)
    await user.click(within(first).getByRole('button', { name: 'Save evidence decision' }))
    expect(await screen.findByText('Saved version 4')).toBeVisible()
    expect(screen.getByTestId('current-version-id')).toHaveTextContent(ids.nextVersion)

    const second = screen.getByRole('group', { name: 'Claim review 2' })
    expect(within(second).getByRole('checkbox', { name: /Executive perspective/ })).toBeChecked()
    expect(within(second).getByRole('checkbox', { name: /Synthetic publisher/ })).not.toBeChecked()
    await user.selectOptions(within(second).getByLabelText('Evidence decision'), 'supported')
    await user.type(
      within(second).getByLabelText('Support rationale'),
      'This is the matching attributed executive opinion, not unrelated source material.',
    )
    await user.click(within(second).getByRole('button', { name: 'Save evidence decision' }))
    expect(await screen.findByText('Saved version 5')).toBeVisible()
    const decisions = requests.filter((request) => request.url.endsWith('/claims/check'))
    expect(decisions[0]?.body).toMatchObject({
      expectedVersion: 17,
      versionId: ids.version,
      claimId: ids.claim,
      evidenceIds: [evidence.id],
    })
    expect(decisions[1]?.body).toMatchObject({
      expectedVersion: 18,
      versionId: ids.nextVersion,
      claimId: '83000000-0000-0000-0000-000000000012',
      evidenceIds: [secondEvidenceId],
    })

    await user.type(
      screen.getByLabelText('Review note / revision request'),
      'Review the latest twice-checked version.',
    )
    await user.click(screen.getByRole('button', { name: 'Submit for review' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Approve saved version 5' })).toBeEnabled(),
    )
    expect(requests.find((request) => request.url.endsWith('/submit'))?.body).toMatchObject({
      expectedVersion: 19,
      versionId: lastVersionId,
    })
    await user.click(screen.getByRole('button', { name: 'Approve saved version 5' }))
    expect(await screen.findByText('Saved version approved by Quinn Taylor')).toBeVisible()
    expect(requests.find((request) => request.url.endsWith('/approve'))?.body).toMatchObject({
      expectedVersion: 20,
      versionId: lastVersionId,
    })
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    expect(await screen.findByText('Copied exact server-approved text.')).toBeVisible()
    expect(requests.find((request) => request.url.endsWith('/export'))?.body).toEqual({
      expectedVersion: 21,
      versionId: lastVersionId,
      approvalId: approval.id,
    })
    expect(copy).toHaveBeenCalledExactlyOnceWith(exported.text)
  })

  it('surfaces denied approval without optimistic success or retained draft content', async () => {
    const user = userEvent.setup({ delay: null })
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET')
        return json({ ...approvedDraft, state: 'inReview', approval: null })
      if (request.url.endsWith('/approve'))
        return problem(403, 'capabilityDenied', 'Approval permission was removed.')
      return unexpected(request)
    })
    await showDraft('review', approverCapabilities)
    expect(screen.queryByRole('button', { name: 'Copy approved text' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Approve saved version 3' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Approval permission was removed.')
    expect(screen.queryByText(approvedDraft.text ?? '')).not.toBeInTheDocument()
    expect(screen.queryByText(/Server confirmed approval/)).not.toBeInTheDocument()
  })
})

describe('server-authorized export and revocation', () => {
  it('surfaces export failure, reuses the retry UUID, and copies only the exact server-returned text', async () => {
    const user = userEvent.setup({ delay: null })
    const copy = clipboardMock()
    let exports = 0
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(approvedDraft)
      if (request.url.endsWith('/export')) {
        exports += 1
        return exports === 1
          ? problem(503, 'unavailable', 'Export authorization is temporarily unavailable.')
          : json(exported)
      }
      return unexpected(request)
    })
    await showDraft()
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Export authorization is temporarily unavailable.',
    )
    expect(copy).not.toHaveBeenCalled()
    expect(screen.queryByText('Copied exact server-approved text.')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    expect(await screen.findByText('Copied exact server-approved text.')).toBeVisible()
    expect(copy).toHaveBeenCalledExactlyOnceWith(exported.text)
    const transfers = requests.filter((request) => request.url.endsWith('/export'))
    expect(transfers).toHaveLength(2)
    expect(transfers[0]?.headers.get('Idempotency-Key')).toMatch(/^[a-f0-9-]{36}$/)
    expect(transfers[1]?.headers.get('Idempotency-Key')).toBe(
      transfers[0]?.headers.get('Idempotency-Key'),
    )
    expect(transfers[0]?.body).toEqual({
      expectedVersion: 17,
      versionId: ids.version,
      approvalId: ids.approval,
    })
    expect(transfers[0]?.body).not.toHaveProperty('text')
    expect(copy).not.toHaveBeenCalledWith(approvedDraft.text)
  })

  it('hides revoked text/claims/evidence after denied export, retains its error, and warns about earlier transfers', async () => {
    const user = userEvent.setup({ delay: null })
    const copy = clipboardMock()
    let current = approvedDraft
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(current)
      if (request.url.endsWith('/export')) {
        current = {
          ...approvedDraft,
          version: 18,
          state: 'invalidated',
          text: null,
          claims: [],
          evidence: [],
          approval: null,
          contentUnavailableReason: 'An excerpt was revoked.',
          hadExternalTransfer: true,
        }
        return problem(
          409,
          'evidenceRevoked',
          'The approved version is no longer eligible for export.',
        )
      }
      return unexpected(request)
    })
    await showDraft()
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    expect(await screen.findByText('Draft invalidated — content is unavailable.')).toBeVisible()
    expect(screen.getByRole('alert')).toHaveTextContent('no longer eligible for export')
    expect(screen.getByText('Earlier external transfer recorded.')).toBeVisible()
    expect(screen.getByText(/Copies may already exist outside/)).toBeVisible()
    expect(screen.queryByLabelText('Draft text')).not.toBeInTheDocument()
    expect(screen.queryByText(claim.text)).not.toBeInTheDocument()
    expect(screen.queryByText(evidence.text)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Copy approved text' })).not.toBeInTheDocument()
    expect(copy).not.toHaveBeenCalled()
    expect(screen.queryByText('Copied exact server-approved text.')).not.toBeInTheDocument()
  })

  it('does not perform a delayed clipboard transfer after the workspace view is unmounted', async () => {
    const user = userEvent.setup({ delay: null })
    const copy = clipboardMock()
    let resolveExport: ((response: Response) => void) | undefined
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(approvedDraft)
      if (request.url.endsWith('/export'))
        return new Promise<Response>((resolve) => {
          resolveExport = resolve
        })
      return unexpected(request)
    })
    await api.session()
    const { unmount } = render(
      <DraftDetail
        scope={scope}
        id={ids.draft}
        capabilities={ownerCapabilities}
        view="editor"
        onChanged={vi.fn()}
      />,
    )
    await screen.findByLabelText('Draft text')
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    unmount()
    if (!resolveExport) throw new Error('Export was not requested')
    resolveExport(json(exported))
    await waitFor(() => expect(copy).not.toHaveBeenCalled())
    // Let the response/json continuation settle, not just the pre-response assertion.
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(copy).not.toHaveBeenCalled()
  })

  it('does not transfer an in-flight export if unsaved edits were made while authorization was pending', async () => {
    const user = userEvent.setup({ delay: null })
    const copy = clipboardMock()
    let resolveExport: ((response: Response) => void) | undefined
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.method === 'GET') return json(approvedDraft)
      if (request.url.endsWith('/export'))
        return new Promise<Response>((resolve) => {
          resolveExport = resolve
        })
      return unexpected(request)
    })
    await showDraft()
    await user.click(screen.getByRole('button', { name: 'Copy approved text' }))
    await user.type(
      screen.getByLabelText('Draft text'),
      ' Unsaved revision made during the request.',
    )
    if (!resolveExport) throw new Error('Export was not requested')
    resolveExport(json(exported))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'changed while export was being checked',
    )
    expect(copy).not.toHaveBeenCalled()
    expect(screen.queryByText('Copied exact server-approved text.')).not.toBeInTheDocument()
  })

  it('provides no public export or handoff for an internal memo even if the API returns approved state', async () => {
    mockApi((request) =>
      request.url === '/api/session'
        ? json(ownerSession)
        : json({ ...approvedDraft, format: 'internalMemo' }),
    )
    await showDraft('review')
    expect(screen.getByText('Internal memo — not public content.')).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Copy approved text' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Download approved text' })).not.toBeInTheDocument()
  })

  it('shows wrong-workspace denial without a cached or sample draft', async () => {
    mockApi(() => problem(404, 'notFound', 'Draft is not available in this workspace.'))
    render(
      <DraftDetail
        scope={{ ...scope, workspaceId: ids.otherWorkspace }}
        id={ids.draft}
        capabilities={ownerCapabilities}
        view="editor"
        onChanged={vi.fn()}
      />,
    )
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Draft is not available in this workspace.',
    )
    expect(screen.queryByTestId('draft-document')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Draft text')).not.toBeInTheDocument()
  })

  it('treats source content as text and rejects executable source URLs', async () => {
    const unsafe = '<img src=x onerror=alert(1)>'
    mockApi((request) =>
      request.url === '/api/session'
        ? json(ownerSession)
        : json({
            ...approvedDraft,
            evidence: [{ ...evidence, text: unsafe, sourceUrl: 'javascript:alert(1)' }],
          }),
    )
    await showDraft()
    expect(screen.getByText(unsafe)).toBeVisible()
    expect(document.querySelector('img')).not.toBeInTheDocument()
    expect(document.querySelector('a[href^="javascript:"]')).not.toBeInTheDocument()
    fireEvent.focus(window)
    await waitFor(() => expect(screen.getByText(unsafe)).toBeVisible())
  })
})
