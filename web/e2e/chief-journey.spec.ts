import { expect, test } from '@playwright/test'

const adminId = '40000000-0000-0000-0000-000000000004'
const editorId = '40000000-0000-0000-0000-000000000002'
const seedWorkspaceId = '20000000-0000-0000-0000-000000000001'

// Matches the deterministic local Speech fixture. It is a synthetic tone,
// so this verifies upload and review, not live microphone recognition.
function chiefSpeechFixture() {
  const sampleRate = 16_000
  const bytes = Buffer.alloc(44 + sampleRate * 2)
  bytes.write('RIFF', 0)
  bytes.writeInt32LE(bytes.length - 8, 4)
  bytes.write('WAVEfmt ', 8)
  bytes.writeInt32LE(16, 16)
  bytes.writeInt16LE(1, 20)
  bytes.writeInt16LE(1, 22)
  bytes.writeInt32LE(sampleRate, 24)
  bytes.writeInt32LE(sampleRate * 2, 28)
  bytes.writeInt16LE(2, 32)
  bytes.writeInt16LE(16, 34)
  bytes.write('data', 36)
  bytes.writeInt32LE(sampleRate * 2, 40)
  for (let index = 0; index < sampleRate; index += 1) {
    bytes.writeInt16LE(
      Math.trunc(Math.sin((index * 2 * Math.PI * 440) / sampleRate) * 1000),
      44 + index * 2,
    )
  }
  return bytes
}

