import { useCallback, useState, type FormEvent } from 'react'
import {
  api,
  ApiError,
  type CreatedInvitationDto,
  type ExecutiveDto,
  type InvitationDto,
  type MemberDto,
  type ScopedRoleGrantRequest,
  type WorkspaceDto,
} from './api'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import { Empty, ErrorNotice, Field, Loading, Notice, PageHeading, TaskFeedback } from './ui'

export type RefreshAccess = (preferredWorkspaceId?: string) => Promise<void>

// Form state only. Wire requests always use the generated scoped-grant contract.
type RoleChoices = Record<string, { editor: boolean; approver: boolean }>
function choicesOf(grants: readonly ScopedRoleGrantRequest[]): RoleChoices {
  return Object.fromEntries(
    grants.map((grant) => [
      grant.executiveId,
      { editor: grant.roles.includes('editor'), approver: grant.roles.includes('approver') },
    ]),
  )
}
function scopedRequests(choices: RoleChoices): ScopedRoleGrantRequest[] {
  return Object.entries(choices).flatMap(([executiveId, selected]) => {
    const roles: ScopedRoleGrantRequest['roles'] = []
    if (selected.editor) roles.push('editor')
    if (selected.approver) roles.push('approver')
    return roles.length ? [{ executiveId, roles }] : []
  })
}

export function AccessPage({
  workspace,
  executives,
  accountId,
  authorizationReady,
  executivesReady = true,
  revision,
  refreshAccess,
}: {
  workspace: WorkspaceDto | undefined
  executives: ExecutiveDto[]
  accountId: string
  authorizationReady: boolean
  executivesReady?: boolean
  revision: number
  refreshAccess: RefreshAccess
}) {
  // Deliberately page memory only. A scope/user change or dismissal destroys the token.
  const [revealed, setRevealed] = useState<CreatedInvitationDto | null>(null)
  return (
    <>
      <PageHeading number="06" title="The right people. The right access.">
        Create or join a workspace, then assign each profile deliberately. Administration,
        ownership, editorial roles, and private reference are separate permissions.
      </PageHeading>
      {!workspace && (
        <Empty title="No authorized workspaces">
          You are signed in. Create an organization and workspace below, or accept an invitation
          addressed to your verified sign-in email. Organization membership alone is not workspace
          access.
        </Empty>
      )}
      <div className="access-setup">
        <WorkspaceSetup
          revision={revision}
          disabled={!authorizationReady}
          refreshAccess={refreshAccess}
        />
        <AcceptInvitation disabled={!authorizationReady} refreshAccess={refreshAccess} />
      </div>
      {revealed && (
        <InvitationToken
          key={revealed.invitation.id}
          created={revealed}
          dismiss={() => setRevealed(null)}
        />
      )}
      {workspace &&
        authorizationReady &&
        executivesReady &&
        (workspace.roles.includes('admin') ? (
          <div className="stack section-block" key={`${workspace.id}:${revision}`}>
            <TeamPanel
              workspace={workspace}
              executives={executives}
              accountId={accountId}
              refreshAccess={refreshAccess}
            />
            <InvitationsPanel
              workspace={workspace}
              executives={executives}
              refreshAccess={refreshAccess}
              reveal={setRevealed}
              onRevoked={(id) =>
                setRevealed((current) => (current?.invitation.id === id ? null : current))
              }
            />
          </div>
        ) : (
          <Notice>
            <strong>Team administration requires a workspace Admin grant.</strong>
            <p>
              Your current roles come from the server. Ask an Admin to assign Editor or Approver for
              a specific profile. Only its actual owner can grant private reference in Library.
            </p>
          </Notice>
        ))}
      {workspace && authorizationReady && !executivesReady && (
        <Notice>
          Team role assignment waits for the server’s current executive metadata. No scope grid is
          inferred from workspace role summaries.
        </Notice>
      )}
    </>
  )
}

