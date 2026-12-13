import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { App } from './App'
import { ChiefPage, ProjectsPage, TodayPage } from './Chief'
import { anonymousSession, executive, ids, ownerSession, workspace } from './test/fixtures'
import { json, mockApi, problem, unexpected } from './test/server'

const conversationId = '90000000-0000-0000-0000-000000000001'
const firstCandidateId = '90000000-0000-0000-0000-000000000002'
const secondCandidateId = '90000000-0000-0000-0000-000000000003'
const firstProjectId = '90000000-0000-0000-0000-000000000004'
const secondProjectId = '90000000-0000-0000-0000-000000000005'

function proposal(revision = 1) {
  return {
    revision,
    firstDayPlan: 'Confirm the most urgent dependency, then assign two bounded tasks.',
    candidates: [
      {
        id: firstCandidateId,
        title: 'Fundraising',
        goal: 'Get credible investor conversations.',
        outcome: 'A reviewed shortlist and next steps.',
        firstDayPlan: 'Review investor criteria in the fundraising workspace.',
        workspaceSuggestion: 'Venture A',
        firstAssignment: 'Prepare a prospect shortlist',
        firstAssignmentOutcome: 'Five evidence-backed prospects',
        timeLimitMinutes: 45,
        dueAtUtc: '2026-12-10T12:00:00Z',
        dueBasis: 'suggested',
        priorityReason: 'An investor conversation is approaching.',
        firstActionOwner: 'founder',
        decision: {
          question: 'Which investor group should we approach first?',
          options: [
            { id: 'existing', label: 'Existing contacts' },
            { id: 'new', label: 'New contacts' },
          ],
        },
        context: [
          { text: 'Founder mentioned funding', provenance: 'confirmed', userTurnNumber: 1 },
        ],
      },
      {
        id: secondCandidateId,
        title: 'Operations',
        goal: 'Set up the first site.',
        outcome: 'A site comparison.',
        firstDayPlan: 'Review site criteria in the operations workspace.',
        workspaceSuggestion: 'Venture B',
        firstAssignment: 'Compare two sites',
        firstAssignmentOutcome: 'Documented pros and cons',
        timeLimitMinutes: 60,
        context: [
          { text: 'Founder mentioned the site', provenance: 'confirmed', userTurnNumber: 1 },
        ],
      },
    ],
  }
}

function conversation(status = 'proposed', revision = 1) {
  return {
    id: conversationId,
    version: revision,
    status,
    question: null,
    turns: [
      {
        id: '90000000-0000-0000-0000-000000000006',
        number: 1,
        role: 'user',
        text: 'I need capital and an operations site.',
        at: '2026-12-05T12:00:00Z',
      },
    ],
    proposal: status === 'proposed' || status === 'committed' ? proposal(revision) : null,
    planner: status === 'consentRequired' ? '' : 'deterministic',
    promptVersion: 'chief-v1',
    updatedAt: '2026-12-05T12:00:00Z',
  }
}

function project(id: string, workspaceId: string, title: string) {
  return {
    id,
    workspaceId,
    title,
    goal: `${title} goal`,
    outcome: `${title} outcome`,
    firstDayPlan: 'Confirm the urgent dependency.',
    status: 'active',
    version: 1,
    assignments: [
      {
        id: `${id.slice(0, -1)}a`,
        workspaceId,
        projectId: id,
        title: `First ${title} task`,
        expectedOutcome: 'A reviewable result',
        ownerAccountId: ids.owner,
        status: 'planned',
        timeLimitMinutes: 45,
        result: null,
        version: 1,
      },
    ],
  }
}

