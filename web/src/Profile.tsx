import { useCallback, useState, type FormEvent } from 'react'
import {
  api,
  type AccountDto,
  type ExecutiveDto,
  type MemberDto,
  type Scope,
  type UpdateExecutiveRequest,
} from './api'
import type { EditorialPage } from './App'
import { useRemote, useTask, useUnsavedWarning } from './hooks'
import { Empty, ErrorNotice, Field, Loading, Notice, PageHeading, TaskFeedback } from './ui'

type ProfileValues = Omit<UpdateExecutiveRequest, 'expectedVersion'>
const blank: ProfileValues = {
  name: '',
  title: '',
  audience: '',
  positioning: '',
  sensitiveTopics: '',
  examples: '',
}
function valuesOf(profile: ExecutiveDto | undefined): ProfileValues {
  return profile
    ? {
        name: profile.name,
        title: profile.title,
        audience: profile.audience,
        positioning: profile.positioning,
        sensitiveTopics: profile.sensitiveTopics,
        examples: profile.examples,
      }
    : blank
}

export function ProfileOverview({
  executive,
  scope,
  onSaved,
  navigate,
}: {
  executive: ExecutiveDto
  scope: Scope
  onSaved: (profile: ExecutiveDto) => void
  navigate: (page: EditorialPage) => void
}) {
  return (
    <>
      <PageHeading number="01" title="Start with a point of view.">
        Good communications begin before the first draft. Get clear on the voice, the audience, and
        the boundaries.
      </PageHeading>
      {executive.capabilities.manageKnowledge &&
        !executive.capabilities.draft &&
        !executive.capabilities.approve && (
          <Notice tone="warning">
            <strong>Editorial roles need an explicit assignment.</strong>
            <p>
              You can manage your private profile and knowledge, but this executive has no Editor or
              Approver grant for your account. Profile creation does not supply those grants. Ask a
              workspace Admin to open Workspace & team and assign Editor and Approver explicitly for
              this profile.
            </p>
          </Notice>
        )}
      <div className="overview-layout">
        <section className="panel profile-panel" aria-labelledby="profile-heading">
          <div className="section-topline">
            <span className="eyebrow">THE EXECUTIVE BRIEF</span>
            <span className="badge">
              {executive.capabilities.manageKnowledge ? 'Owner-managed' : 'Authorized profile'}
            </span>
          </div>
          <h2 id="profile-heading">{executive.name}</h2>
          <p className="subtle">{executive.title}</p>
          {executive.capabilities.manageKnowledge ? (
            <ProfileForm executive={executive} workspaceId={scope.workspaceId} onSaved={onSaved} />
          ) : executive.capabilities.readPrivate ? (
            <dl className="profile-readonly">
              <dt>Audience</dt>
              <dd>{executive.audience || 'Not yet specified'}</dd>
              <dt>Positioning</dt>
              <dd>{executive.positioning || 'Not yet specified'}</dd>
              <dt>Voice examples</dt>
              <dd>{executive.examples || 'Not yet specified'}</dd>
              <dt>Sensitive topics & boundaries</dt>
              <dd>{executive.sensitiveTopics || 'Not yet specified'}</dd>
            </dl>
          ) : (
            <Notice>
              <strong>Private intake hidden for this role</strong>
              <p>
                Audience, positioning, voice examples, and boundaries are private intake, not public
                evidence. Hidden values do not mean the owner has not entered them.
              </p>
            </Notice>
          )}
        </section>
        <aside className="journey-aside">
          <div className="editorial-note">
            <p className="eyebrow">A THOUGHTFUL WORKFLOW</p>
            <h2>
              From private thought
              <br />
              to public confidence.
            </h2>
            <ol className="journey-list">
              <li>
                <span>01</span>
                <div>
                  <strong>Find the authentic insight</strong>
                  <p>Capture privately. Clear only a precise, reviewed excerpt.</p>
                  {executive.capabilities.manageKnowledge && (
                    <button className="text-button" onClick={() => navigate('capture')}>
                      Start private capture →
                    </button>
                  )}
                  <button className="text-button" onClick={() => navigate('library')}>
                    Open library →
                  </button>
                </div>
              </li>
              <li>
                <span>02</span>
                <div>
                  <strong>Add the outside perspective</strong>
                  <p>A source passage, attribution, and date—not just a link.</p>
                  <button className="text-button" onClick={() => navigate('signals')}>
                    Review signals →
                  </button>
                </div>
              </li>
              <li>
                <span>03</span>
                <div>
                  <strong>Make every claim accountable</strong>
                  <p>Write, check the evidence, and approve the exact version.</p>
                  <button className="text-button" onClick={() => navigate('editor')}>
                    Go to the writing desk →
                  </button>
                </div>
              </li>
            </ol>
          </div>
          <Notice>
            <strong>Capture privately. Resume saved work.</strong>
            <p>
              Capture offers a guided text interview, consented browser recording, audio upload, and
              an equivalent written-insight path. Saved answers and uploads resume from the
              authorized server. Unsaved text and audio stay only in page memory. Provider status is
              reported explicitly; deterministic fixtures do not verify live Azure Speech.
            </p>
          </Notice>
        </aside>
      </div>
    </>
  )
}

