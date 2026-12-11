import { readFile } from 'node:fs/promises'
import { expect, test, type APIResponse, type Page } from '@playwright/test'
import type {
  CreateDraftRequest,
  DraftCommandRequest,
  DraftDto,
  ExecutiveDto,
  ExportDto,
  ResolveClaimRequest,
  SessionDto,
  UpdateMemberRequest,
  MemberDto,
} from '../src/api'

// Exact synthetic DemoIds from Erio.Contracts; not application seed data.
const DemoIds = {
  Workspace: '20000000-0000-0000-0000-000000000001',
  OtherWorkspace: '20000000-0000-0000-0000-000000000002',
  Executive: '30000000-0000-0000-0000-000000000001',
  OtherExecutive: '30000000-0000-0000-0000-000000000002',
  ForeignExecutive: '30000000-0000-0000-0000-000000000003',
  Owner: '40000000-0000-0000-0000-000000000001',
  Editor: '40000000-0000-0000-0000-000000000002',
  Admin: '40000000-0000-0000-0000-000000000004',
} as const
const E = `/api/workspaces/${DemoIds.Workspace}/executives/${DemoIds.Executive}`

async function dataOf<T>(
  response: Pick<APIResponse, 'ok' | 'status' | 'url' | 'json'>,
): Promise<T> {
  expect(
    response.ok(),
    `Expected successful real API response: ${response.status()} ${response.url()}`,
  ).toBe(true)
  const body: unknown = await response.json()
  if (typeof body !== 'object' || body === null || !('data' in body))
    throw new Error('API envelope missing data')
  return body.data as T
}
async function signIn(
  page: Page,
  personaId: string,
  expectedExecutiveId: string | null = DemoIds.Executive,
) {
  await page.goto('/')
  await expect(page.getByText('Synthetic local environment', { exact: true })).toBeVisible()
  await page.getByLabel('Local demo persona').selectOption(personaId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await expect(page.getByLabel('Active workspace')).toHaveValue(DemoIds.Workspace)
  await page.locator('.sidebar-communications > summary').click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Overview/ })
    .click()
  if (expectedExecutiveId)
    await expect(page.getByLabel('Active executive')).toHaveValue(expectedExecutiveId)
  // An Admin may already own a profile from an earlier persistent test run.
  // Never assume that membership itself grants the seeded executive scope.
  else await expect(page.getByLabel('Active executive')).toBeVisible()
}
async function findDraft(page: Page, title: string, executivePath = E) {
  const drafts = await dataOf<DraftDto[]>(await page.request.get(`${executivePath}/drafts`))
  const draft = drafts.find((item) => item.title === title)
  if (!draft) throw new Error('The saved synthetic draft was not returned by the real API.')
  return draft
}
function normalizeWhitespace(value: string) {
  return value.replace(/\s+/g, ' ').trim()
}
function unresolvedClaims(draft: DraftDto) {
  return draft.claims.filter(
    (claim) =>
      claim.required &&
      (claim.check !== 'supported' || !claim.rationale.trim() || claim.evidenceIds.length === 0),
  )
}
async function resolveClaims(page: Page, draftId: string, executivePath = E): Promise<DraftDto> {
  let current = await dataOf<DraftDto>(await page.request.get(`${executivePath}/drafts/${draftId}`))
  const maximumChecks = current.claims.length + 1
  for (let iteration = 0; iteration < maximumChecks; iteration += 1) {
    const unresolved = unresolvedClaims(current)
    const claim = unresolved[0]
    if (!claim) return current
    const wording = normalizeWhitespace(claim.text)
    const matches = current.evidence.filter(
      (item) =>
        item.eligible && wording.length > 0 && normalizeWhitespace(item.text).includes(wording),
    )
    // Prefer a server-associated passage, but never check every draft evidence
    // item: EACH selected passage must contain the normalized claim wording.
    const selected = matches.find((item) => claim.evidenceIds.includes(item.id)) ?? matches[0]
    if (!selected)
      throw new Error(
        'No current eligible passage contains this required claim. Do not mark an unsupported fact Supported to make the journey pass.',
      )
    await expect(page.getByTestId('current-version-id')).toContainText(current.currentVersionId)
    const card = page.locator(`[data-claim-id="${claim.id}"]`)
    await card.getByLabel('Evidence decision').selectOption('supported')
    const checkboxes = card.getByRole('checkbox')
    for (let index = 0; index < (await checkboxes.count()); index += 1) {
      if (await checkboxes.nth(index).isEnabled()) await checkboxes.nth(index).uncheck()
    }
    await card.locator(`input[data-evidence-id="${selected.id}"]`).check()
    await card
      .getByLabel('Support rationale')
      .fill(
        'Synthetic human review: this selected passage contains the claim wording after whitespace normalization. Attribution was reviewed; this is not live-world verification.',
      )
    const checkedResponse = page.waitForResponse(
      (response) =>
        response.request().method() === 'POST' &&
        response.url().endsWith(`/drafts/${draftId}/claims/check`),
    )
    await card.getByRole('button', { name: 'Save evidence decision' }).click()
    const response = await checkedResponse
    const request = response.request().postDataJSON() as ResolveClaimRequest
    expect(request).toMatchObject({
      expectedVersion: current.version,
      versionId: current.currentVersionId,
      claimId: claim.id,
      evidenceIds: [selected.id],
      check: 'supported',
    })
    const returned = await dataOf<DraftDto>(response)
    expect(returned.currentVersionId).not.toBe(current.currentVersionId)
    expect(Number(returned.currentVersionNumber)).toBeGreaterThan(
      Number(current.currentVersionNumber),
    )
    expect(unresolvedClaims(returned).length).toBeLessThan(unresolved.length)
    await expect(page.getByTestId('current-version-id')).toContainText(returned.currentVersionId)
    // Claim IDs may also change with the immutable version. Re-read everything
    // from the returned DTO before resolving the next required claim.
    current = returned
  }
  throw new Error('Required claim checks did not converge. No approval was attempted.')
}
async function submitAndApprove(page: Page, draftId: string, executivePath = E): Promise<DraftDto> {
  const reviewed = await resolveClaims(page, draftId, executivePath)
  await page
    .getByLabel('Review note / revision request')
    .fill('Synthetic sign-off of the exact current text and selected evidence.')
  const submissionResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'POST' &&
      response.url().endsWith(`/drafts/${draftId}/submit`),
  )
  await page.getByRole('button', { name: 'Submit for review', exact: true }).click()
  const submission = await submissionResponse
  expect(submission.request().postDataJSON() as DraftCommandRequest).toMatchObject({
    expectedVersion: reviewed.version,
    versionId: reviewed.currentVersionId,
  })
  const submitted = await dataOf<DraftDto>(submission)
  await expect(
    page.getByText('Server confirmed submission for review.', { exact: true }),
  ).toBeVisible()
  const approvalResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'POST' &&
      response.url().endsWith(`/drafts/${draftId}/approve`),
  )
  await page.getByRole('button', { name: /^Approve saved version \d+$/ }).click()
  const approval = await approvalResponse
  expect(approval.request().postDataJSON() as DraftCommandRequest).toMatchObject({
    expectedVersion: submitted.version,
    versionId: submitted.currentVersionId,
  })
  const approved = await dataOf<DraftDto>(approval)
  expect(approved.approval?.versionId).toBe(approved.currentVersionId)
  await expect(page.getByText(/Server confirmed approval of exact content version/)).toBeVisible()
  await expect(
    page.getByRole('button', { name: 'Download approved text', exact: true }),
  ).toBeEnabled()
  return approved
}

