import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import {
  api,
  type AccountDto,
  type ExecutiveDto,
  type ProviderDto,
  type SessionDto,
  type WorkspaceDto,
} from './api'
import { AccessPage, type RefreshAccess } from './Access'
import { CapturePage } from './Capture'
import { useRemote, useTask, type Remote } from './hooks'
import { DraftDesk } from './DraftDesk'
import { LibraryPage } from './Library'
import { ProfileCreation, ProfileOverview } from './Profile'
import { PrivateGrants } from './PrivateGrants'
import { SignalsPage } from './Signals'
import { IntelligencePage, type OpportunityBrief } from './Intelligence'
import { OperationsPage } from './Operations'
import { ChiefPage, ProjectsPage, TodayPage } from './Chief'
import { Empty, ErrorNotice, Loading, Notice, Providers } from './ui'

export type EditorialPage =
  | 'overview'
  | 'capture'
  | 'library'
  | 'signals'
  | 'intelligence'
  | 'editor'
  | 'review'
  | 'operations'
  | 'access'
export type AppPage = EditorialPage | 'chief' | 'today' | 'projects'
const primarySections: { id: AppPage; label: string; detail: string }[] = [
  { id: 'chief', label: 'Chief of Staff', detail: 'Start with an outcome' },
  { id: 'today', label: 'Today', detail: 'Your priorities & decisions' },
  { id: 'projects', label: 'Projects', detail: 'Work across your teams' },
]
const sections: { id: EditorialPage; label: string; detail: string }[] = [
  { id: 'overview', label: 'Overview', detail: 'Profile & positioning' },
  { id: 'capture', label: 'Capture', detail: 'Interview, voice & text' },
  { id: 'library', label: 'Library', detail: 'Private to cleared' },
  { id: 'signals', label: 'Signals', detail: 'Industry evidence' },
  { id: 'intelligence', label: 'Intelligence', detail: 'Monitoring & angles' },
  { id: 'editor', label: 'Editor', detail: 'The writing desk' },
  { id: 'review', label: 'Review', detail: 'Checks & sign-off' },
  { id: 'operations', label: 'Queue & scorecard', detail: 'Work & measurement' },
  { id: 'access', label: 'Workspace & team', detail: 'People & permissions' },
]

export function App() {
  const [session, setSession] = useState<Remote<SessionDto>>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const pendingSession = useRef<Promise<SessionDto> | null>(null)
  useEffect(() => {
    let active = true
    setSession({ status: 'loading' })
    // StrictMode runs this effect twice in development. Share the in-flight
    // request so two antiforgery responses cannot race cookie against token.
    const request = pendingSession.current ?? api.session()
    pendingSession.current = request
    void request.then(
      (data) => {
        if (pendingSession.current === request) pendingSession.current = null
        if (active) setSession({ status: 'ready', data })
      },
      (error) => {
        if (pendingSession.current === request) pendingSession.current = null
        if (active) setSession({ status: 'error', error })
      },
    )
    return () => {
      active = false
    }
  }, [attempt])

  async function authenticate(action: () => Promise<SessionDto>) {
    // Unmount private workspace content while authentication/session refresh is uncertain.
    setSession({ status: 'loading' })
    try {
      setSession({ status: 'ready', data: await action() })
    } catch (error) {
      setSession({ status: 'error', error })
    }
  }

  if (session.status === 'loading')
    return (
      <div className="session-screen">
        <Brand />
        <Loading label="Establishing a secure session…" />
      </div>
    )
  if (session.status === 'error')
    return (
      <div className="session-screen">
        <Brand />
        <h1>The workspace is not available yet.</h1>
        <ErrorNotice error={session.error} retry={() => setAttempt((value) => value + 1)} />
      </div>
    )
  return (
    <>
      <a className="skip-link" href="#main-content">
        Skip to content
      </a>
      {!session.data.authenticated || !session.data.user ? (
        <SignIn session={session.data} onLogin={(id) => void authenticate(() => api.login(id))} />
      ) : (
        <WorkspaceShell
          key={session.data.user.id}
          session={session.data}
          user={session.data.user}
          onLogout={() => void authenticate(() => api.logout())}
          onSessionChanged={(data) => setSession({ status: 'ready', data })}
        />
      )}
    </>
  )
}