test('real API and SQL: exact private planning context requires acknowledgement for two project destinations', async ({
  page,
}) => {
  test.setTimeout(120_000)
  const suffix = Date.now().toString(36)
  const firstTitle = `Synthetic passage venture ${suffix}`
  const secondTitle = `Synthetic availability venture ${suffix}`
  const secondWorkspaceName = `Synthetic context workspace ${suffix}`
  const passageText = `Use only this synthetic planning phrase ${suffix}.`
  const sourceText = `${passageText}\nPrivate ending that must not be selected.`
  const start = new Date(Date.now() + 2 * 24 * 60 * 60 * 1000)
  const end = new Date(start.getTime() + 60 * 60 * 1000)
  const localInput = (value: Date) =>
    new Date(value.getTime() - value.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)

  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Workspace & team/ })
    .click()
  await page.getByLabel('New organization name').fill(`Synthetic context org ${suffix}`)
  await page.getByRole('button', { name: 'Create organization', exact: true }).click()
  await expect(page.getByRole('option', { name: `Synthetic context org ${suffix}` })).toBeAttached()
  await page.getByLabel('New workspace name').fill(secondWorkspaceName)
  await page.getByRole('button', { name: 'Create workspace & switch' }).click()
  const secondWorkspaceId = await page.getByLabel('Active workspace').inputValue()

  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Chief of Staff/ })
    .click()
  await page.getByLabel('Outcome or challenge').fill('I need a first-day plan across two ventures.')
  await page
    .getByLabel(/I agree to send this conversation to the configured AI planning provider/)
    .check()
  await page.getByRole('button', { name: 'Start with Chief of Staff' }).click()
  await expect(page.getByText('Chief of Staff asks')).toBeVisible()
  const conversationId = await page.getByLabel('Resume a conversation').inputValue()
  await page.getByRole('button', { name: /02 Add context/ }).click()
  await page.getByText('Websites and private documents').click()
  await page.getByLabel('Choose a private reference document').setInputFiles({
    name: `synthetic-private-${suffix}.txt`,
    mimeType: 'text/plain',
    buffer: Buffer.from(sourceText),
  })
  await page.getByRole('button', { name: 'Extract and review privately' }).click()
  await expect(page.locator('.chief-source-detail pre')).toHaveText(sourceText)
  await page.getByText('Use an exact passage in Chief planning').click()
  const selection = page.getByLabel('Select text for Chief planning')
  await selection.focus()
  await selection.press('Home')
  await selection.press('Shift+End')
  await expect(page.locator('.chief-source-detail blockquote')).toHaveText(passageText)
  await page.getByLabel('I consent to use only these highlighted words in Chief planning.').check()
  await Promise.all([
    page.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/chief/conversations/${conversationId}`) &&
        response.request().method() === 'GET',
    ),
    page.getByRole('button', { name: 'Select exact passage for planning' }).click(),
  ])
  await expect(page.getByRole('list', { name: 'Selected planning passages' })).toContainText(
    passageText,
  )
  await page.getByText('Availability for planning').click()
  await page.getByLabel('Founder-stated start').fill(localInput(start))
  await page.getByLabel('Founder-stated end').fill(localInput(end))
  await page.getByLabel('I consent to use this founder-stated window in Chief planning.').check()
  await Promise.all([
    page.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/chief/conversations/${conversationId}`) &&
        response.request().method() === 'GET',
    ),
    page.getByRole('button', { name: 'Select founder-stated window for planning' }).click(),
  ])
  await expect(page.getByRole('list', { name: 'Selected planning windows' })).toContainText(
    'Founder-stated window',
  )

  await page.getByRole('button', { name: /01 Tell Chief/ }).click()
  await page.getByLabel('Add an answer or correction').fill(`${firstTitle}\n${secondTitle}`)
  await page.getByRole('button', { name: 'Send answer' }).click()
  await page.getByText('Edit project 1 details').click()
  await page.getByText('Edit project 2 details').click()
  await expect(page.getByLabel('Project 1 title')).toHaveValue(firstTitle)
  await expect(page.getByLabel('Project 2 title')).toHaveValue(secondTitle)
  await expect(
    page.getByText(
      /This proposal used 1 selected private passage and 1 selected availability window/,
    ),
  ).toBeVisible()
  await page.getByLabel(`Workspace for ${firstTitle}`).selectOption(seedWorkspaceId)
  await page.getByLabel(`Workspace for ${secondTitle}`).selectOption(secondWorkspaceId)
  const commit = page.getByRole('button', { name: 'Create projects and first assignments' })
  await expect(commit).toBeDisabled()
  const firstAck = page.getByLabel(
    new RegExp(
      `I acknowledge these selected private passages and availability windows may influence the plan for ${firstTitle}`,
    ),
  )
  const secondAck = page.getByLabel(
    new RegExp(
      `I acknowledge these selected private passages and availability windows may influence the plan for ${secondTitle}`,
    ),
  )
  await firstAck.check()
  await expect(commit).toBeDisabled()
  await secondAck.check()
  await expect(commit).toBeEnabled()
  await commit.click()
  await expect(page.getByText('2 projects created.')).toBeVisible()
  await page.getByRole('button', { name: 'Open Today' }).click()
  await expect(page.getByRole('heading', { name: firstTitle })).toBeVisible()
  await expect(page.getByRole('heading', { name: secondTitle })).toBeVisible()
})