test('real API: private capture → precise clearance → evidence → approval → exact export → edit/reapproval → revocation', async ({
  page,
}) => {
  test.setTimeout(150_000)
  await signIn(page, DemoIds.Owner)
  await runEditorialJourney(page, E)
})

async function runEditorialJourney(page: Page, executivePath: string) {
  const E = executivePath
  const stamp = Date.now().toString()
  const title = `Synthetic editorial journey ${stamp}`
  const cleared = `For this synthetic exercise, leaders should choose careful progress ${stamp}.`
  const privateMarker = `PRIVATE SYNTHETIC PARENT ${stamp}`

  await page
    .getByLabel('Primary audience', { exact: true })
    .fill('Technology leaders in a synthetic pilot.')
  await page
    .getByLabel('Positioning & point of view')
    .fill(`Evidence-led synthetic positioning ${stamp}.`)
  await page.getByRole('button', { name: 'Save profile', exact: true }).click()
  await expect(
    page.getByText('Profile saved to the server. Private intake is not public clearance.', {
      exact: true,
    }),
  ).toBeVisible()

  await page.getByRole('button', { name: /Library Private to cleared/ }).click()
  await page
    .getByLabel('Private insight', { exact: true })
    .fill(`🔒 ${privateMarker}\n${cleared}\nPrivate synthetic tail, not for public reuse.`)
  await page
    .getByLabel('Private context', { exact: true })
    .fill('Synthetic confidential parent context. Never include in a public draft.')
  await page.getByLabel('Source / provenance').fill('Synthetic local written interview')
  await page.getByLabel('Topic', { exact: true }).fill(`Strategy ${stamp}`)
  await page.getByRole('button', { name: 'Save private insight', exact: true }).click()
  await expect(
    page.getByText(
      'Insight saved privately to the server. Nothing has been cleared for public use.',
      { exact: true },
    ),
  ).toBeVisible()

  const source = page.getByLabel('Private insight text — select a passage')
  await source.evaluate((element, passage) => {
    if (!(element instanceof HTMLTextAreaElement)) throw new Error('Expected a source textarea')
    const start = element.value.indexOf(passage)
    if (start < 0) throw new Error('The exact synthetic passage was not found.')
    element.focus()
    element.setSelectionRange(start, start + passage.length)
    element.dispatchEvent(new Event('select', { bubbles: true }))
    element.dispatchEvent(new KeyboardEvent('keyup', { key: 'Shift', bubbles: true }))
  }, cleared)
  await page
    .getByLabel('Public context for this excerpt')
    .fill(`Public synthetic strategy reflection ${stamp}`)
  await page.getByRole('button', { name: 'Save exact excerpt privately', exact: true }).click()
  const clearance = page.getByTestId('clearance-excerpt').filter({ hasText: cleared })
  await clearance
    .getByLabel('Reason for clearance')
    .fill('I reviewed these exact synthetic words for public reuse.')
  await clearance.getByRole('button', { name: 'Clear this exact excerpt', exact: true }).click()
  await expect(clearance.getByText('Cleared for public use', { exact: true })).toBeVisible()
  await clearance.getByRole('button', { name: 'View clearance history', exact: true }).click()
  await expect(clearance.locator('.clearance-history')).toContainText(
    'I reviewed these exact synthetic words',
  )

  await page.getByRole('button', { name: /Signals Industry evidence/ }).click()
  await page.getByLabel('Signal title', { exact: true }).fill(`Synthetic source ${stamp}`)
  await page
    .getByLabel('Why this matters / summary')
    .fill('A synthetic outside perspective for an editorial exercise.')
  await page
    .getByLabel('Source URL', { exact: true })
    .fill(`https://example.test/editorial/${stamp}`)
  await page.getByLabel('Publisher', { exact: true }).fill('Synthetic Industry Journal')
  await page
    .getByLabel('Supporting source passage', { exact: true })
    .fill(
      `This synthetic source states that considered investments support long-term planning ${stamp}.`,
    )
  await page.getByLabel('Topic', { exact: true }).fill(`Strategy ${stamp}`)
  await page.getByRole('button', { name: 'Save manual signal', exact: true }).click()
  await expect(
    page.getByText('Manual signal saved. Its passage still requires claim-level human review.', {
      exact: true,
    }),
  ).toBeVisible()

  await page.getByRole('button', { name: /Editor The writing desk/ }).click()
  await page.getByRole('button', { name: '+ New evidence-grounded draft', exact: true }).click()
  await page.getByLabel('Draft title', { exact: true }).fill(title)
  await page.getByLabel('Content format', { exact: true }).selectOption('linkedin')
  await page.getByLabel('Intended audience', { exact: true }).fill('Technology leaders')
  await page
    .getByLabel('Editorial angle', { exact: true })
    .fill('Connect careful executive judgement to the synthetic industry context.')
  const brief = page.getByRole('form', { name: 'Generate evidence-grounded draft', exact: true })
  await brief
    .locator('label.evidence-choice')
    .filter({ hasText: cleared })
    .getByRole('checkbox')
    .check()
  await brief
    .locator('label.evidence-choice')
    .filter({ hasText: `Synthetic source ${stamp}` })
    .getByRole('checkbox')
    .check()
  const generationRequest = page.waitForRequest(
    (request) => request.method() === 'POST' && request.url().endsWith(`${E}/drafts`),
  )
  await page.getByRole('button', { name: 'Generate evidence-grounded draft', exact: true }).click()
  const publicRequest = (await generationRequest).postDataJSON() as CreateDraftRequest
  expect(Object.keys(publicRequest).sort()).toEqual([
    'angle',
    'audience',
    'excerptIds',
    'format',
    'signalIds',
    'title',
    'tone',
  ])
  expect(JSON.stringify(publicRequest)).not.toContain(privateMarker)
  await expect(page.getByRole('heading', { name: title, exact: true })).toBeVisible()
  const generated = await findDraft(page, title, E)
  const approved = await submitAndApprove(page, generated.id, E)
  expect(approved.approval?.versionId).toBe(approved.currentVersionId)

  const downloadEvent = page.waitForEvent('download')
  const exportResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'POST' &&
      response.url().endsWith(`/drafts/${approved.id}/export`),
  )
  await page.getByRole('button', { name: 'Download approved text', exact: true }).click()
  const receipt = await dataOf<ExportDto>(await exportResponse)
  const download = await downloadEvent
  const path = await download.path()
  if (!path) throw new Error('The approved text download did not produce a local file.')
  expect(await readFile(path, 'utf8')).toBe(receipt.text)
  expect(receipt.text).toBe(approved.text)
  expect(receipt.versionId).toBe(approved.currentVersionId)
  expect(receipt.contentHash).toBe(approved.approval?.contentHash)

  // Substantive reordering of the actual selected passages; do not introduce a
  // new unsupported sentence and then falsely mark it supported for the test.
  const revision = [...approved.evidence]
    .reverse()
    .map((item) => item.text)
    .join('\n\n\n')
  expect(revision).not.toBe(approved.text)
  await page.getByLabel('Draft text', { exact: true }).fill(revision)
  await page
    .getByLabel('Revision instruction / what changed')
    .fill('Reorder the selected source-backed passages; introduce no new factual claim.')
  await expect(page.getByText('Unsaved changes are not approved.', { exact: true })).toBeVisible()
  await expect(
    page.getByRole('button', { name: 'Download approved text', exact: true }),
  ).toBeDisabled()
  await page
    .getByRole('button', { name: 'Save new version — require fresh approval', exact: true })
    .click()
  await expect(page.getByText(/Saved immutable content version/)).toBeVisible()
  await expect(
    page.getByRole('button', { name: 'Download approved text', exact: true }),
  ).toBeDisabled()
  const session = await dataOf<SessionDto>(await page.request.get('/api/session'))
  const staleExport = await page.request.post(`${E}/drafts/${approved.id}/export`, {
    headers: { 'X-CSRF-TOKEN': session.csrfToken, 'Idempotency-Key': crypto.randomUUID() },
    data: {
      expectedVersion: approved.version,
      versionId: approved.currentVersionId,
      approvalId: approved.approval?.id,
    },
  })
  expect(staleExport.status()).toBe(409)
  const reapproved = await submitAndApprove(page, approved.id, E)
  expect(reapproved.currentVersionId).not.toBe(approved.currentVersionId)
  expect(reapproved.approval?.versionId).toBe(reapproved.currentVersionId)

  await page.getByRole('button', { name: /Library Private to cleared/ }).click()
  const revocation = page.getByTestId('clearance-excerpt').filter({ hasText: cleared })
  await revocation
    .getByLabel('Reason for revocation')
    .fill('Synthetic revocation after an earlier approved export.')
  await revocation.getByRole('button', { name: 'Revoke clearance', exact: true }).click()
  await expect(revocation.getByText('Private · not cleared', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: /Editor The writing desk/ }).click()
  await expect(
    page.getByText('Draft invalidated — content is unavailable.', { exact: true }),
  ).toBeVisible()
  await expect(page.getByText('Earlier external transfer recorded.', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Draft text', { exact: true })).toHaveCount(0)
  await expect(
    page.getByRole('button', { name: 'Download approved text', exact: true }),
  ).toHaveCount(0)
  const invalidated = await dataOf<DraftDto>(await page.request.get(`${E}/drafts/${approved.id}`))
  expect(invalidated.text).toBeNull()
  expect(invalidated.claims).toEqual([])
  expect(invalidated.evidence).toEqual([])
  const revokedExport = await page.request.post(`${E}/drafts/${approved.id}/export`, {
    headers: { 'X-CSRF-TOKEN': session.csrfToken, 'Idempotency-Key': crypto.randomUUID() },
    data: {
      expectedVersion: reapproved.version,
      versionId: reapproved.currentVersionId,
      approvalId: reapproved.approval?.id,
    },
  })
  expect(revokedExport.status()).toBe(409)

  const wrongWorkspace = await page.request.get(
    `/api/workspaces/${DemoIds.OtherWorkspace}/executives/${DemoIds.ForeignExecutive}/drafts/${approved.id}`,
  )
  expect(wrongWorkspace.status()).toBe(404)
  const wrongExecutive = await page.request.get(
    `/api/workspaces/${DemoIds.Workspace}/executives/${DemoIds.OtherExecutive}/drafts/${approved.id}`,
  )
  expect(wrongExecutive.status()).toBe(404)
}

test('real API: Admin creates a profile for Owner, explicitly assigns its Editor/Approver scopes, then Owner captures/clears/drafts/reviews/approves/exact-exports the NEW profile', async ({
  page,
}) => {
  test.setTimeout(210_000)
  await signIn(page, DemoIds.Admin, null)
  await page.getByRole('button', { name: '+ Create executive profile', exact: true }).click()
  await page.getByLabel('Profile owner', { exact: true }).selectOption(DemoIds.Owner)
  const profileName = `Synthetic Owner Access journey ${Date.now()}`
  await page.getByLabel('Executive name', { exact: true }).fill(profileName)
  await page.getByLabel('Title / role', { exact: true }).fill('Synthetic executive')
  await page.getByLabel('Primary audience', { exact: true }).fill('Synthetic technology leaders')
  await page
    .getByLabel('Positioning & point of view', { exact: true })
    .fill('A private, synthetic evidence-led position.')
  const creationResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'POST' &&
      response.url().endsWith(`/api/workspaces/${DemoIds.Workspace}/executives`),
  )
  await page.getByRole('button', { name: 'Create profile', exact: true }).click()
  const created = await dataOf<ExecutiveDto>(await creationResponse)
  expect(created.ownerAccountId).toBe(DemoIds.Owner)
  expect(created.capabilities.readPrivate).toBe(false)
  expect(created.capabilities.draft).toBe(false)
  expect(created.capabilities.approve).toBe(false)
  await expect(page.getByLabel('Active executive')).toHaveValue(created.id)
  await expect(page.getByText('Private intake hidden for this role', { exact: true })).toBeVisible()

  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Workspace & team/ })
    .click()
  await page.getByRole('button', { name: 'Manage Avery Morgan', exact: true }).click()
  const roles = page.getByRole('form', { name: 'Roles for Avery Morgan', exact: true })
  await expect(roles.getByLabel(`${profileName}: Editor`, { exact: true })).not.toBeChecked()
  await expect(roles.getByLabel(`${profileName}: Approver`, { exact: true })).not.toBeChecked()
  await roles.getByLabel(`${profileName}: Editor`, { exact: true }).check()
  await roles.getByLabel(`${profileName}: Approver`, { exact: true }).check()
  const assignmentResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'PUT' && response.url().endsWith(`/members/${DemoIds.Owner}`),
  )
  await roles.getByRole('button', { name: 'Save scoped roles', exact: true }).click()
  const assignment = await assignmentResponse
  const command = assignment.request().postDataJSON() as UpdateMemberRequest
  expect(command.roles).toEqual([])
  expect(command.executiveIds).toEqual([])
  expect(command.active).toBe(true)
  expect(command.scopedGrants).toContainEqual({
    executiveId: created.id,
    roles: ['editor', 'approver'],
  })
  const returnedMember = await dataOf<MemberDto>(assignment)
  expect(returnedMember.scopedGrants).toContainEqual({
    executiveId: created.id,
    roles: ['executive', 'editor', 'approver'],
    privateReference: false,
  })
  await expect(roles).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Manage Avery Morgan', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page.getByLabel('Local demo persona')).toBeVisible()
  await signIn(page, DemoIds.Owner, null)
  await page.getByLabel('Active executive').selectOption(created.id)
  await expect(page.getByLabel('Positioning & point of view')).toHaveValue(
    'A private, synthetic evidence-led position.',
  )
  const authorizedProfiles = await dataOf<ExecutiveDto[]>(
    await page.request.get(`/api/workspaces/${DemoIds.Workspace}/executives`),
  )
  const ownerProfile = authorizedProfiles.find((profile) => profile.id === created.id)
  expect(ownerProfile?.capabilities).toMatchObject({
    readPrivate: true,
    manageKnowledge: true,
    clear: true,
    draft: true,
    approve: true,
  })
  await runEditorialJourney(page, `/api/workspaces/${DemoIds.Workspace}/executives/${created.id}`)
})