function Brand() {
  return (
    <div className="brand" aria-label="Erio founder workspace">
      <span className="brand-mark" aria-hidden="true">
        e.
      </span>
      <span>
        erio<span className="brand-caption">FOUNDER AI TEAM</span>
      </span>
    </div>
  )
}

function SignIn({ session, onLogin }: { session: SessionDto; onLogin: (id: string) => void }) {
  const [persona, setPersona] = useState('')
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (persona) onLogin(persona)
  }
  return (
    <main className="signin" id="main-content">
      <section className="signin-story">
        <Brand />
        <p className="eyebrow">ONE PLACE TO MOVE THE WORK FORWARD</p>
        <h1>
          Tell us what you are building.
          <br />
          <em>Get a team that can help.</em>
        </h1>
        <p>
          Describe an outcome to your Chief of Staff. Shape a plan, start projects, and return to
          one view of what needs your attention.
        </p>
        <ol className="signin-steps">
          <li>Describe your goal</li>
          <li>Correct the proposed plan</li>
          <li>Start work with your team</li>
          <li>See progress in Today</li>
        </ol>
        <p className="signin-footnote">
          Your existing Communications work remains available to authorized teammates.
        </p>
      </section>
      <section className="signin-panel" aria-labelledby="signin-heading">
        <p className="eyebrow">WELCOME TO YOUR TEAM WORKSPACE</p>
        <h2 id="signin-heading">What needs to move?</h2>
        {session.demoEnabled && (
          <>
            <Notice tone="warning">
              <strong>Synthetic local environment</strong>
              <p>
                Demo identities and local providers are for development, not production
                authentication. Use synthetic content only.
              </p>
            </Notice>
            <form onSubmit={submit} className="stack">
              <label htmlFor="persona">Local demo persona</label>
              <select
                id="persona"
                value={persona}
                onChange={(event) => setPersona(event.target.value)}
                required
              >
                <option value="">Choose your role…</option>
                {session.personas.map((item) => (
                  <option key={item.id} value={item.id}>
                    {item.label}
                  </option>
                ))}
              </select>
              <button type="submit" className="button primary">
                Enter local workspace <span aria-hidden="true">→</span>
              </button>
            </form>
          </>
        )}
        {session.oidcConfigured && (
          <a className="button secondary" href="/api/auth/login">
            Sign in with your organization
          </a>
        )}
        {!session.oidcConfigured && (
          <p className="subtle">
            Organization sign-in is not configured. Demo sign-in is never used as an OIDC fallback.
          </p>
        )}
        {!session.demoEnabled && !session.oidcConfigured && (
          <Empty title="Sign-in is not configured">
            Ask your administrator to configure organization sign-in. No demo bypass is available.
          </Empty>
        )}
        <p className="subtle">
          Have an invitation? Sign in as its verified email recipient, then open Workspace & team
          and paste the token. Never add invitation tokens to a URL.
        </p>
        <Providers providers={session.providers} />
      </section>
    </main>
  )
}