describe('founder first-day journey', () => {
  it('resumes the newest mission with only its authorized projects and latest research status', async () => {
    const user = userEvent.setup({ delay: null })
    const openProject = vi.fn()
    const linked = {
      ...project(firstProjectId, ids.workspace, 'Fundraising'),
      sourceConversationId: conversationId,
    }
    const unrelated = {
      ...project(secondProjectId, ids.workspace, 'Private other goal'),
      sourceConversationId: 'other-conversation',
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([conversation('committed')])
      if (request.url === `/api/chief/conversations/${conversationId}`)
        return json(conversation('committed'))
      if (request.url === '/api/today')
        return json({
          generatedAt: '2026-12-11T12:00:00Z',
          projects: [linked, unrelated],
          researchRuns: [
            {
              workspaceId: ids.workspace,
              projectId: firstProjectId,
              runId: 'run-1',
              status: 'partial',
              reviewStatus: 'pending',
              attempts: 1,
              updatedAt: '2026-12-11T12:00:00Z',
              answerPreview: 'Two investor leads need review.',
            },
          ],
        })
      if (
        request.url.endsWith('/planning-passages') ||
        request.url.endsWith('/availability-selections')
      )
        return json([])
      return unexpected(request)
    })
    render(
      <ChiefPage
        workspaces={[workspace]}
        onProjectsCreated={vi.fn()}
        onOpenProject={openProject}
        onManageWorkspaces={vi.fn()}
      />,
    )
    const mission = await screen.findByRole(
      'region',
      { name: 'Current mission' },
      { timeout: 5000 },
    )
    expect(await within(mission).findByRole('heading', { name: 'Fundraising' })).toBeVisible()
    expect(mission).toHaveTextContent('Fundraising')
    expect(mission).not.toHaveTextContent('Private other goal')
    expect(mission).toHaveTextContent('Partial research result; review needed')
    expect(mission).toHaveTextContent('Two investor leads need review.')
    expect(within(mission).getByText('Review results')).toHaveAttribute('aria-current', 'step')
    expect(within(mission).getByText('Project work')).toHaveClass('done')
    await user.click(within(mission).getByRole('button', { name: 'Review result' }))
    expect(openProject).toHaveBeenCalledWith(ids.workspace, firstProjectId)
    expect(
      requests.filter((request) => request.url === `/api/chief/conversations/${conversationId}`),
    ).toHaveLength(1)
    await user.click(screen.getByRole('button', { name: 'New goal' }))
    expect(screen.getByLabelText('Outcome or challenge')).toBeVisible()
    expect(screen.queryByRole('region', { name: 'Current mission' })).not.toBeInTheDocument()
  })

  it('does not reopen an old mission after New goal wins an in-flight resume', async () => {
    const user = userEvent.setup({ delay: null })
    let finishOpen: ((response: Response) => void) | undefined
    const pendingOpen = new Promise<Response>((resolve) => {
      finishOpen = resolve
    })
    mockApi((request) => {
      if (request.url === '/api/chief/conversations') return json([conversation('committed')])
      if (request.url === `/api/chief/conversations/${conversationId}`) return pendingOpen
      if (
        request.url.endsWith('/planning-passages') ||
        request.url.endsWith('/availability-selections')
      )
        return json([])
      return unexpected(request)
    })
    render(
      <ChiefPage
        workspaces={[workspace]}
        onProjectsCreated={vi.fn()}
        onOpenProject={vi.fn()}
        onManageWorkspaces={vi.fn()}
      />,
    )
    expect(await screen.findByRole('button', { name: 'New goal' }, { timeout: 5000 })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'New goal' }))
    await act(async () => {
      finishOpen?.(json(conversation('committed')))
    })
    expect(screen.getByLabelText('Outcome or challenge')).toBeVisible()
    expect(screen.queryByRole('region', { name: 'Current mission' })).not.toBeInTheDocument()
  })
  it('explains why review is not ready and returns to the Chief question without requiring context', async () => {
    const user = userEvent.setup({ delay: null })
    const current = {
      ...conversation('question'),
      question: 'What funding amount are you seeking?',
    }
    mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json([current])
      if (request.url === `/api/chief/conversations/${conversationId}`) return json(current)
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.selectOptions(await screen.findByLabelText('Resume a conversation'), conversationId)
    expect(await screen.findByText('Chief of Staff asks')).toBeVisible()
    expect(
      screen.getByRole('heading', { name: 'What funding amount are you seeking?' }),
    ).toBeVisible()
    expect(screen.getByLabelText('Add an answer or correction')).toBeVisible()
    expect(screen.getByText(/Conversation so far/).closest('details')).not.toHaveAttribute('open')
    await user.click(screen.getByRole('button', { name: /02 Add context/ }))
    expect(
      screen.getByText(
        'Chief needs your answer before proposing a plan. You can skip all optional context.',
      ),
    ).toBeVisible()
    const review = screen.getByRole('button', { name: /03 Review & start/ })
    expect(review).toBeEnabled()
    await user.click(review)
    const reviewStatus = screen
      .getByRole('heading', { name: 'Answer Chief first' })
      .closest('section')
    expect(within(reviewStatus!).getByText('What funding amount are you seeking?')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Answer Chief’s question' }))
    expect(screen.getByLabelText('Add an answer or correction')).toBeVisible()
  })

  it('keeps Today compact and labels recorded human work without claiming agent progress', async () => {
    const user = userEvent.setup({ delay: null })
    const onOpenProject = vi.fn()
    const first = project(firstProjectId, ids.workspace, 'Fundraising')
    const second = project(secondProjectId, ids.workspace, 'Operations')
    const working = { ...first, assignments: [{ ...first.assignments[0]!, status: 'inProgress' }] }
    const ready = {
      ...second,
      assignments: [
        { ...second.assignments[0]!, status: 'completed', result: 'A human reviewed the sites.' },
      ],
    }
    mockApi((request) =>
      request.url === '/api/today'
        ? json({
            generatedAt: '2026-12-11T12:00:00Z',
            projects: [working, ready],
            researchRuns: [],
          })
        : unexpected(request),
    )
    render(
      <TodayPage
        workspaces={[workspace]}
        accountId={ids.owner}
        onStart={vi.fn()}
        onOpenProject={onOpenProject}
      />,
    )
    const workingGroup = await screen.findByRole('region', { name: 'Working' })
    const readyGroup = screen.getByRole('region', { name: 'Ready' })
    expect(workingGroup).toHaveTextContent('Your human assignment is in progress')
    expect(workingGroup).not.toHaveTextContent('Researcher not started')
    expect(readyGroup).toHaveTextContent('Human assignment completed')
    expect(readyGroup).not.toHaveTextContent('Researcher not started')
    expect(
      screen.queryByRole('button', { name: 'Complete manual assignment' }),
    ).not.toBeInTheDocument()
    await user.click(within(readyGroup).getByRole('button', { name: 'Review human result' }))
    expect(onOpenProject).toHaveBeenCalledWith(ids.workspace, secondProjectId)
  })

  it('shows failed research as needing action and hides its stale answer preview', async () => {
    const user = userEvent.setup({ delay: null })
    const onOpenProject = vi.fn()
    const failed = { ...project(firstProjectId, ids.workspace, 'Fundraising'), assignments: [] }
    const queued = { ...project(secondProjectId, ids.workspace, 'Operations'), assignments: [] }
    mockApi((request) =>
      request.url === '/api/today'
        ? json({
            generatedAt: '2026-12-11T12:00:00Z',
            projects: [failed, queued],
            researchRuns: [
              {
                workspaceId: ids.workspace,
                projectId: firstProjectId,
                runId: 'failed-run',
                status: 'failed',
                reviewStatus: 'pending',
                attempts: 1,
                updatedAt: '2026-12-11T12:00:00Z',
                answerPreview: 'This answer must stay hidden.',
              },
              {
                workspaceId: ids.workspace,
                projectId: secondProjectId,
                runId: 'queued-run',
                status: 'queued',
                reviewStatus: 'pending',
                attempts: 0,
                updatedAt: '2026-12-11T12:00:00Z',
                answerPreview: null,
              },
            ],
          })
        : unexpected(request),
    )
    render(
      <TodayPage
        workspaces={[workspace]}
        accountId={ids.owner}
        onStart={vi.fn()}
        onOpenProject={onOpenProject}
      />,
    )
    const needsYou = await screen.findByRole('region', { name: 'Needs you' })
    const working = screen.getByRole('region', { name: 'Working' })
    expect(needsYou).toHaveTextContent('Research failed; review in project')
    expect(needsYou).not.toHaveTextContent('This answer must stay hidden.')
    expect(working).toHaveTextContent('Research queued')
    await user.click(within(needsYou).getByRole('button', { name: 'Resolve research' }))
    expect(onOpenProject).toHaveBeenCalledWith(ids.workspace, firstProjectId)
  })

  it('shows website page review as the next action without exposing invalidated site details', async () => {
    const user = userEvent.setup({ delay: null })
    const onOpenProject = vi.fn()
    const review = { ...project(firstProjectId, ids.workspace, 'Fundraising'), assignments: [] }
    const changed = { ...project(secondProjectId, ids.workspace, 'Operations'), assignments: [] }
    const stoppedId = '90000000-0000-0000-0000-000000000006'
    const stopped = { ...project(stoppedId, ids.workspace, 'Partnerships'), assignments: [] }
    mockApi((request) =>
      request.url === '/api/today'
        ? json({
            generatedAt: '2026-12-13T12:00:00Z',
            projects: [review, changed, stopped],
            researchRuns: [],
            scoutRuns: [
              {
                workspaceId: ids.workspace,
                projectId: firstProjectId,
                runId: 'site-review',
                status: 'awaitingReview',
                targetName: 'Example Ventures',
                pagesFetched: 3,
                pagesToReview: 2,
                pagesAccepted: 1,
                attempts: 1,
                updatedAt: '2026-12-13T12:00:00Z',
                errorCode: null,
              },
              {
                workspaceId: ids.workspace,
                projectId: secondProjectId,
                runId: 'site-invalidated',
                status: 'invalidated',
                targetName: null,
                pagesFetched: 0,
                pagesToReview: 0,
                pagesAccepted: 0,
                attempts: 1,
                updatedAt: '2026-12-13T12:00:00Z',
                errorCode: 'sourceAccessChanged',
              },
              {
                workspaceId: ids.workspace,
                projectId: stoppedId,
                runId: 'site-stopped',
                status: 'cancelled',
                targetName: null,
                pagesFetched: 0,
                pagesToReview: 0,
                pagesAccepted: 0,
                attempts: 1,
                updatedAt: '2026-12-13T12:00:00Z',
                errorCode: null,
              },
            ],
          })
        : unexpected(request),
    )
    render(
      <TodayPage
        workspaces={[workspace]}
        accountId={ids.owner}
        onStart={vi.fn()}
        onOpenProject={onOpenProject}
      />,
    )
    const needsYou = await screen.findByRole('region', { name: 'Needs you' })
    expect(needsYou).toHaveTextContent('Website pages ready for review')
    expect(needsYou).toHaveTextContent('2 pages need your review')
    expect(needsYou).toHaveTextContent('Website scout · Example Ventures · 3 pages read')
    expect(needsYou).toHaveTextContent('Website scout needs attention')
    expect(needsYou).not.toHaveTextContent('site-invalidated')
    const ready = screen.getByRole('region', { name: 'Ready' })
    expect(ready).toHaveTextContent('Website scout stopped')
    expect(ready).not.toHaveTextContent('0 pages read')
    await user.click(within(needsYou).getByRole('button', { name: 'Review website pages' }))
    expect(onOpenProject).toHaveBeenCalledWith(ids.workspace, firstProjectId)
  })

  it('closes selected detail when current project access is removed, including a late detail response', async () => {
    const user = userEvent.setup({ delay: null })
    let allowed = true
    let completeDetail: (response: Response) => void = () => {
      throw new Error('Detail read did not start')
    }
    const pendingDetail = new Promise<Response>((resolve) => {
      completeDetail = resolve
    })
    const onSelectProject = vi.fn()
    mockApi((request) => {
      if (request.url === '/api/today')
        return json({
          generatedAt: '2026-12-11T12:00:00Z',
          projects: allowed ? [project(firstProjectId, ids.workspace, 'Private project')] : [],
        })
      if (request.url === `/api/workspaces/${ids.workspace}/projects/${firstProjectId}`)
        return pendingDetail
      return unexpected(request)
    })
    render(
      <ProjectsPage
        workspaces={[workspace]}
        accountId={ids.owner}
        selectedProject={{ workspaceId: ids.workspace, projectId: firstProjectId }}
        onSelectProject={onSelectProject}
      />,
    )
    expect(await screen.findByText('Checking current project access…')).toBeVisible()
    allowed = false
    await user.click(screen.getByRole('button', { name: 'Refresh projects' }))
    expect(
      await screen.findByText(/selected project is no longer in your authorized list/),
    ).toBeVisible()
    expect(
      screen.queryByRole('region', { name: 'Selected project detail' }),
    ).not.toBeInTheDocument()
    expect(onSelectProject).toHaveBeenCalledWith(null)
    await act(async () => {
      completeDetail(
        json({
          ...project(firstProjectId, ids.workspace, 'Private project'),
          outcome: 'Late private detail',
        }),
      )
      await pendingDetail
    })
    expect(screen.queryByText('Late private detail')).not.toBeInTheDocument()
  })

  it('shows due rationale, resolves a decision, and requires claiming unassigned work before Start', async () => {
    const user = userEvent.setup({ delay: null })
    const decisionId = '90000000-0000-0000-0000-000000000077'
    const first = project(firstProjectId, ids.workspace, 'Fundraising')
    const decision = {
      id: decisionId,
      workspaceId: ids.workspace,
      projectId: firstProjectId,
      question: 'Which first step should we approve?',
      options: [
        { id: 'review', label: 'Review criteria' },
        { id: 'outreach', label: 'Begin outreach' },
      ],
      status: 'open',
      version: 1,
      resolvedOptionId: null,
      resolvedAt: null,
    }
    let claimed = false
    let resolved = false
    let claimFails = true
    const assignmentId = first.assignments[0]!.id
    const projectPath = `/api/workspaces/${ids.workspace}/projects/${firstProjectId}`
    const currentProject = () => ({
      ...first,
      dueAtUtc: '2026-12-10T12:00:00Z',
      dueBasis: 'suggested',
      priorityReason: 'Investor deadline needs review.',
      decision: resolved
        ? {
            ...decision,
            status: 'resolved',
            version: 2,
            resolvedOptionId: 'review',
            resolvedAt: '2026-12-06T12:00:00Z',
          }
        : decision,
      assignments: [
        {
          ...first.assignments[0],
          ownerAccountId: claimed ? ids.owner : null,
          version: claimed ? 2 : 1,
        },
      ],
    })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/conversations') return json([])
      if (request.url === '/api/today')
        return json({
          generatedAt: '2026-12-05T12:00:00Z',
          projects: [currentProject()],
        })
      if (request.url === projectPath && request.method === 'GET') return json(currentProject())
      if (
        request.url ===
        `/api/workspaces/${ids.workspace}/projects/${firstProjectId}/source-passages`
      )
        return json([])
      if (
        request.url ===
        `/api/workspaces/${ids.workspace}/projects/${firstProjectId}/assignments/${assignmentId}/claim`
      ) {
        if (claimFails) return problem(503, 'retryLater', 'Claim was not confirmed.')
        claimed = true
        return json({ ...first.assignments[0], ownerAccountId: ids.owner, version: 2 })
      }
      if (
        request.url ===
        `/api/workspaces/${ids.workspace}/projects/${firstProjectId}/decisions/${decisionId}/resolve`
      ) {
        resolved = true
        return json({
          ...decision,
          status: 'resolved',
          version: 2,
          resolvedOptionId: 'review',
          resolvedAt: '2026-12-06T12:00:00Z',
        })
      }
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.click(await screen.findByRole('button', { name: /Today Your priorities/ }))
    const card = await screen.findByRole('article', { name: '' })
    expect(card).toHaveTextContent('Decision open')
    expect(card).toHaveTextContent('Which first step should we approve?')
    expect(card).not.toHaveTextContent('Investor deadline needs review.')
    expect(
      screen.queryByRole('button', { name: 'Start manual assignment' }),
    ).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Make decision' }))
    const detail = await screen.findByRole('region', { name: 'Selected project detail' })
    await waitFor(() => expect(detail).toHaveTextContent('Investor deadline needs review.'))
    expect(detail).toHaveTextContent('Chief suggestion, not confirmed')
    expect(detail).toHaveTextContent('Human owner: Unassigned')
    await user.click(screen.getByRole('button', { name: 'Assign first action to me' }))
    expect(await screen.findByText('Claim was not confirmed.')).toBeVisible()
    claimFails = false
    await user.click(screen.getByRole('button', { name: 'Assign first action to me' }))
    expect(await screen.findByRole('button', { name: 'Start manual assignment' })).toBeVisible()
    const claimRequests = requests.filter((item) => item.url.endsWith('/claim'))
    expect(claimRequests).toHaveLength(2)
    expect(claimRequests[0]?.body).toEqual({ expectedVersion: 1 })
    expect(claimRequests[1]?.headers.get('Idempotency-Key')).toBe(
      claimRequests[0]?.headers.get('Idempotency-Key'),
    )
    await user.selectOptions(screen.getByLabelText('Choose a decision for Fundraising'), 'review')
    await user.click(screen.getByRole('button', { name: 'Resolve decision' }))
    expect(await screen.findByText('Resolved: Review criteria.')).toBeVisible()
    const resolveRequest = requests.find((item) => item.url.endsWith('/resolve'))
    expect(resolveRequest?.body).toEqual({ expectedVersion: 1, optionId: 'review' })
    expect(resolveRequest?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
  })

  it('reopens the conversation after a declined Google connection without claiming success', async () => {
    window.history.replaceState({}, '', `/?google=denied&conversationId=${conversationId}`)
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json([conversation('question')])
      if (request.url === `/api/chief/conversations/${conversationId}`)
        return json(conversation('question'))
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === `/api/chief/conversations/${conversationId}/sources`) return json([])
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    expect(await screen.findByText(/Google connection was declined/)).toBeVisible()
    expect(screen.getByLabelText('Resume a conversation')).toHaveValue(conversationId)
    await userEvent
      .setup({ delay: null })
      .click(screen.getByRole('button', { name: /01 Tell Chief/ }))
    expect(
      within(screen.getByRole('region', { name: 'Speak your answer' })).getByRole('button', {
        name: /Speak instead of typing/,
      }),
    ).toBeVisible()
    expect(window.location.search).toBe('')
    expect(requests.some((item) => item.url === '/api/chief/google/connections')).toBe(false)
    expect(screen.queryByText(/Google connection completed/)).not.toBeInTheDocument()
  })

  it('selects one Drive file for private import and disconnects without deleting imported text', async () => {
    const user = userEvent.setup({ delay: null })
    const fileId = 'syntheticDriveFile123'
    const base = `/api/chief/conversations/${conversationId}`
    const selectedFile = {
      fileId,
      name: 'synthetic-drive.txt',
      mediaType: 'text/plain',
      canDownload: true,
      selectedAt: '2026-12-05T12:00:00Z',
    }
    const importedSource = {
      id: '90000000-0000-0000-0000-000000000008',
      conversationId,
      fileName: 'synthetic-drive.txt',
      mediaType: 'text/plain',
      sha256: 'synthetic-digest',
      extractedText: 'Private synthetic Drive evidence',
      textLength: 32,
      origin: 'googleDrive',
      providerResourceId: fileId,
      createdAt: '2026-12-05T12:00:00Z',
    }
    let connected = true
    let selected = false
    let imported = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json([conversation('question')])
      if (request.url === base && request.method === 'GET') return json(conversation('question'))
      if (request.url === '/api/chief/google/connection' && request.method === 'GET')
        return json({
          connected,
          grantedScopes: connected ? ['drive.readonly'] : [],
          connectedAt: null,
        })
      if (request.url === '/api/chief/google/connection' && request.method === 'DELETE') {
        connected = false
        selected = false
        return json({ disconnected: true, providerRevocationConfirmed: false })
      }
      if (request.url === `${base}/google/drive-selections` && request.method === 'GET')
        return json(selected ? [selectedFile] : [])
      if (request.url === `${base}/google/drive-selections` && request.method === 'POST') {
        selected = true
        return json(selectedFile)
      }
      if (
        request.url === `${base}/google/drive-selections/${fileId}/import` &&
        request.method === 'POST'
      ) {
        imported = true
        return json(importedSource)
      }
      if (request.url === `${base}/sources` && request.method === 'GET')
        return json(imported ? [importedSource] : [])
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.selectOptions(await screen.findByLabelText('Resume a conversation'), conversationId)
    await user.click(screen.getByRole('button', { name: /02 Add context/ }))
    await user.click(screen.getByText('Google Drive, Gmail, and Calendar'))
    await user.click(screen.getByText('Websites and private documents'))
    await user.type(
      await screen.findByLabelText('Google Drive file link or ID'),
      `https://drive.google.com/file/d/${fileId}/view`,
    )
    await user.click(screen.getByRole('button', { name: 'Select this Drive file' }))
    expect(await screen.findByRole('button', { name: 'Import privately' })).toBeVisible()
    expect(screen.getByRole('region', { name: 'Google Drive connection' })).toHaveTextContent(
      'synthetic-drive.txt · text/plain',
    )
    expect(
      requests.find((item) => item.method === 'POST' && item.url.endsWith('/drive-selections'))
        ?.body,
    ).toMatchObject({ fileId })
    await user.click(screen.getByRole('button', { name: 'Import privately' }))
    expect(
      await screen.findByText(/Imported synthetic-drive.txt into private reference documents/),
    ).toBeVisible()
    expect(
      requests
        .find((item) => item.method === 'POST' && item.url.endsWith('/import'))
        ?.headers.get('Idempotency-Key'),
    ).toMatch(/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i)
    await user.click(screen.getByRole('button', { name: 'Disconnect all Google access' }))
    expect(await screen.findByText(/All Google access was disconnected/)).toBeVisible()
    expect(screen.getByRole('region', { name: 'Private conversation sources' })).toHaveTextContent(
      'synthetic-drive.txt',
    )
  })

  it('lets the account owner review and delete extracted private source text', async () => {
    const user = userEvent.setup({ delay: null })
    const sourceId = '90000000-0000-0000-0000-000000000007'
    const path = `/api/chief/conversations/${conversationId}/sources`
    const detail = {
      id: sourceId,
      conversationId,
      fileName: 'synthetic-notes.txt',
      mediaType: 'text/plain',
      sha256: 'synthetic-digest',
      extractedText: 'Synthetic evidence only',
      createdAt: '2026-12-05T12:00:00Z',
    }
    let saved = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json([conversation('question')])
      if (request.url === `/api/chief/conversations/${conversationId}`)
        return json(conversation('question'))
      if (request.url === path && request.method === 'GET')
        return json(saved ? [{ ...detail, textLength: detail.extractedText.length }] : [])
      if (request.url === path && request.method === 'POST') {
        saved = true
        return json(detail)
      }
      if (request.url === `${path}/${sourceId}` && request.method === 'GET') return json(detail)
      if (request.url === `${path}/${sourceId}` && request.method === 'DELETE') {
        saved = false
        return json({ deleted: true })
      }
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.selectOptions(await screen.findByLabelText('Resume a conversation'), conversationId)
    await user.click(screen.getByRole('button', { name: /02 Add context/ }))
    expect(screen.getByLabelText('Add an answer or correction')).not.toBeVisible()
    expect(screen.getByText('Step 2 of 3 · Optional context')).toBeVisible()
    await user.click(screen.getByText('Websites and private documents'))
    const sources = await screen.findByRole('region', { name: 'Private conversation sources' })
    await user.upload(
      screen.getByLabelText('Choose a private reference document'),
      new File(['Synthetic evidence only'], 'synthetic-notes.txt', { type: 'text/plain' }),
    )
    await user.click(screen.getByRole('button', { name: 'Extract and review privately' }))
    expect(await screen.findByText('Synthetic evidence only', { selector: 'pre' })).toBeVisible()
    const upload = requests.find((item) => item.url === path && item.method === 'POST')
    expect(upload?.body).toBeInstanceOf(FormData)
    expect(upload?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i,
    )
    expect(sources).toHaveTextContent('not sent to the Chief of Staff planner')
    await user.click(screen.getByRole('button', { name: 'Delete this private source' }))
    await user.click(screen.getByRole('button', { name: 'Confirm deletion' }))
    await waitFor(() =>
      expect(
        screen.queryByText('Synthetic evidence only', { selector: 'pre' }),
      ).not.toBeInTheDocument(),
    )
    expect(
      requests.some((item) => item.method === 'DELETE' && item.url === `${path}/${sourceId}`),
    ).toBe(true)
  })

  it('shares only a highlighted private-source passage with one authorized project', async () => {
    const user = userEvent.setup({ delay: null })
    const sourceId = '90000000-0000-0000-0000-000000000007'
    const sourceText = 'Private intro. Share this exact claim. Private ending.'
    const selectedText = 'Share this exact claim'
    const startOffset = sourceText.indexOf(selectedText)
    const source = {
      id: sourceId,
      conversationId,
      fileName: 'synthetic-notes.txt',
      mediaType: 'text/plain',
      sha256: 'SYNTHETIC-DIGEST',
      extractedText: sourceText,
      textLength: sourceText.length,
      origin: 'upload',
      providerResourceId: null,
      createdAt: '2026-12-05T12:00:00Z',
    }
    const passagePath = `/api/workspaces/${ids.workspace}/projects/${firstProjectId}/source-passages`
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(ownerSession)
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json([conversation('question')])
      if (request.url === `/api/chief/conversations/${conversationId}`)
        return json(conversation('question'))
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === `/api/chief/conversations/${conversationId}/sources`)
        return json([source])
      if (request.url === `/api/chief/conversations/${conversationId}/sources/${sourceId}`)
        return json(source)
      if (request.url === '/api/today')
        return json({
          generatedAt: '2026-12-05T12:00:00Z',
          projects: [
            {
              ...project(firstProjectId, ids.workspace, 'Fundraising'),
              sourceConversationId: conversationId,
            },
            {
              ...project(secondProjectId, ids.workspace, 'Other conversation'),
              sourceConversationId: '90000000-0000-0000-0000-000000000099',
            },
          ],
        })
      if (request.url === passagePath && request.method === 'POST')
        return json({
          id: '90000000-0000-0000-0000-000000000088',
          workspaceId: ids.workspace,
          projectId: firstProjectId,
          conversationId,
          sourceId,
          text: selectedText,
          startOffset,
          length: selectedText.length,
          sourceSha256: source.sha256,
          createdAt: '2026-12-05T12:00:00Z',
          canOpenSource: true,
        })
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.selectOptions(await screen.findByLabelText('Resume a conversation'), conversationId)
    await user.click(screen.getByRole('button', { name: /02 Add context/ }))
    await user.click(screen.getByText('Websites and private documents'))
    await user.click(await screen.findByRole('button', { name: 'Review text' }))
    await user.click(screen.getByText('Share an exact passage with a project'))
    const selection = await screen.findByLabelText('Select text to share')
    expect(selection).toHaveValue(sourceText)
    const selectionInput = selection as HTMLTextAreaElement
    selectionInput.setSelectionRange(startOffset, startOffset + selectedText.length)
    fireEvent.select(selection)
    expect(await screen.findByText(selectedText)).toBeVisible()
    const projectChoice = screen.getByLabelText('Project that may use this passage')
    expect(projectChoice).not.toHaveTextContent('Other conversation')
    await user.selectOptions(projectChoice, `${ids.workspace}:${firstProjectId}`)
    await user.click(screen.getByRole('button', { name: 'Share selected passage' }))
    expect(
      await screen.findByText('The exact passage is now available in that project.'),
    ).toBeVisible()
    const posted = requests.find((item) => item.url === passagePath && item.method === 'POST')
    expect(posted?.body).toMatchObject({
      conversationId,
      sourceId,
      startOffset,
      length: selectedText.length,
      expectedSourceSha256: source.sha256,
    })
    expect(posted?.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/i)
  })

  it('lets a founder review spoken text before saving the first conversation', async () => {
    const user = userEvent.setup({ delay: null })
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json({ ...ownerSession, workspaces: [] })
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === '/api/chief/conversations' && request.method === 'GET') return json([])
      if (request.url === '/api/chief/dictation' && request.method === 'POST')
        return json({ text: 'Synthetic spoken founder goal' })
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    expect(
      await screen.findByRole('button', { name: /Speak instead of typing/ }, { timeout: 5000 }),
    ).toBeVisible()
    await user.click(await screen.findByText('Speak instead of typing'))
    await user.upload(
      screen.getByLabelText('Or choose a recorded audio file'),
      new File([new Uint8Array(16)], 'synthetic.wav', { type: 'audio/wav' }),
    )
    await user.click(
      screen.getByLabelText(
        'I consent to upload this audio to the configured Speech provider for transcription.',
      ),
    )
    await user.click(screen.getByRole('button', { name: 'Transcribe for review' }))

    expect(await screen.findByLabelText('Outcome or challenge')).toHaveValue(
      'Synthetic spoken founder goal',
    )
    const upload = requests.find((item) => item.url === '/api/chief/dictation')
    expect(upload?.body).toBeInstanceOf(FormData)
    expect((upload?.body as FormData).get('consentToProcessing')).toBe('true')
    expect(
      requests.some((item) => item.url === '/api/chief/conversations' && item.method === 'POST'),
    ).toBe(false)
  })

  it('lets a founder save the goal and add references before running the planner', async () => {
    const user = userEvent.setup({ delay: null })
    let saved = false
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json({ ...ownerSession, workspaces: [] })
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json(saved ? [conversation('consentRequired')] : [])
      if (request.url === `/api/chief/conversations/${conversationId}/sources`) return json([])
      if (request.url === '/api/chief/conversations' && request.method === 'POST') {
        saved = true
        return json(conversation('consentRequired'))
      }
      if (request.url === `/api/chief/conversations/${conversationId}/plan`)
        return json(conversation())
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.type(
      await screen.findByLabelText('Outcome or challenge', {}, { timeout: 5000 }),
      'I need capital and an operations site.',
    )
    expect(screen.getByRole('complementary', { name: 'Helpful references' })).toHaveTextContent(
      'Pitch deck or project brief',
    )
    await user.click(screen.getByRole('button', { name: 'Save goal and add a reference' }))
    expect(await screen.findByRole('heading', { name: 'Add context if it helps' })).toBeVisible()
    expect(requests.some((item) => item.url.endsWith('/plan'))).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Continue with Chief' }))
    expect(await screen.findByText(/planning did not finish/i)).toBeVisible()
    expect(requests.find((item) => item.method === 'POST')?.body).toMatchObject({
      aiProcessingConsent: false,
    })
    expect(requests.find((item) => item.method === 'POST')?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i,
    )
    await user.click(
      screen.getByLabelText(
        /I agree to send this conversation to the configured AI planning provider/,
      ),
    )
    await user.click(screen.getByRole('button', { name: 'Retry planning' }))
    expect(
      await screen.findByRole('heading', { name: 'Choose where each project belongs' }),
    ).toBeVisible()
    expect(screen.getByRole('button', { name: 'Create or join a workspace' })).toBeVisible()
    expect(requests.some((item) => item.url.includes('/executives'))).toBe(false)
  })

  it('corrects a plan, commits two workspace-scoped projects, and sees them again after sign-out', async () => {
    const user = userEvent.setup({ delay: null })
    let signedIn = true
    let saved = false
    let revised = false
    let committed = false
    const planningPassageId = '90000000-0000-0000-0000-000000000066'
    const withManifest = (current: ReturnType<typeof conversation>) => ({
      ...current,
      proposal: current.proposal && {
        ...current.proposal,
        inputManifest: { passageIds: [planningPassageId], availabilitySelectionIds: [] },
        candidates: current.proposal.candidates.map((candidate, index) =>
          index === 0
            ? {
                ...candidate,
                context: [
                  ...candidate.context,
                  {
                    text: 'Selected private investor context',
                    provenance: 'selectedSource',
                    userTurnNumber: null,
                    planningPassageId,
                  },
                ],
              }
            : candidate,
        ),
      },
    })
    const projects = [
      project(firstProjectId, ids.workspace, 'Fundraising'),
      project(secondProjectId, ids.otherWorkspace, 'Operations'),
    ]
    const session = {
      ...ownerSession,
      workspaces: [
        { ...workspace, roles: ['admin'] },
        { ...workspace, id: ids.otherWorkspace, name: 'Second venture', roles: ['admin'] },
      ],
    }
    const requests = mockApi((request) => {
      if (request.url === '/api/session') return json(signedIn ? session : anonymousSession)
      if (request.url === '/api/chief/google/connection')
        return json({ connected: false, grantedScopes: [], connectedAt: null })
      if (request.url === `/api/chief/conversations/${conversationId}/google/drive-selections`)
        return json([])
      if (request.url === '/api/auth/logout') {
        signedIn = false
        return json({ signedOut: true })
      }
      if (request.url === '/api/auth/demo') {
        signedIn = true
        return json(session.user)
      }
      if (request.url === '/api/chief/conversations' && request.method === 'GET')
        return json(
          saved
            ? [withManifest(conversation(committed ? 'committed' : 'proposed', revised ? 2 : 1))]
            : [],
        )
      if (request.url === `/api/chief/conversations/${conversationId}/sources`) return json([])
      if (request.url === '/api/chief/conversations' && request.method === 'POST') {
        saved = true
        return json(withManifest(conversation()))
      }
      if (request.url === `/api/chief/conversations/${conversationId}/proposal`) {
        revised = true
        return json({
          ...conversation('proposed', 2),
          proposal: {
            ...(request.body as { proposal: ReturnType<typeof proposal> }).proposal,
            revision: 2,
          },
        })
      }
      if (request.url === `/api/chief/conversations/${conversationId}/commit`) {
        committed = true
        return json({ conversationId, projects })
      }
      if (request.url === '/api/today')
        return json({ generatedAt: '2026-12-05T12:00:00Z', projects: committed ? projects : [] })
      if (request.url === `/api/workspaces/${ids.workspace}/executives`) return json([executive])
      if (request.url === `/api/chief/conversations/${conversationId}/planning-passages`)
        return json([
          {
            id: planningPassageId,
            conversationId,
            sourceId: '90000000-0000-0000-0000-000000000055',
            text: 'Selected private investor context',
            startOffset: 0,
            length: 33,
            sourceSha256: 'a'.repeat(64),
            selectedAt: '2026-12-05T12:00:00Z',
          },
        ])
      if (
        request.method === 'GET' &&
        (request.url.endsWith('/planning-passages') ||
          request.url.endsWith('/availability-selections'))
      )
        return json([])
      return unexpected(request)
    })
    render(<App />)
    await user.type(
      await screen.findByLabelText('Outcome or challenge'),
      'I need capital and an operations site.',
    )
    await user.click(
      screen.getByLabelText(
        /I agree to send this conversation to the configured AI planning provider/,
      ),
    )
    await user.click(screen.getByRole('button', { name: 'Start with Chief of Staff' }))
    expect(await screen.findByRole('button', { name: /03 Review & start/ })).toHaveTextContent(
      'Plan ready',
    )
    const planSummary = screen.getByRole('group', { name: 'First-day plan summary' })
    expect(planSummary).toHaveTextContent('Confirm the most urgent dependency')
    expect(screen.getByLabelText('First-day plan')).not.toBeVisible()
    await user.click(screen.getByText('Edit overall plan'))
    await user.clear(screen.getByLabelText('First-day plan'))
    await user.type(screen.getByLabelText('First-day plan'), 'Review funding priorities first.')
    expect(planSummary).toHaveTextContent('Review funding priorities first.')
    const firstSummary = (await screen.findByText('Fundraising', { selector: 'h3' })).closest(
      '.chief-candidate-summary',
    )
    expect(firstSummary).toBeVisible()
    expect(firstSummary).toHaveTextContent('Chief suggestion, not yet confirmed')
    expect(firstSummary).toHaveTextContent('You (founder)')
    expect(firstSummary).toHaveTextContent('45 minutes')
    expect(firstSummary).toHaveTextContent('Which investor group should we approach first?')
    expect(firstSummary).toHaveTextContent('Existing contacts / New contacts')
    await user.click(screen.getByText('Edit project 1 details'))
    await user.click((await screen.findAllByText('What the plan used'))[0]!)
    expect(screen.getByText('Selected private passage')).toBeVisible()
    expect(screen.getByText(`(passage ${planningPassageId})`)).toBeVisible()
    await user.clear(await screen.findByLabelText('Project 1 title'))
    await user.type(screen.getByLabelText('Project 1 title'), 'Investor outreach')
    await user.click(screen.getByText('Edit project 1 details'))
    expect(screen.getByText('Investor outreach', { selector: 'h3' })).toBeVisible()
    await user.click(screen.getByText('Edit project 1 details'))
    expect(screen.getByLabelText('Project 1 title')).toHaveValue('Investor outreach')
    await user.clear(screen.getByLabelText('Project 1 first-day plan'))
    await user.type(
      screen.getByLabelText('Project 1 first-day plan'),
      'Review only investor criteria.',
    )
    fireEvent.change(screen.getByLabelText('Project 1 due date'), {
      target: { value: '2026-12-12T10:00' },
    })
    await user.clear(screen.getByLabelText('Project 1 priority reason'))
    await user.type(
      screen.getByLabelText('Project 1 priority reason'),
      'Founder chose this before other work.',
    )
    await user.selectOptions(screen.getByLabelText('Project 1 first-action owner'), 'unassigned')
    expect(firstSummary).toHaveTextContent('Unassigned — assign before starting work')
    await user.clear(screen.getByLabelText('Project 1 decision question'))
    await user.type(
      screen.getByLabelText('Project 1 decision question'),
      'Which path should we approve?',
    )
    expect(screen.getByText('Due date basis: Confirmed by you')).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Save corrected plan' }))
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Save corrected plan' })).toBeDisabled(),
    )
    expect(requests.find((item) => item.url.endsWith('/proposal'))?.body).toMatchObject({
      proposal: {
        firstDayPlan: 'Review funding priorities first.',
        candidates: [
          {
            firstDayPlan: 'Review only investor criteria.',
            dueBasis: 'founderConfirmed',
            priorityReason: 'Founder chose this before other work.',
            firstActionOwner: 'unassigned',
            decision: { question: 'Which path should we approve?' },
          },
          { firstDayPlan: 'Review site criteria in the operations workspace.' },
        ],
      },
    })
    await user.selectOptions(
      screen.getByLabelText('Workspace for Investor outreach'),
      ids.workspace,
    )
    await user.selectOptions(screen.getByLabelText('Workspace for Operations'), ids.otherWorkspace)
    const commitButton = screen.getByRole('button', {
      name: 'Create projects and first assignments',
    })
    expect(commitButton).toBeDisabled()
    expect(screen.getAllByText(/Selected private investor context/).length).toBeGreaterThanOrEqual(
      2,
    )
    const firstAcknowledgement = screen.getByLabelText(
      /I acknowledge these selected private passages and availability windows may influence the plan for Investor outreach in Northstar Systems/,
    )
    const secondAcknowledgement = screen.getByLabelText(
      /I acknowledge these selected private passages and availability windows may influence the plan for Operations in Second venture/,
    )
    await user.click(firstAcknowledgement)
    expect(commitButton).toBeDisabled()
    await user.click(secondAcknowledgement)
    expect(commitButton).toBeEnabled()
    await user.selectOptions(
      screen.getByLabelText('Workspace for Investor outreach'),
      ids.otherWorkspace,
    )
    expect(commitButton).toBeDisabled()
    await user.selectOptions(
      screen.getByLabelText('Workspace for Investor outreach'),
      ids.workspace,
    )
    await user.click(
      screen.getByLabelText(
        /I acknowledge these selected private passages and availability windows may influence the plan for Investor outreach in Northstar Systems/,
      ),
    )
    await user.click(commitButton)
    const mission = await screen.findByRole('region', { name: 'Current mission' })
    expect(within(mission).getByText('2 projects created.')).toBeVisible()
    expect(within(mission).getByText('Plan committed')).toBeVisible()
    expect(screen.queryByText('Edit project 1 details')).not.toBeInTheDocument()
    expect(requests.find((item) => item.url.endsWith('/commit'))?.body).toMatchObject({
      proposalRevision: 2,
      projects: [
        {
          candidateId: firstCandidateId,
          workspaceId: ids.workspace,
          acknowledgedPlanningPassageIds: [planningPassageId],
        },
        {
          candidateId: secondCandidateId,
          workspaceId: ids.otherWorkspace,
          acknowledgedPlanningPassageIds: [planningPassageId],
        },
      ],
    })
    await user.click(screen.getByRole('button', { name: 'Open Today' }))
    expect(await screen.findByRole('heading', { name: 'Fundraising' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Operations' })).toBeVisible()
    await user.click(screen.getByRole('button', { name: 'Sign out' }))
    await user.selectOptions(await screen.findByLabelText('Local demo persona'), ids.owner)
    await user.click(screen.getByRole('button', { name: /Enter local workspace/ }))
    await user.click(screen.getByRole('button', { name: /Today Your priorities/ }))
    expect(await screen.findByRole('heading', { name: 'Fundraising' })).toBeVisible()
    await user.click(await screen.findByText('Communications', { selector: 'summary' }))
    await user.click(screen.getByRole('button', { name: /Overview Profile & positioning/ }))
    expect(await screen.findByLabelText('Active executive')).toHaveValue(ids.executive)
  }, 60_000)
})