test('real API and SQL: one named venture creates one corrected project that persists in Today', async ({
  page,
}) => {
  const suffix = Date.now().toString(36)
  const title = `Synthetic single venture ${suffix}`
  const plan = `Confirm the first customer interview for ${title}.`
  const priorityReason = `The founder chose a customer interview first ${suffix}.`
  const due = new Date(Date.now() + 3 * 24 * 60 * 60 * 1000)
  const dueLocal = new Date(due.getTime() - due.getTimezoneOffset() * 60_000)
    .toISOString()
    .slice(0, 16)
  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByLabel('Outcome or challenge')
    .fill('I need a realistic first day for one venture.')
  await page
    .getByLabel(/I agree to send this conversation to the configured AI planning provider/)
    .check()
  await page.getByRole('button', { name: 'Start with Chief of Staff' }).click()
  await expect(page.getByText('Chief of Staff asks')).toBeVisible()
  await page.getByLabel('Add an answer or correction').fill(title)
  await page.getByRole('button', { name: 'Send answer' }).click()
  await page.getByText('Edit project 1 details').click()
  await expect(page.getByLabel('Project 1 title')).toHaveValue(title)
  await expect(page.getByLabel('Project 2 title')).toHaveCount(0)
  await page.getByLabel('Project 1 first-day plan').fill(plan)
  await page.getByLabel('Project 1 due date').fill(dueLocal)
  await expect(page.getByText('Due date basis: Confirmed by you')).toBeVisible()
  await page.getByLabel('Project 1 priority reason').fill(priorityReason)
  await page.getByLabel('Project 1 first-action owner').selectOption('unassigned')
  await page
    .getByLabel('Project 1 decision question')
    .fill('Which customer step should we approve?')
  await page.getByLabel('Project 1 decision option 1').fill('Review customer criteria')
  await page.getByRole('button', { name: 'Save corrected plan' }).click()
  await expect(page.getByText('Revision 2')).toBeVisible()
  await page.getByLabel(`Workspace for ${title}`).selectOption(seedWorkspaceId)
  await page.getByRole('button', { name: 'Create projects and first assignments' }).click()
  await expect(page.getByText('1 project created.')).toBeVisible()
  await page.getByRole('button', { name: 'Open Today' }).click()
  const project = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: title }) })
  await expect(project).toBeVisible()
  await expect(project.getByText(plan)).toBeVisible()
  await expect(project.getByText(priorityReason)).toBeVisible()
  await expect(project.getByText(/confirmed by founder/)).toBeVisible()
  await expect(project.getByText(/Human owner: Unassigned/)).toBeVisible()
  await project.getByText('Project website knowledge').click()
  await project.getByLabel('Website URL').fill('https://fixtures.example.test/founder-site')
  await expect(project.getByRole('button', { name: 'Fetch for review' })).toBeDisabled()
  await project.getByLabel('Fetch this website for this project').check()
  await project.getByRole('button', { name: 'Fetch for review' }).click()
  await expect(project.getByText(/This synthetic website describes a venture/)).toBeVisible()
  await expect(project.getByText(/not a confirmed founder statement/)).toBeVisible()
  await project.getByRole('button', { name: 'Accept as internal context' }).click()
  await expect(project.getByText(/· accepted/)).toBeVisible()
  await project.getByText('Research from reviewed websites').click()
  await project.locator('.chief-research-sources input[type="checkbox"]').check()
  await project.getByLabel('Research question').fill('What does this venture describe?')
  await project.getByRole('button', { name: 'Start research' }).click()
  const researchRun = project
    .locator('.chief-research-run')
    .filter({ hasText: 'What does this venture describe?' })
  await expect(researchRun).toBeVisible()
  await expect
    .poll(
      async () => {
        await project.getByRole('button', { name: 'Refresh runs' }).click()
        return researchRun.locator('summary').innerText()
      },
      { timeout: 20_000 },
    )
    .toMatch(/completed/i)
  await researchRun.locator('summary').click()
  await expect(researchRun.getByText(/External, unverified claim/)).toBeVisible()
  await researchRun.getByRole('button', { name: 'Mark findings reviewed' }).click()
  await expect(researchRun.getByText(/review accepted/)).toBeVisible()
  await project.getByText('Recurring website watches').click()
  await project.getByLabel('Accepted website').selectOption({ index: 1 })
  await project
    .getByLabel('I consent to recurring fetches of this website until the watch expires or stops')
    .check()
  await project.getByRole('button', { name: 'Start website watch' }).click()
  const watch = project.locator('.chief-watch-row').first()
  await expect(watch.locator('summary')).toContainText(/active/i)
  await watch.locator('summary').click()
  await expect
    .poll(
      async () => {
        await watch.getByRole('button', { name: 'Refresh checks' }).click()
        return watch.locator('.chief-watch-check').first().innerText()
      },
      { timeout: 20_000 },
    )
    .toMatch(/unchanged/i)
  await watch.getByRole('button', { name: 'Pause watch' }).click()
  await expect(watch.locator('summary')).toContainText(/paused/i)
  await watch.getByLabel('Resume fetching this current accepted website').check()
  await watch.getByRole('button', { name: 'Resume watch' }).click()
  await expect(watch.locator('summary')).toContainText(/active/i)
  await watch.getByRole('button', { name: 'Stop watch' }).click()
  await expect(watch.locator('summary')).toContainText(/stopped/i)
  await expect(project.getByRole('button', { name: 'Start manual assignment' })).toHaveCount(0)
  await project.getByRole('button', { name: 'Assign first action to me' }).click()
  await expect(project.getByRole('button', { name: 'Start manual assignment' })).toBeVisible()
  await project.getByLabel(`Choose a decision for ${title}`).selectOption('review-goal')
  await project.getByRole('button', { name: 'Resolve decision' }).click()
  await expect(project.getByText('Resolved: Review customer criteria.')).toBeVisible()
  await project.getByRole('button', { name: 'Start manual assignment' }).click()
  await expect(project.getByText(/inProgress/)).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  await expect(page.getByText(plan)).toBeVisible()
  await expect(page.getByText(priorityReason)).toBeVisible()
  await expect(project.getByText('Resolved: Review customer criteria.')).toBeVisible()
  await project.getByText('Recurring website watches').click()
  const savedWatch = project.locator('.chief-watch-row').first()
  await expect(savedWatch.locator('summary')).toContainText(/stopped/i)
  await savedWatch.locator('summary').click()
  await savedWatch.getByRole('button', { name: 'Delete watch history' }).click()
  await savedWatch.getByRole('button', { name: 'Confirm delete watch history' }).click()
  await expect(project.locator('.chief-watch-row')).toHaveCount(0)
  await project.getByText('Project website knowledge').click()
  await expect(project.getByText(/This synthetic website describes a venture/)).toBeVisible()
  await project.getByRole('button', { name: 'Remove project website' }).click()
  await expect(project.getByText('No website has been reviewed for this project.')).toBeVisible()
  await project.getByText('Research from reviewed websites').click()
  await expect(project.locator('.chief-research-run')).toContainText('invalidated')
  await expect(project.getByText(/External, unverified claim/)).toHaveCount(0)
  const savedResearch = project.locator('.chief-research-run').first()
  await savedResearch.locator('summary').click()
  await savedResearch.getByRole('button', { name: 'Delete research history' }).click()
  await savedResearch.getByRole('button', { name: 'Confirm delete research history' }).click()
  await expect(project.locator('.chief-research-run')).toHaveCount(0)
})