test('real API: editor has public evidence only; private and wrong-workspace APIs deny access', async ({
  page,
}) => {
  await signIn(page, DemoIds.Editor)
  await page.getByRole('button', { name: /Library Private to cleared/ }).click()
  await expect(
    page.getByRole('heading', { name: 'Cleared for the editorial desk', exact: true }),
  ).toBeVisible()
  await expect(page.getByLabel('Private insight', { exact: true })).toHaveCount(0)
  await expect(
    page.getByRole('button', { name: 'View clearance history', exact: true }),
  ).toHaveCount(0)
  expect((await page.request.get(`${E}/insights`)).status()).toBe(403)
  expect((await page.request.get(`${E}/excerpts`)).status()).toBe(403)
  expect(
    (
      await page.request.get(
        `/api/workspaces/${DemoIds.OtherWorkspace}/executives/${DemoIds.ForeignExecutive}/drafts`,
      )
    ).status(),
  ).toBe(404)
})

test('real API: Admin metadata access is not private/editorial scope; creating a self-owned profile still requires explicit editorial grants', async ({
  page,
}) => {
  await signIn(page, DemoIds.Admin, null)
  await expect(page.getByLabel('Private insight', { exact: true })).toHaveCount(0)
  // Admin has no assignment to this existing executive: inaccessible E scope is
  // 404, unlike an assigned Editor's missing private capability (403).
  expect((await page.request.get(`${E}/insights`)).status()).toBe(404)
  expect((await page.request.get(`${E}/excerpts`)).status()).toBe(404)
  await page.getByRole('button', { name: '+ Create executive profile', exact: true }).click()
  await expect(
    page.getByText('Creation does not grant editorial or approval access.', { exact: true }),
  ).toBeVisible()
  await page.getByLabel('Profile owner', { exact: true }).selectOption(DemoIds.Admin)
  await page
    .getByLabel('Executive name', { exact: true })
    .fill(`Synthetic admin-owned profile ${Date.now()}`)
  await page.getByLabel('Title / role', { exact: true }).fill('Synthetic executive')
  await page.getByLabel('Primary audience', { exact: true }).fill('Synthetic leaders')
  await page
    .getByLabel('Positioning & point of view', { exact: true })
    .fill('An explicitly synthetic, evidence-led position.')
  const creationResponse = page.waitForResponse(
    (response) =>
      response.request().method() === 'POST' &&
      response.url().endsWith(`/api/workspaces/${DemoIds.Workspace}/executives`),
  )
  await page.getByRole('button', { name: 'Create profile', exact: true }).click()
  const created = await dataOf<ExecutiveDto>(await creationResponse)
  expect(created.capabilities.draft).toBe(false)
  expect(created.capabilities.approve).toBe(false)
  await expect(page.getByLabel('Active executive')).toHaveValue(created.id)
  await expect(
    page.getByText('Editorial roles need an explicit assignment.', { exact: true }),
  ).toBeVisible()
  await page.getByRole('button', { name: /Editor The writing desk/ }).click()
  await expect(page.getByText('No editorial assignment', { exact: true })).toBeVisible()
  await expect(
    page.getByRole('button', { name: 'Generate evidence-grounded draft', exact: true }),
  ).toHaveCount(0)
})