function WorkspaceShell({
  session: initialSession,
  user,
  onLogout,
  onSessionChanged,
}: {
  session: SessionDto
  user: AccountDto
  onLogout: () => void
  onSessionChanged: (session: SessionDto) => void
}) {
  const [session, setSession] = useState(initialSession)
  const [workspaceId, setWorkspaceId] = useState(session.workspaces[0]?.id ?? '')
  const [page, setPage] = useState<AppPage>('chief')
  const [communicationsOpen, setCommunicationsOpen] = useState(false)
  const [selectedProject, setSelectedProject] = useState<{
    workspaceId: string
    projectId: string
  } | null>(null)
  const [authorization, setAuthorization] = useState<Remote<null>>({ status: 'ready', data: null })
  const [revision, setRevision] = useState(0)
  const [refreshMessage, setRefreshMessage] = useState('')
  const refreshSequence = useRef(0)
  const refreshTask = useTask()
  const workspace = session.workspaces.find((item) => item.id === workspaceId)
  const mainRef = useRef<HTMLElement>(null)
  useEffect(
    () => () => {
      refreshSequence.current += 1
    },
    [],
  )
  const refreshAccess: RefreshAccess = async (preferredWorkspaceId) => {
    const sequence = ++refreshSequence.current
    // Hide/unmount private editorial state before the session or capabilities can be stale.
    setAuthorization({ status: 'loading' })
    setSelectedProject(null)
    setRevision((value) => value + 1)
    setRefreshMessage('')
    try {
      const current = await api.session()
      if (sequence !== refreshSequence.current) return
      if (!current.authenticated || current.user?.id !== user.id) {
        onSessionChanged(current)
        return
      }
      setSession(current)
      setWorkspaceId((selected) => {
        const preferred = preferredWorkspaceId ?? selected
        return current.workspaces.some((item) => item.id === preferred)
          ? preferred
          : (current.workspaces[0]?.id ?? '')
      })
      if (
        preferredWorkspaceId &&
        !current.workspaces.some((item) => item.id === preferredWorkspaceId)
      )
        throw new Error(
          'The operation returned, but the refreshed session did not authorize that workspace. No access has been assumed. Reload access before continuing.',
        )
      setAuthorization({ status: 'ready', data: null })
      setRefreshMessage(
        'Session refreshed from the server. Profile permissions are checked again before use.',
      )
    } catch (error) {
      if (sequence === refreshSequence.current) setAuthorization({ status: 'error', error })
      throw error
    }
  }
  function navigate(next: AppPage) {
    setSelectedProject(null)
    setCommunicationsOpen(sections.some((section) => section.id === next))
    setPage(next)
    window.setTimeout(() => mainRef.current?.focus(), 0)
  }
  function openProject(workspaceId: string, projectId: string) {
    setSelectedProject({ workspaceId, projectId })
    setCommunicationsOpen(false)
    if (session.workspaces.some((item) => item.id === workspaceId)) setWorkspaceId(workspaceId)
    setPage('projects')
    window.setTimeout(() => mainRef.current?.focus(), 0)
  }
  function selectProject(selection: { workspaceId: string; projectId: string } | null) {
    setSelectedProject(selection)
    if (selection && session.workspaces.some((item) => item.id === selection.workspaceId))
      setWorkspaceId(selection.workspaceId)
  }
  return (
    <div className="app-shell">
      <aside className="sidebar">
        <Brand />
        <div className="sidebar-label">YOUR TEAM</div>
        <nav aria-label="Workspace sections">
          <ul>
            {primarySections.map((section, index) => (
              <li key={section.id}>
                <button
                  type="button"
                  onClick={() => navigate(section.id)}
                  aria-current={page === section.id ? 'page' : undefined}
                >
                  <span className="nav-number" aria-hidden="true">
                    0{index + 1}
                  </span>
                  <span>
                    {section.label}
                    <small>{section.detail}</small>
                  </span>
                  <span className="nav-arrow" aria-hidden="true">
                    ↗
                  </span>
                </button>
              </li>
            ))}
          </ul>
          <details
            className="sidebar-communications"
            open={communicationsOpen}
            onToggle={(event) => setCommunicationsOpen(event.currentTarget.open)}
          >
            <summary className="sidebar-label communications-label">
              Communications
              <small>Profile, writing &amp; approval</small>
            </summary>
            <ul>
              {sections.map((section, index) => (
                <li key={section.id}>
                  <button
                    type="button"
                    onClick={() => navigate(section.id)}
                    disabled={!workspace && section.id !== 'access'}
                    aria-current={page === section.id ? 'page' : undefined}
                  >
                    <span className="nav-number" aria-hidden="true">
                      {String(index + 4).padStart(2, '0')}
                    </span>
                    <span>
                      {section.label}
                      <small>{section.detail}</small>
                    </span>
                    <span className="nav-arrow" aria-hidden="true">
                      ↗
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </details>
        </nav>
        <div className="sidebar-bottom">
          <span className="privacy-dot" aria-hidden="true" />
          <strong>Scoped to your work.</strong>
          <p>Projects and Communications follow your current access.</p>
          <span className="edition">FOUNDER WORKSPACE / 01</span>
        </div>
      </aside>
      <div className="shell-body">
        {session.demoEnabled && (
          <div className="environment-banner">
            <span className="status-dot" aria-hidden="true" /> SYNTHETIC LOCAL WORKSPACE{' '}
            <span>Use synthetic material only · not live provider verification</span>
          </div>
        )}
        <header className="topbar">
          <div className="workspace-picker">
            <label htmlFor="active-workspace">Active workspace</label>
            <select
              id="active-workspace"
              value={workspaceId}
              disabled={authorization.status !== 'ready'}
              onChange={(event) => {
                setWorkspaceId(event.target.value)
                setPage((current) => (current === 'access' ? 'access' : current))
                setRefreshMessage('')
              }}
            >
              {session.workspaces.length === 0 && <option value="">No authorized workspace</option>}
              {session.workspaces.map((item) => (
                <option value={item.id} key={item.id}>
                  {item.name}
                </option>
              ))}
            </select>
          </div>
          <div className="topbar-tools">
            <Providers providers={session.providers} />
            <div className="account">
              <span className="avatar" aria-hidden="true">
                {user.name.slice(0, 1)}
              </span>
              <span>
                {user.name}
                <button type="button" className="text-button" onClick={onLogout}>
                  Sign out
                </button>
              </span>
            </div>
          </div>
        </header>
        {authorization.status === 'loading' && (
          <div className="authorization-status">
            <Loading label="Refreshing the session and current permissions; private content is hidden…" />
          </div>
        )}
        {authorization.status === 'error' && (
          <div className="authorization-status">
            <ErrorNotice
              error={authorization.error}
              retry={() => void refreshTask.run(() => refreshAccess())}
            />
          </div>
        )}
        {refreshMessage && (
          <p className="access-refresh-message" role="status">
            {refreshMessage}
          </p>
        )}
        {(page === 'chief' || page === 'today' || page === 'projects') &&
          authorization.status === 'ready' && (
            <main id="main-content" className="main-content" tabIndex={-1} ref={mainRef}>
              {page === 'chief' && (
                <ChiefPage
                  workspaces={session.workspaces}
                  onProjectsCreated={() => navigate('today')}
                  onOpenProject={openProject}
                  onManageWorkspaces={() => navigate('access')}
                />
              )}
              {page === 'today' && (
                <TodayPage
                  workspaces={session.workspaces}
                  accountId={user.id}
                  onStart={() => navigate('chief')}
                  onOpenProject={openProject}
                />
              )}
              {page === 'projects' && (
                <ProjectsPage
                  workspaces={session.workspaces}
                  accountId={user.id}
                  selectedProject={selectedProject ?? undefined}
                  onSelectProject={selectProject}
                />
              )}
            </main>
          )}
        {page !== 'chief' && page !== 'today' && page !== 'projects' && workspace ? (
          <WorkspaceContent
            key={workspace.id}
            workspace={workspace}
            user={user}
            page={page}
            navigate={navigate}
            mainRef={mainRef}
            authorizationReady={authorization.status === 'ready'}
            revision={revision}
            refreshAccess={refreshAccess}
            requestRefresh={() => void refreshTask.run(() => refreshAccess())}
            providers={session.providers}
          />
        ) : page !== 'chief' && page !== 'today' && page !== 'projects' ? (
          <main id="main-content" className="main-content" tabIndex={-1} ref={mainRef}>
            <AccessPage
              workspace={undefined}
              executives={[]}
              accountId={user.id}
              authorizationReady={authorization.status === 'ready'}
              revision={revision}
              refreshAccess={refreshAccess}
            />
          </main>
        ) : null}
      </div>
    </div>
  )
}

function WorkspaceContent({
  workspace,
  user,
  page,
  navigate,
  mainRef,
  authorizationReady,
  revision,
  refreshAccess,
  requestRefresh,
  providers,
}: {
  workspace: WorkspaceDto
  user: AccountDto
  page: EditorialPage
  navigate: (page: EditorialPage) => void
  mainRef: React.RefObject<HTMLElement | null>
  authorizationReady: boolean
  revision: number
  refreshAccess: RefreshAccess
  requestRefresh: () => void
  providers: ProviderDto[]
}) {
  const load = useCallback(
    (signal: AbortSignal) =>
      authorizationReady ? api.executives(workspace.id, signal) : Promise.resolve([]),
    [workspace.id, authorizationReady],
  )
  const { remote, reload } = useRemote(`${workspace.id}:${revision}:${authorizationReady}`, load)
  const [selectedId, setSelectedId] = useState('')
  const [overrides, setOverrides] = useState<{
    revision: number
    profiles: Record<string, ExecutiveDto>
  }>({ revision, profiles: {} })
  useEffect(() => setOverrides({ revision, profiles: {} }), [revision])
  const [creating, setCreating] = useState(false)
  const profiles =
    authorizationReady && remote.status === 'ready'
      ? remote.data.map(
          (item) =>
            (overrides.revision === revision ? overrides.profiles[item.id] : undefined) ?? item,
        )
      : []
  const executive = profiles.find((item) => item.id === selectedId) ?? profiles[0]
  // Lead-confirmed v1 behavior: creation is Admin-only, and the owner receives
  // Executive rights only. This affordance never synthesizes editorial grants.
  const canCreateProfile = workspace.roles.includes('admin')
  return (
    <>
      <div className="executivebar">
        <div className="executive-context">
          <span className="eyebrow">WORKING WITH</span>
          {!authorizationReady || remote.status === 'loading' ? (
            <span>Loading authorized executives…</span>
          ) : (
            <select
              aria-label="Active executive"
              value={executive?.id ?? ''}
              disabled={profiles.length === 0}
              onChange={(event) => {
                setSelectedId(event.target.value)
                setCreating(false)
              }}
            >
              {profiles.length === 0 && <option value="">No assigned executive</option>}
              {profiles.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.name} · {item.title}
                </option>
              ))}
            </select>
          )}
        </div>
        <div className="scope-note">
          <span>{workspace.organizationName}</span>
          <small>{workspace.roles.join(' + ')} · server-authorized scope</small>
        </div>
        <button
          type="button"
          className="text-button refresh-access"
          disabled={!authorizationReady}
          onClick={requestRefresh}
        >
          Refresh access
        </button>
      </div>
      <main id="main-content" className="main-content" tabIndex={-1} ref={mainRef}>
        {authorizationReady && remote.status === 'loading' && (
          <Loading label="Loading your assigned executive profiles…" />
        )}
        {authorizationReady && remote.status === 'error' && (
          <ErrorNotice error={remote.error} retry={reload} />
        )}
        {page === 'access' && (
          <AccessPage
            workspace={workspace}
            executives={profiles}
            accountId={user.id}
            authorizationReady={authorizationReady}
            executivesReady={remote.status === 'ready'}
            revision={revision}
            refreshAccess={refreshAccess}
          />
        )}
        {page !== 'access' && authorizationReady && remote.status === 'ready' && (
          <>
            {canCreateProfile && (
              <div className="profile-create-toggle">
                <button
                  type="button"
                  className="text-button"
                  aria-expanded={creating}
                  onClick={() => setCreating((value) => !value)}
                >
                  {creating ? 'Cancel new profile' : '+ Create executive profile'}
                </button>
              </div>
            )}
            {creating && (
              <ProfileCreation
                workspaceId={workspace.id}
                onSaved={async (item) => {
                  setSelectedId(item.id)
                  setCreating(false)
                  navigate('overview')
                  await refreshAccess()
                }}
              />
            )}
            {!creating && executive && (
              <EditorialWorkspace
                key={`${executive.id}:${revision}`}
                executive={executive}
                workspace={workspace}
                page={page}
                navigate={navigate}
                user={user}
                refreshAccess={refreshAccess}
                providers={providers}
                onProfileUpdated={(item) =>
                  setOverrides((current) => ({
                    revision,
                    profiles: {
                      ...(current.revision === revision ? current.profiles : {}),
                      [item.id]: item,
                    },
                  }))
                }
              />
            )}
            {!creating && !executive && (
              <Empty title="No assigned executive profiles">
                Workspace administration does not grant private or editorial rights. Ask for an
                explicit executive assignment
                {canCreateProfile
                  ? ', or create a profile above, then assign profile-scoped Editor and Approver in Workspace & team.'
                  : '. Profile creation currently requires an Admin.'}
              </Empty>
            )}
          </>
        )}
      </main>
    </>
  )
}