function WorkspaceSetup({
  revision,
  disabled,
  refreshAccess,
}: {
  revision: number
  disabled: boolean
  refreshAccess: RefreshAccess
}) {
  const load = useCallback((signal: AbortSignal) => api.organizations(signal), [])
  const organizations = useRemote(`organizations:${revision}`, load)
  const [organizationName, setOrganizationName] = useState('')
  const [organizationId, setOrganizationId] = useState('')
  const [workspaceName, setWorkspaceName] = useState('')
  const organizationTask = useTask()
  const workspaceTask = useTask()
  function createOrganization(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void organizationTask.run(async () => {
      const created = await api.createOrganization({ name: organizationName.trim() })
      if (!organizationTask.isActive()) return
      setOrganizationId(created.id)
      setOrganizationName('')
      organizations.reload()
      await refreshAccess()
    })
  }
  function createWorkspace(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void workspaceTask.run(async () => {
      const created = await api.createWorkspace({
        organizationId,
        name: workspaceName.trim(),
      })
      if (workspaceTask.isActive()) await refreshAccess(created.id)
    })
  }
  return (
    <section className="panel" aria-labelledby="workspace-setup-heading">
      <p className="eyebrow">ORGANIZATION & WORKSPACE</p>
      <h2 id="workspace-setup-heading">Make a place for the work.</h2>
      <p className="subtle">
        A new workspace starts with an Admin grant only. It does not grant private, editorial, or
        approval access to any executive.
      </p>
      <form className="stack" onSubmit={createOrganization} aria-label="Create organization">
        <fieldset className="unframed stack" disabled={disabled || organizationTask.busy}>
          <Field label="New organization name">
            {(id) => (
              <input
                id={id}
                value={organizationName}
                onChange={(event) => setOrganizationName(event.target.value)}
                required
                maxLength={200}
              />
            )}
          </Field>
          <button type="submit" className="button secondary">
            Create organization
          </button>
        </fieldset>
        <TaskFeedback {...organizationTask} />
      </form>
      <hr className="access-divider" />
      {organizations.remote.status === 'loading' && <Loading label="Loading your organizations…" />}
      {organizations.remote.status === 'error' && (
        <ErrorNotice error={organizations.remote.error} retry={organizations.reload} />
      )}
      {organizations.remote.status === 'ready' && (
        <form className="stack" onSubmit={createWorkspace} aria-label="Create workspace">
          <fieldset className="unframed stack" disabled={disabled || workspaceTask.busy}>
            <Field label="Organization for new workspace">
              {(id) => (
                <select
                  id={id}
                  value={organizationId}
                  onChange={(event) => setOrganizationId(event.target.value)}
                  required
                >
                  <option value="">Choose an authorized organization…</option>
                  {organizations.remote.status === 'ready' &&
                    organizations.remote.data.map((item) => (
                      <option key={item.id} value={item.id}>
                        {item.name}
                      </option>
                    ))}
                </select>
              )}
            </Field>
            <Field label="New workspace name">
              {(id) => (
                <input
                  id={id}
                  value={workspaceName}
                  onChange={(event) => setWorkspaceName(event.target.value)}
                  required
                  maxLength={200}
                />
              )}
            </Field>
            <button type="submit" className="button primary">
              Create workspace & switch
            </button>
          </fieldset>
          {organizations.remote.data.length === 0 && (
            <p className="subtle">
              Create an organization first, or accept a workspace invitation.
            </p>
          )}
          <TaskFeedback {...workspaceTask} />
        </form>
      )}
    </section>
  )
}

function AcceptInvitation({
  disabled,
  refreshAccess,
}: {
  disabled: boolean
  refreshAccess: RefreshAccess
}) {
  const [token, setToken] = useState('')
  const task = useTask()
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(async () => {
      const joined = await api.acceptInvitation({ token: token.trim() })
      if (!task.isActive()) return
      setToken('')
      await refreshAccess(joined.id)
    })
  }
  return (
    <section className="panel" aria-labelledby="accept-invitation-heading">
      <p className="eyebrow">ALREADY INVITED?</p>
      <h2 id="accept-invitation-heading">Join with a one-time token.</h2>
      <p className="subtle">
        Sign in as the invitation’s verified email recipient. Paste the token here, not into a URL.
        Tokens stay in page memory only; no email delivery service is connected.
      </p>
      <form className="stack" onSubmit={submit} aria-label="Accept invitation">
        <fieldset className="unframed stack" disabled={disabled || task.busy}>
          <Field label="Invitation token">
            {(id) => (
              <input
                id={id}
                type="password"
                autoComplete="off"
                spellCheck={false}
                value={token}
                onChange={(event) => setToken(event.target.value)}
                required
                maxLength={512}
              />
            )}
          </Field>
          <button type="submit" className="button primary">
            Accept invitation & switch
          </button>
        </fieldset>
        <TaskFeedback {...task} />
      </form>
    </section>
  )
}