test('real API and SQL: a founder reviews an intake URL before selecting its exact planning context', async ({
  page,
}) => {
  test.setTimeout(120_000)
  const site = 'https://fixtures.example.test/founder-site'
  const title = `Synthetic website venture ${Date.now().toString(36)}`
  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByLabel('Outcome or challenge')
    .fill(`I want a plan for a venture. Reference: ${site}`)
  await page
    .getByLabel(/I agree to send this conversation to the configured AI planning provider/)
    .check()
  await page.getByRole('button', { name: 'Start with Chief of Staff' }).click()
  await page.getByRole('button', { name: /02 Add context/ }).click()
  await page.getByText('Websites and private documents').click()
  await page.getByText('Website references in this conversation').click()
  await expect(page.getByRole('button', { name: `Use ${site}` })).toBeVisible()
  await page.getByRole('button', { name: `Use ${site}` }).click()
  await expect(page.getByLabel('Conversation website URL')).toHaveValue(site)
  await expect(page.getByRole('button', { name: 'Fetch website for review' })).toBeDisabled()
  await page.getByLabel('Fetch this website for private review').check()
  await page.getByRole('button', { name: 'Fetch website for review' }).click()
  await expect(page.getByText(/This synthetic website describes a venture/)).toBeVisible()
  await page.getByRole('button', { name: 'Accept as private reference' }).click()
  await expect(page.getByText(/select only the passage you want in Chief planning/)).toBeVisible()
  const savedWebsite = page.locator('.chief-source-list li').filter({ hasText: 'Reviewed website' })
  await expect(savedWebsite).toBeVisible()
  await savedWebsite.getByRole('button', { name: 'Review text' }).click()
  await expect(page.locator('.chief-source-detail pre')).toContainText(
    'This synthetic website describes',
  )
  await page.getByText('Use an exact passage in Chief planning').click()
  const selection = page.getByLabel('Select text for Chief planning')
  await selection.focus()
  await selection.press('Home')
  await selection.press('Shift+End')
  await page.getByLabel('I consent to use only these highlighted words in Chief planning.').check()
  await page.getByRole('button', { name: 'Select exact passage for planning' }).click()
  await expect(page.getByRole('list', { name: 'Selected planning passages' })).toContainText(
    'This synthetic website describes',
  )
  await page.getByRole('button', { name: /01 Tell Chief/ }).click()
  await page.getByLabel('Add an answer or correction').fill(title)
  await page.getByRole('button', { name: 'Send answer' }).click()
  await page.getByText('Edit project 1 details').click()
  await expect(page.getByLabel('Project 1 title')).toHaveValue(title)
  await expect(page.getByText(/This proposal used 1 selected private passage/)).toBeVisible()
  await page.getByLabel(`Workspace for ${title}`).selectOption(seedWorkspaceId)
  await page
    .getByLabel(
      new RegExp(
        `I acknowledge these selected private passages and availability windows may influence the plan for ${title}`,
      ),
    )
    .check()
  await page.getByRole('button', { name: 'Create projects and first assignments' }).click()
  await expect(page.getByText('1 project created.')).toBeVisible()
  await page.getByRole('button', { name: 'Open Today' }).click()
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
})