function EditorialWorkspace({
  executive,
  workspace,
  page,
  navigate,
  onProfileUpdated,
  user,
  refreshAccess,
  providers,
}: {
  executive: ExecutiveDto
  workspace: WorkspaceDto
  page: EditorialPage
  navigate: (page: EditorialPage) => void
  onProfileUpdated: (item: ExecutiveDto) => void
  user: AccountDto
  refreshAccess: RefreshAccess
  providers: ProviderDto[]
}) {
  const [draftId, setDraftId] = useState<string | null>(null)
  const [brief, setBrief] = useState<OpportunityBrief | null>(null)
  const [suggestedSourceUrl, setSuggestedSourceUrl] = useState('')
  const scope = { workspaceId: workspace.id, executiveId: executive.id }
  function openDraft(id: string, target: 'editor' | 'review' = 'editor') {
    setDraftId(id)
    navigate(target)
  }
  return (
    <>
      <p className="scope-mobile">
        {workspace.name} <span aria-hidden="true">/</span> {executive.name}
      </p>
      {page === 'overview' && (
        <ProfileOverview
          executive={executive}
          scope={scope}
          onSaved={onProfileUpdated}
          navigate={navigate}
        />
      )}
      {page === 'library' && (
        <>
          <LibraryPage executive={executive} scope={scope} />
          {executive.ownerAccountId === user.id && (
            <PrivateGrants scope={scope} refreshAccess={refreshAccess} />
          )}
        </>
      )}
      {page === 'capture' && (
        <CapturePage
          executive={executive}
          scope={scope}
          providers={providers}
          navigate={navigate}
          onWebsiteReference={(url) => {
            setSuggestedSourceUrl(url)
            navigate('intelligence')
          }}
        />
      )}
      {page === 'signals' && <SignalsPage executive={executive} scope={scope} />}
      {page === 'intelligence' && (
        <IntelligencePage
          executive={executive}
          scope={scope}
          suggestedSourceUrl={suggestedSourceUrl}
          onBrief={(opportunity) => {
            setBrief(opportunity)
            setDraftId(null)
            navigate('editor')
          }}
        />
      )}
      {page === 'operations' && (
        <OperationsPage
          executive={executive}
          scope={scope}
          onDraft={(id) => openDraft(id, 'review')}
        />
      )}
      {(page === 'editor' || page === 'review') && (
        <DraftDesk
          key={`${page}:${brief?.id ?? 'manual'}`}
          executive={executive}
          scope={scope}
          view={page}
          draftId={draftId}
          onOpen={(id) => openDraft(id, page)}
          providers={providers}
          brief={brief}
        />
      )}
      <footer className="workspace-footer">
        <span>
          ERIO / {workspace.name} / {executive.name}
        </span>
        <span>Private until cleared. Unapproved until reviewed.</span>
      </footer>
    </>
  )
}