function RoleGrid({
  executives,
  choices,
  onChange,
  member,
  disabled = false,
}: {
  executives: ExecutiveDto[]
  choices: RoleChoices
  onChange: (value: RoleChoices) => void
  member?: MemberDto
  disabled?: boolean
}) {
  return (
    <fieldset className="role-grid" disabled={disabled}>
      <legend>Profile-scoped editorial roles</legend>
      <p className="subtle">
        Each checkbox applies only to its row. No role is copied to another profile. Ownership
        cannot be transferred here; private reference is owner-managed in Library.
      </p>
      {executives.length === 0 ? (
        <p className="subtle">
          Create an executive profile from Overview before assigning editorial roles.
        </p>
      ) : (
        <div className="table-scroll" tabIndex={0} role="region" aria-label="Profile role grid">
          <table>
            <thead>
              <tr>
                <th scope="col">Executive</th>
                <th scope="col">Editor</th>
                <th scope="col">Approver</th>
                <th scope="col">Ownership / private reference</th>
              </tr>
            </thead>
            <tbody>
              {executives.map((profile) => {
                const owner = member?.account.id === profile.ownerAccountId
                const privateReference = member?.scopedGrants.some(
                  (grant) => grant.executiveId === profile.id && grant.privateReference,
                )
                return (
                  <tr key={profile.id}>
                    <th scope="row">
                      {profile.name}
                      <small>{profile.title}</small>
                    </th>
                    {(['editor', 'approver'] as const).map((role) => (
                      <td key={role}>
                        <label className="role-check">
                          <span className="sr-only">
                            {profile.name}: {role === 'editor' ? 'Editor' : 'Approver'}
                          </span>
                          <input
                            type="checkbox"
                            checked={choices[profile.id]?.[role] ?? false}
                            onChange={(event) =>
                              onChange({
                                ...choices,
                                [profile.id]: {
                                  editor: choices[profile.id]?.editor ?? false,
                                  approver: choices[profile.id]?.approver ?? false,
                                  [role]: event.target.checked,
                                },
                              })
                            }
                          />
                        </label>
                      </td>
                    ))}
                    <td>
                      {owner ? 'Owner (read-only)' : ''}
                      {owner && privateReference ? ' · ' : ''}
                      {privateReference ? 'Private reference (read-only)' : ''}
                      {!owner && !privateReference ? 'None' : ''}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </fieldset>
  )
}

function TeamPanel({
  workspace,
  executives,
  accountId,
  refreshAccess,
}: {
  workspace: WorkspaceDto
  executives: ExecutiveDto[]
  accountId: string
  refreshAccess: RefreshAccess
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.members(workspace.id, signal),
    [workspace.id],
  )
  const members = useRemote(`${workspace.id}:members`, load)
  const [selected, setSelected] = useState<MemberDto | null>(null)
  function reload() {
    setSelected(null)
    members.reload()
  }
  return (
    <section className="panel" aria-labelledby="team-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">{workspace.name} / CURRENT MEMBERS</p>
          <h2 id="team-heading">Workspace team</h2>
        </div>
        <button type="button" className="button secondary" onClick={reload}>
          Reload members
        </button>
      </div>
      <Notice>
        <strong>Admin is not an editorial or private-content grant.</strong>
        <p>
          Profile metadata is available for assignment, not private intake. Removing roles or
          deactivating a member can require fresh approval of affected drafts. Earlier external
          copies may still exist.
        </p>
      </Notice>
      {members.remote.status === 'loading' && (
        <Loading label="Loading current workspace members…" />
      )}
      {members.remote.status === 'error' && (
        <ErrorNotice error={members.remote.error} retry={reload} />
      )}
      {members.remote.status === 'ready' && (
        <>
          <div
            className="table-scroll"
            tabIndex={0}
            role="region"
            aria-label="Current workspace members"
          >
            <table className="team-table">
              <thead>
                <tr>
                  <th scope="col">Member</th>
                  <th scope="col">Status</th>
                  <th scope="col">Access</th>
                  <th scope="col">Manage</th>
                </tr>
              </thead>
              <tbody>
                {members.remote.data.map((member) => (
                  <tr key={member.account.id}>
                    <th scope="row">
                      {member.account.name}
                      {member.account.id === accountId && ' (you)'}
                      <small>{member.account.email}</small>
                    </th>
                    <td>
                      <span className={`badge ${member.active ? 'badge-green' : ''}`}>
                        {member.active ? 'Active' : 'Inactive'}
                      </span>
                    </td>
                    <td>
                      {member.roles.includes('admin') && <p>Workspace Admin</p>}
                      {member.scopedGrants.map((grant) => (
                        <p key={grant.executiveId}>
                          {executives.find((profile) => profile.id === grant.executiveId)?.name ??
                            'Assigned profile'}
                          {': '}
                          {grant.roles.join(' + ') || 'no editorial roles'}
                          {grant.privateReference && ' · private reference'}
                        </p>
                      ))}
                      {!member.roles.includes('admin') &&
                        member.scopedGrants.length === 0 &&
                        'No delegated roles'}
                    </td>
                    <td>
                      <button
                        type="button"
                        className="button secondary"
                        onClick={() => setSelected(member)}
                        aria-label={`Manage ${member.account.name}`}
                      >
                        Manage roles
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {selected && (
            <MemberEditor
              key={`${selected.account.id}:${selected.version}`}
              member={selected}
              workspaceId={workspace.id}
              executives={executives}
              refreshAccess={refreshAccess}
              discard={reload}
              close={() => setSelected(null)}
            />
          )}
        </>
      )}
    </section>
  )
}

function MemberEditor({
  member,
  workspaceId,
  executives,
  refreshAccess,
  discard,
  close,
}: {
  member: MemberDto
  workspaceId: string
  executives: ExecutiveDto[]
  refreshAccess: RefreshAccess
  discard: () => void
  close: () => void
}) {
  const [admin, setAdmin] = useState(member.roles.includes('admin'))
  const [choices, setChoices] = useState(() => choicesOf(member.scopedGrants))
  const [confirmActive, setConfirmActive] = useState(false)
  const task = useTask()
  const dirty =
    admin !== member.roles.includes('admin') ||
    JSON.stringify(scopedRequests(choices)) !==
      JSON.stringify(scopedRequests(choicesOf(member.scopedGrants)))
  useUnsavedWarning(dirty)
  const stale = task.error instanceof ApiError && task.error.problem.code === 'staleVersion'
  function save(active: boolean, originalRoles = false) {
    void task.run(async () => {
      await api.updateMember(workspaceId, member.account.id, {
        expectedVersion: member.version,
        roles: (originalRoles ? member.roles.includes('admin') : admin) ? ['admin'] : [],
        executiveIds: [],
        scopedGrants: scopedRequests(originalRoles ? choicesOf(member.scopedGrants) : choices),
        active,
      })
      if (task.isActive()) await refreshAccess()
    })
  }
  return (
    <form
      className="stack member-editor"
      aria-label={`Roles for ${member.account.name}`}
      onSubmit={(event) => {
        event.preventDefault()
        save(member.active)
      }}
    >
      <h3>Access for {member.account.name}</h3>
      <p className="subtle">
        Membership revision {member.version}. Role changes do not transfer profile ownership or
        change owner-granted private reference.
      </p>
      {!member.active && (
        <Notice tone="warning">
          This membership is inactive. Reactivate it first, then explicitly reassign any removed
          editorial or Admin roles. Private reference must be granted again by the profile owner.
        </Notice>
      )}
      <fieldset className="unframed stack" disabled={task.busy}>
        <label className="check-label">
          <input
            type="checkbox"
            checked={admin}
            disabled={!member.active}
            onChange={(event) => setAdmin(event.target.checked)}
          />
          Workspace Admin — manage membership, not private content
        </label>
        <RoleGrid
          executives={executives}
          choices={choices}
          onChange={setChoices}
          member={member}
          disabled={!member.active}
        />
        <div className="actions">
          <button
            type="submit"
            className="button primary"
            disabled={!dirty || !member.active || stale}
          >
            Save scoped roles
          </button>
          <button type="button" className="button secondary" onClick={close}>
            Close role editor
          </button>
          <button type="button" className="button danger" onClick={() => setConfirmActive(true)}>
            {member.active ? 'Deactivate member…' : 'Reactivate member…'}
          </button>
        </div>
        {confirmActive && (
          <fieldset className="confirmation">
            <legend>Confirm {member.active ? 'deactivation' : 'reactivation'}</legend>
            <p>
              {member.active
                ? 'This disables workspace access and removes delegated editorial, Admin, and private-reference grants, not ownership. Affected approvals may become invalid. The server will refuse removal of the last active Admin.'
                : 'This reactivates membership with only the currently saved roles shown. It does not restore removed roles or private reference; reassign those explicitly afterward.'}{' '}
              Unsaved role edits above will not be applied.
            </p>
            <div className="actions">
              <button
                type="button"
                className="button danger"
                disabled={stale}
                onClick={() => save(!member.active, true)}
              >
                Confirm {member.active ? 'deactivate' : 'reactivate'}
              </button>
              <button
                type="button"
                className="button secondary"
                onClick={() => setConfirmActive(false)}
              >
                Cancel status change
              </button>
            </div>
          </fieldset>
        )}
      </fieldset>
      <TaskFeedback {...task} />
      {task.error != null && (
        <button type="button" className="text-button" onClick={discard}>
          Reload members and discard unsaved role changes
        </button>
      )}
    </form>
  )
}

function InvitationsPanel({
  workspace,
  executives,
  refreshAccess,
  reveal,
  onRevoked,
}: {
  workspace: WorkspaceDto
  executives: ExecutiveDto[]
  refreshAccess: RefreshAccess
  reveal: (created: CreatedInvitationDto) => void
  onRevoked: (id: string) => void
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.invitations(workspace.id, signal),
    [workspace.id],
  )
  const invitations = useRemote(`${workspace.id}:invitations`, load)
  const [email, setEmail] = useState('')
  const [admin, setAdmin] = useState(false)
  const [choices, setChoices] = useState<RoleChoices>({})
  const [hours, setHours] = useState('24')
  const task = useTask()
  function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(async () => {
      const scopedGrants = scopedRequests(choices)
      if (!admin && scopedGrants.length === 0)
        throw new Error(
          'Choose a workspace Admin grant or at least one profile-scoped editorial role.',
        )
      const created = await api.createInvitation(workspace.id, {
        email: email.trim(),
        roles: admin ? ['admin'] : [],
        executiveIds: [],
        scopedGrants,
        // The server checks its arrival time, so exactly client-now + 1h
        // would already be too soon when received. Label the allowance honestly.
        expiresAt: new Date(
          Date.now() + Number(hours) * 3_600_000 + (hours === '1' ? 60_000 : 0),
        ).toISOString(),
      })
      if (!task.isActive()) return
      reveal(created)
      await refreshAccess()
    })
  }
  return (
    <section className="panel" aria-labelledby="invitations-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">VERIFIED RECIPIENTS ONLY</p>
          <h2 id="invitations-heading">Invitations</h2>
        </div>
        <button type="button" className="button secondary" onClick={invitations.reload}>
          Reload invitations
        </button>
      </div>
      <p className="subtle">
        A token is shown only once. Share it deliberately with the verified recipient through an
        appropriate private channel. There is no email service, ownership invitation, or private
        library grant here.
      </p>
      <form className="stack" onSubmit={create} aria-label="Create invitation">
        <fieldset className="unframed stack" disabled={task.busy}>
          <div className="form-grid">
            <Field label="Verified recipient email">
              {(id) => (
                <input
                  id={id}
                  type="email"
                  autoComplete="off"
                  value={email}
                  onChange={(event) => setEmail(event.target.value)}
                  required
                  maxLength={254}
                />
              )}
            </Field>
            <Field label="Invitation expires in">
              {(id) => (
                <select id={id} value={hours} onChange={(event) => setHours(event.target.value)}>
                  <option value="1">1 hour + 1 minute delivery allowance</option>
                  <option value="24">24 hours</option>
                  <option value="72">3 days</option>
                  <option value="168">7 days</option>
                </select>
              )}
            </Field>
          </div>
          <label className="check-label">
            <input
              type="checkbox"
              checked={admin}
              onChange={(event) => setAdmin(event.target.checked)}
            />
            Invite as workspace Admin (no implicit editorial or private rights)
          </label>
          <RoleGrid executives={executives} choices={choices} onChange={setChoices} />
          <button type="submit" className="button primary">
            Create one-time invitation
          </button>
        </fieldset>
        <TaskFeedback {...task} />
      </form>
      <hr className="access-divider" />
      {invitations.remote.status === 'loading' && <Loading label="Loading invitation statuses…" />}
      {invitations.remote.status === 'error' && (
        <ErrorNotice error={invitations.remote.error} retry={invitations.reload} />
      )}
      {invitations.remote.status === 'ready' &&
        (invitations.remote.data.length === 0 ? (
          <Empty title="No invitations yet">
            Only accepted, unexpired, unrevoked invitations can grant the roles assigned above.
          </Empty>
        ) : (
          <ul className="invitation-list">
            {invitations.remote.data.map((invitation) => (
              <InvitationRow
                key={`${invitation.id}:${invitation.version}`}
                invitation={invitation}
                workspaceId={workspace.id}
                executives={executives}
                reload={invitations.reload}
                onRevoked={onRevoked}
              />
            ))}
          </ul>
        ))}
    </section>
  )
}

function InvitationRow({
  invitation,
  workspaceId,
  executives,
  reload,
  onRevoked,
}: {
  invitation: InvitationDto
  workspaceId: string
  executives: ExecutiveDto[]
  reload: () => void
  onRevoked: (id: string) => void
}) {
  const task = useTask()
  const [confirm, setConfirm] = useState(false)
  const stale = task.error instanceof ApiError && task.error.problem.code === 'staleVersion'
  return (
    <li className="invitation-row">
      <div className="section-topline">
        <strong>{invitation.email}</strong>
        <span className="badge">{invitation.status}</span>
      </div>
      <p className="meta">
        Expires{' '}
        <time dateTime={invitation.expiresAt}>{new Date(invitation.expiresAt).toUTCString()}</time>{' '}
        · revision {invitation.version}
      </p>
      {invitation.roles.includes('admin') && <p>Workspace Admin</p>}
      {invitation.scopedGrants.map((grant) => (
        <p key={grant.executiveId}>
          {executives.find((profile) => profile.id === grant.executiveId)?.name ??
            'Assigned profile'}
          : {grant.roles.join(' + ')}
        </p>
      ))}
      {invitation.status === 'pending' && (
        <div className="actions">
          {!confirm ? (
            <button type="button" className="button danger" onClick={() => setConfirm(true)}>
              Revoke invitation for {invitation.email}
            </button>
          ) : (
            <>
              <span>Revoke this unused token?</span>
              <button
                type="button"
                className="button danger"
                disabled={task.busy || stale}
                onClick={() =>
                  void task.run(
                    async () => {
                      await api.revokeInvitation(workspaceId, invitation.id, {
                        expectedVersion: invitation.version,
                      })
                    },
                    () => {
                      onRevoked(invitation.id)
                      reload()
                    },
                  )
                }
              >
                Confirm revoke invitation
              </button>
              <button
                type="button"
                className="button secondary"
                disabled={task.busy}
                onClick={() => setConfirm(false)}
              >
                Keep invitation
              </button>
            </>
          )}
        </div>
      )}
      <TaskFeedback {...task} />
    </li>
  )
}

function InvitationToken({
  created,
  dismiss,
}: {
  created: CreatedInvitationDto
  dismiss: () => void
}) {
  const copy = useTask()
  return (
    <section
      className="panel token-reveal section-block"
      aria-labelledby="invitation-token-heading"
    >
      <h2 id="invitation-token-heading">Save this one-time invitation token.</h2>
      <Notice tone="warning">
        <strong>Server-created for {created.invitation.email}.</strong>
        <p>
          It cannot be retrieved again. Do not put it in a URL, logs, or browser storage. Leaving
          this workspace or dismissing it clears this reveal.
        </p>
      </Notice>
      <Field label="One-time invitation token">
        {(id) => (
          <input id={id} value={created.token} readOnly autoComplete="off" spellCheck={false} />
        )}
      </Field>
      <div className="actions">
        <button
          type="button"
          className="button primary"
          disabled={copy.busy}
          onClick={() =>
            void copy.run(
              async () => {
                if (!navigator.clipboard?.writeText)
                  throw new Error(
                    'Clipboard access is unavailable. Select and copy the token manually.',
                  )
                await navigator.clipboard.writeText(created.token)
              },
              () => copy.setMessage('Invitation token copied by your request.'),
            )
          }
        >
          Copy invitation token
        </button>
        <button type="button" className="button secondary" onClick={dismiss}>
          Hide token permanently
        </button>
      </div>
      <TaskFeedback {...copy} />
    </section>
  )
}