export function ProfileCreation({
  workspaceId,
  onSaved,
}: {
  workspaceId: string
  onSaved: (profile: ExecutiveDto) => void | Promise<void>
}) {
  const load = useCallback((signal: AbortSignal) => api.members(workspaceId, signal), [workspaceId])
  const { remote, reload } = useRemote(`${workspaceId}:profile-owners`, load)
  const activeOwners =
    remote.status === 'ready'
      ? remote.data.filter((member: MemberDto) => member.active).map((member) => member.account)
      : []
  return (
    <section className="panel" aria-labelledby="create-profile-heading">
      <h1 id="create-profile-heading">Create an executive profile</h1>
      <p className="subtle">
        Choose the actual owner from active members of this workspace. Ownership cannot be
        transferred in this interface.
      </p>
      <Notice tone="warning">
        <strong>Creation does not grant editorial or approval access.</strong>
        <p>
          The owner receives Executive rights only. After creating the profile, open Workspace &
          team and explicitly assign Editor and Approver for this profile to the appropriate
          members, including the owner if needed.
        </p>
      </Notice>
      {remote.status === 'loading' && (
        <Loading label="Loading active workspace members for ownership…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' &&
        (activeOwners.length ? (
          <ProfileForm workspaceId={workspaceId} owners={activeOwners} onSaved={onSaved} />
        ) : (
          <Empty title="No active owner candidates">
            Reload members or ask another active Admin to restore membership before creating a
            profile.
          </Empty>
        ))}
    </section>
  )
}

export function ProfileForm({
  executive,
  workspaceId,
  owners = [],
  onSaved,
}: {
  executive?: ExecutiveDto
  workspaceId: string
  owners?: AccountDto[]
  onSaved: (profile: ExecutiveDto) => void | Promise<void>
}) {
  const [values, setValues] = useState<ProfileValues>(() => valuesOf(executive))
  const [ownerId, setOwnerId] = useState('')
  const task = useTask()
  const dirty = JSON.stringify(values) !== JSON.stringify(valuesOf(executive)) || !!ownerId
  useUnsavedWarning(dirty)
  function change(field: keyof ProfileValues, value: string) {
    setValues((current) => ({ ...current, [field]: value }))
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void task.run(
      async () => {
        let profile: ExecutiveDto
        if (executive) {
          profile = await api.updateExecutive(
            { workspaceId, executiveId: executive.id },
            { ...values, expectedVersion: executive.version },
          )
        } else {
          if (!owners.some((owner) => owner.id === ownerId))
            throw new Error('Choose an active workspace member as the profile owner.')
          profile = await api.createExecutive(workspaceId, { ...values, ownerAccountId: ownerId })
        }
        if (task.isActive()) await onSaved(profile)
        return profile
      },
      () => {
        task.setMessage('Profile saved to the server. Private intake is not public clearance.')
      },
    )
  }
  return (
    <form
      className="stack guided-form"
      onSubmit={submit}
      aria-label={executive ? 'Executive profile' : 'Create executive profile'}
    >
      {!executive && (
        <Field
          label="Profile owner"
          hint="Only active members returned by this workspace’s authorized members endpoint are offered."
        >
          {(id) => (
            <select
              id={id}
              value={ownerId}
              onChange={(event) => setOwnerId(event.target.value)}
              required
              disabled={task.busy}
            >
              <option value="">Choose the actual owner…</option>
              {owners.map((owner) => (
                <option key={owner.id} value={owner.id}>
                  {owner.name} · {owner.email}
                </option>
              ))}
            </select>
          )}
        </Field>
      )}
      <div className="form-grid">
        <Field label="Executive name">
          {(id) => (
            <input
              id={id}
              value={values.name}
              onChange={(event) => change('name', event.target.value)}
              required
              autoComplete="off"
              maxLength={200}
            />
          )}
        </Field>
        <Field label="Title / role">
          {(id) => (
            <input
              id={id}
              value={values.title}
              onChange={(event) => change('title', event.target.value)}
              required
              maxLength={200}
            />
          )}
        </Field>
      </div>
      <div className="guided-step">
        <span>01</span>
        <h3>Who needs to hear from you?</h3>
      </div>
      <Field
        label="Primary audience"
        hint="Be specific about the people and decisions you want to influence."
      >
        {(id) => (
          <textarea
            id={id}
            rows={2}
            value={values.audience}
            onChange={(event) => change('audience', event.target.value)}
            required
          />
        )}
      </Field>
      <div className="guided-step">
        <span>02</span>
        <h3>What is your distinctive perspective?</h3>
      </div>
      <Field label="Positioning & point of view">
        {(id) => (
          <textarea
            id={id}
            rows={3}
            value={values.positioning}
            onChange={(event) => change('positioning', event.target.value)}
            required
          />
        )}
      </Field>
      <Field
        label="Voice examples"
        hint="Private intake. Examples are not automatically cleared or added to a public draft."
      >
        {(id) => (
          <textarea
            id={id}
            rows={3}
            value={values.examples}
            onChange={(event) => change('examples', event.target.value)}
          />
        )}
      </Field>
      <div className="guided-step">
        <span>03</span>
        <h3>Where should we take extra care?</h3>
      </div>
      <Field
        label="Sensitive topics & boundaries"
        hint="Private profile guidance, not public evidence."
      >
        {(id) => (
          <textarea
            id={id}
            rows={2}
            value={values.sensitiveTopics}
            onChange={(event) => change('sensitiveTopics', event.target.value)}
          />
        )}
      </Field>
      <div className="form-footer">
        <span className="subtle">
          {executive ? `Profile revision ${executive.version}` : 'New private intake'} · Save before
          switching scopes
        </span>
        <button
          type="submit"
          className="button primary"
          disabled={task.busy || (!!executive && !dirty)}
        >
          {task.busy ? 'Saving…' : executive ? 'Save profile' : 'Create profile'}
        </button>
      </div>
      <TaskFeedback {...task} />
    </form>
  )
}