test('real API and SQL: founder corrects two project plans, starts manual work, and returns to Today', async ({
  page,
}) => {
  test.setTimeout(150_000)
  const suffix = Date.now().toString(36)
  const secondWorkspaceName = `Synthetic second venture ${suffix}`
  const investorTitle = `Synthetic investor outreach ${suffix}`
  const operationsTitle = `Synthetic operations venture ${suffix}`
  const investorPlan = `Review synthetic fundraising criteria ${suffix} and choose five prospects.`
  const operationsPlan = `Review synthetic operations sites ${suffix} and compare two options.`
  const manualResult = `Reviewed a synthetic prospect outline ${suffix}.`
  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await expect(page.getByRole('heading', { name: 'Start with Chief of Staff' })).toBeVisible()

  // Create the second workspace through the actual UI before mapping projects.
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Workspace & team/ })
    .click()
  await page.getByLabel('New organization name').fill(`Synthetic second org ${suffix}`)
  await page.getByRole('button', { name: 'Create organization', exact: true }).click()
  const createdOrganization = page.getByRole('option', { name: `Synthetic second org ${suffix}` })
  await expect(createdOrganization).toBeAttached()
  const organizationId = await createdOrganization.getAttribute('value')
  expect(organizationId).toBeTruthy()
  await expect(page.getByLabel('Organization for new workspace')).toHaveValue(organizationId!)
  await expect(page.getByRole('button', { name: 'Create workspace & switch' })).toBeEnabled()
  await page.getByLabel('New workspace name').fill(secondWorkspaceName)
  await page.getByRole('button', { name: 'Create workspace & switch' }).click()
  await expect(page.getByLabel('Active workspace')).not.toHaveValue(seedWorkspaceId)
  const secondWorkspaceId = await page.getByLabel('Active workspace').inputValue()

  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Chief of Staff/ })
    .click()
  await page.getByText('Speak instead of typing').first().click()
  await page.getByLabel('Or choose a recorded audio file').first().setInputFiles({
    name: 'synthetic-chief-intake.wav',
    mimeType: 'audio/wav',
    buffer: chiefSpeechFixture(),
  })
  await page
    .getByLabel(/I consent to upload this audio to the configured Speech provider/)
    .first()
    .check()
  await page.getByRole('button', { name: 'Transcribe for review' }).first().click()
  await expect(page.getByLabel('Outcome or challenge')).toHaveValue(
    'Synthetic fixture only: I believe operational progress begins with small measurable experiments.',
  )
  await page
    .getByLabel('Outcome or challenge')
    .fill('I have two ventures that need a realistic first-day plan. Ask me what matters most.')
  await page
    .getByLabel(/I agree to send this conversation to the configured AI planning provider/)
    .check()
  await page.getByRole('button', { name: 'Start with Chief of Staff' }).click()
  await expect(page.getByText('Chief of Staff asks')).toBeVisible()
  const conversationId = await page.getByLabel('Resume a conversation').inputValue()
  const passageText = `Synthetic private reference ${suffix}.`
  const sourceText = `${passageText}\nPrivate ending for the conversation only.`
  await page.getByRole('button', { name: /02 Add context/ }).click()
  await page.getByText('Websites and private documents').click()
  await page.getByLabel('Choose a private reference document').setInputFiles({
    name: `synthetic-chief-reference-${suffix}.txt`,
    mimeType: 'text/plain',
    buffer: Buffer.from(sourceText),
  })
  await page.getByRole('button', { name: 'Extract and review privately' }).click()
  await expect(page.locator('.chief-source-detail pre')).toHaveText(sourceText)
  await page.getByRole('button', { name: /01 Tell Chief/ }).click()
  await page
    .getByLabel('Add an answer or correction')
    .fill(`Synthetic fundraising venture ${suffix}\n${operationsTitle}`)
  await page.getByRole('button', { name: 'Send answer' }).click()
  await page.getByText('Edit project 1 details').click()
  await page.getByText('Edit project 2 details').click()
  await expect(page.getByLabel('Project 1 title')).toHaveValue(
    `Synthetic fundraising venture ${suffix}`,
  )
  await page.getByLabel('Project 1 title').fill(investorTitle)
  await page.getByLabel('Project 1 first-day plan').fill(investorPlan)
  await page.getByLabel('Project 2 first-day plan').fill(operationsPlan)
  await page.getByRole('button', { name: 'Save corrected plan' }).click()
  await expect(page.getByText('Revision 2')).toBeVisible()
  await page.getByLabel(`Workspace for ${investorTitle}`).selectOption(seedWorkspaceId)
  await page.getByLabel(`Workspace for ${operationsTitle}`).selectOption(secondWorkspaceId)
  await page.getByRole('button', { name: 'Create projects and first assignments' }).click()
  await expect(page.getByText('2 projects created.')).toBeVisible()
  await page.getByRole('button', { name: 'Open Today' }).click()
  await expect(page.getByRole('heading', { name: investorTitle })).toBeVisible()
  await expect(page.getByRole('heading', { name: operationsTitle })).toBeVisible()
  const firstProject = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: investorTitle }) })
  const secondProject = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: operationsTitle }) })
  await expect(firstProject.getByText(investorPlan)).toBeVisible()
  await expect(secondProject.getByText(operationsPlan)).toBeVisible()
  await expect(firstProject.getByText(operationsPlan)).toHaveCount(0)
  await expect(secondProject.getByText(investorPlan)).toHaveCount(0)
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Chief of Staff/ })
    .click()
  await page.getByLabel('Resume a conversation').selectOption(conversationId)
  await page.getByRole('button', { name: /02 Add context/ }).click()
  await page.getByText('Websites and private documents').click()
  await page.getByRole('button', { name: 'Review text' }).click()
  await page.getByText('Share an exact passage with a project').click()
  const selection = page.getByLabel('Select text to share')
  await selection.focus()
  await selection.press('Home')
  await selection.press('Shift+End')
  await expect(page.locator('.chief-source-detail blockquote')).toHaveText(passageText)
  await page.getByLabel('Project that may use this passage').selectOption({ label: investorTitle })
  await page.getByRole('button', { name: 'Share selected passage' }).click()
  await expect(page.getByText('The exact passage is now available in that project.')).toBeVisible()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  const investorWithPassage = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: investorTitle }) })
  const operationsWithoutPassage = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: operationsTitle }) })
  await investorWithPassage.getByText('Selected reference passages').click()
  await operationsWithoutPassage.getByText('Selected reference passages').click()
  await expect(investorWithPassage.getByText(passageText)).toBeVisible()
  await expect(operationsWithoutPassage.getByText(passageText)).toHaveCount(0)
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Chief of Staff/ })
    .click()
  await page.getByLabel('Resume a conversation').selectOption(conversationId)
  await page.getByRole('button', { name: /02 Add context/ }).click()
  await page.getByText('Websites and private documents').click()
  await page.getByRole('button', { name: 'Review text' }).click()
  await page.getByRole('button', { name: 'Delete this private source' }).click()
  await page.getByRole('button', { name: 'Confirm deletion' }).click()
  await expect(page.locator('.chief-source-detail')).toHaveCount(0)
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  const investorAfterDeletion = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: investorTitle }) })
  await investorAfterDeletion.getByText('Selected reference passages').click()
  await expect(investorAfterDeletion.getByText(passageText)).toHaveCount(0)
  await firstProject.getByRole('button', { name: 'Start manual assignment' }).click()
  await expect(firstProject.getByText(/inProgress/)).toBeVisible()
  await firstProject.getByLabel('Result for Write and review the first action').fill(manualResult)
  await firstProject.getByRole('button', { name: 'Complete manual assignment' }).click()
  await expect(firstProject.getByText(`Result: ${manualResult}`)).toBeVisible()

  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  await expect(page.getByRole('heading', { name: investorTitle })).toBeVisible()
  await expect(page.getByRole('heading', { name: operationsTitle })).toBeVisible()
  await expect(page.getByText(`Result: ${manualResult}`)).toBeVisible()
})

