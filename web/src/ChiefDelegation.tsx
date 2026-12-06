import { useCallback, useRef, useState } from 'react'
import { api, type ChiefProjectDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Field, Loading, TaskFeedback } from './ui'

export function ChiefDelegation({
  project,
  accountId,
  onUpdated,
}: {
  project: ChiefProjectDto
  accountId: string
  onUpdated: () => void
}) {
  const [open, setOpen] = useState(false)
  const [ownerId, setOwnerId] = useState('')
  const [title, setTitle] = useState('')
  const [outcome, setOutcome] = useState('')
  const [minutes, setMinutes] = useState(30)
  const key = useRef<string | null>(null)
  const task = useTask()
  const load = useCallback(
    (signal: AbortSignal) =>
      open
        ? api.chiefDelegationCandidates(project.workspaceId, project.id, signal)
        : Promise.resolve([]),
    [open, project.workspaceId, project.id],
  )
  const { remote, reload } = useRemote(`delegation-${project.workspaceId}-${project.id}`, load)
  const loadGrants = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefProjectGrants(project.workspaceId, project.id, signal) : Promise.resolve([]),
    [open, project.workspaceId, project.id],
  )
  const grants = useRemote(`project-grants-${project.workspaceId}-${project.id}`, loadGrants)
  return (
    <details className="stack" onToggle={(event) => setOpen(event.currentTarget.open)}>
      <summary>Delegate work to a teammate</summary>
      <p className="subtle">
        Choose an active member of this workspace. Delegating explicitly gives them read and execute
        access to this project. They must accept, submit a result, and wait for your review.
      </p>
      {remote.status === 'loading' && <Loading label="Loading eligible teammates…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <form
          className="stack"
          onSubmit={(event) => {
            event.preventDefault()
            const requestKey = key.current ?? crypto.randomUUID()
            key.current = requestKey
            void task.run(
              () =>
                api.delegateChiefAssignment(
                  project.workspaceId,
                  project.id,
                  {
                    expectedProjectVersion: project.version,
                    ownerAccountId: ownerId,
                    title: title.trim(),
                    expectedOutcome: outcome.trim(),
                    timeLimitMinutes: minutes,
                  },
                  requestKey,
                ),
              () => {
                key.current = null
                setTitle('')
                setOutcome('')
                grants.reload()
                onUpdated()
              },
            )
          }}
        >
          <Field label={`Teammate for ${project.title}`}>
            {(id) => (
              <select
                id={id}
                value={ownerId}
                required
                onChange={(event) => {
                  setOwnerId(event.target.value)
                  key.current = null
                }}
              >
                <option value="">Choose a teammate</option>
                {remote.data.map((candidate) => (
                  <option value={candidate.accountId} key={candidate.accountId}>
                    {candidate.name}
                  </option>
                ))}
              </select>
            )}
          </Field>
          <Field label="Assignment title">
            {(id) => (
              <input
                id={id}
                value={title}
                maxLength={200}
                required
                onChange={(event) => {
                  setTitle(event.target.value)
                  key.current = null
                }}
              />
            )}
          </Field>
          <Field label="Expected result for review">
            {(id) => (
              <textarea
                id={id}
                value={outcome}
                rows={2}
                maxLength={1000}
                required
                onChange={(event) => {
                  setOutcome(event.target.value)
                  key.current = null
                }}
              />
            )}
          </Field>
          <Field label="Time limit in minutes">
            {(id) => (
              <input
                id={id}
                type="number"
                min={1}
                max={1440}
                value={minutes}
                required
                onChange={(event) => {
                  setMinutes(Number(event.target.value))
                  key.current = null
                }}
              />
            )}
          </Field>
          <button type="submit" className="button secondary" disabled={task.busy}>
            Offer assignment and grant project access
          </button>
        </form>
      )}
      <h4>Project access</h4>
      {grants.remote.status === 'loading' && <Loading label="Loading project grants…" />}
      {grants.remote.status === 'error' && (
        <ErrorNotice error={grants.remote.error} retry={grants.reload} />
      )}
      {grants.remote.status === 'ready' && (
        <ul className="chief-source-list">
          {grants.remote.data.map((grant) => (
            <li key={grant.accountId}>
              {grant.name} · {grant.revoked ? 'revoked' : 'active'} ·{' '}
              {grant.canExecute ? 'can execute' : 'read only'}
              {!grant.revoked && grant.accountId !== accountId && (
                <button
                  type="button"
                  className="button secondary"
                  disabled={task.busy}
                  onClick={() =>
                    void task.run(
                      () =>
                        api.revokeChiefProjectGrant(
                          project.workspaceId,
                          project.id,
                          grant.accountId,
                          { expectedVersion: grant.version },
                        ),
                      () => {
                        grants.reload()
                        onUpdated()
                      },
                    )
                  }
                >
                  Revoke {grant.name}'s project access
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      <TaskFeedback {...task} />
    </details>
  )
}