test('real API: mobile keyboard entry retains active scope and an accessible navigation path', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await signIn(page, DemoIds.Editor)
  const skip = page.getByRole('link', { name: 'Skip to content', exact: true })
  await skip.focus()
  await page.keyboard.press('Enter')
  await expect(page.locator('#main-content')).toBeFocused()
  await expect(page.getByLabel('Active workspace')).toBeInViewport()
  await expect(page.getByLabel('Active executive')).toBeInViewport()
  const heading = await page
    .getByRole('heading', { name: 'Start with a point of view.' })
    .boundingBox()
  const scopeBar = await page.locator('.executivebar').boundingBox()
  if (!heading || !scopeBar) throw new Error('The active scope and main heading must be rendered.')
  expect(heading.y).toBeGreaterThanOrEqual(scopeBar.y + scopeBar.height)
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /\bReview\b/ })
    .focus()
  await page.keyboard.press('Enter')
  await expect(
    page.getByRole('heading', { name: 'Confidence before it leaves.', exact: true }),
  ).toBeVisible()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Workspace & team/ })
    .focus()
  await page.keyboard.press('Enter')
  await expect(
    page.getByRole('heading', { name: 'The right people. The right access.', exact: true }),
  ).toBeVisible()
  await expect(page.getByLabel('Active workspace')).toBeInViewport()
  await expect(page.getByLabel('Active executive')).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  )
})