test('real API and SQL: a founder delegates work and reviews a teammate result', async ({
  page,
}) => {
  test.setTimeout(120_000)
  const title = `Synthetic delegation venture ${Date.now().toString(36)}`
  await page.goto('/')
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByLabel('Outcome or challenge')
    .fill('Prepare an operations plan for a new venture.')
  await page
    .getByLabel(/I agree to send this conversation to the configured AI planning provider/)
    .check()
  await page.getByRole('button', { name: 'Start with Chief of Staff' }).click()
  await page.getByLabel('Add an answer or correction').fill(title)
  await page.getByRole('button', { name: 'Send answer' }).click()
  await page.getByText('Edit project 1 details').click()
  await expect(page.getByLabel('Project 1 title')).toHaveValue(title)
  await page.getByLabel(`Workspace for ${title}`).selectOption(seedWorkspaceId)
  await page.getByRole('button', { name: 'Create projects and first assignments' }).click()
  await page.getByRole('button', { name: 'Open Today' }).click()
  const card = page
    .locator('.chief-project')
    .filter({ has: page.getByRole('heading', { name: title }) })
  await card.getByText('Delegate work to a teammate').click()
  await card.getByLabel(`Teammate for ${title}`).selectOption(editorId)
  await card.getByLabel('Assignment title').fill('Compare two synthetic suppliers')
  await card.getByLabel('Expected result for review').fill('Return a sourced comparison.')
  await card.getByRole('button', { name: 'Offer assignment and grant project access' }).click()
  await expect(card.getByText(/Compare two synthetic suppliers/)).toBeVisible()
  await expect(card.getByText(/30 minute limit · offered/)).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByLabel('Local demo persona').selectOption(editorId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  await expect(card.getByRole('heading', { name: title })).toBeVisible()
  await card.getByRole('button', { name: 'Accept delegated assignment' }).click()
  await card.getByRole('button', { name: 'Start delegated assignment' }).click()
  await card
    .getByLabel('Result for Compare two synthetic suppliers')
    .fill('Supplier A is documented.')
  await card.getByRole('button', { name: 'Submit for review' }).click()
  await expect(card.getByText(/30 minute limit · submitted/)).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByLabel('Local demo persona').selectOption(adminId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  await expect(card.getByText('Result: Supplier A is documented.')).toBeVisible()
  await card
    .getByLabel('Review note for Compare two synthetic suppliers')
    .fill('Checked the source.')
  await card.getByRole('button', { name: 'Approve result' }).click()
  await expect(card.getByText(/30 minute limit · approved/)).toBeVisible()
  await expect(card.getByText('Review: Checked the source.')).toBeVisible()
  await card.getByText('Delegate work to a teammate').click()
  await card.getByRole('button', { name: /Revoke .* project access/ }).click()
  await card.getByText('Delegate work to a teammate').click()
  await expect(card.getByText(/Sam Rivera · revoked/)).toBeVisible()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByLabel('Local demo persona').selectOption(editorId)
  await page.getByRole('button', { name: /Enter local workspace/ }).click()
  await page
    .getByRole('navigation', { name: 'Workspace sections' })
    .getByRole('button', { name: /Today Your priorities/ })
    .click()
  await expect(page.getByRole('heading', { name: title })).toHaveCount(0)
})
