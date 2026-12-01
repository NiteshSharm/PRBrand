import { useCallback, useState } from 'react'
import { api, ApiError, type AccountDto, type PrivateAccessDto, type Scope } from './api'
import type { RefreshAccess } from './Access'
import { useRemote, useTask } from './hooks'
import { Empty, ErrorNotice, Loading, Notice, TaskFeedback } from './ui'

/** Mount only for the actual profile owner. The API independently enforces ownership. */
export function PrivateGrants({
  scope,
  refreshAccess,
}: {
  scope: Scope
  refreshAccess: RefreshAccess
}) {
  const load = useCallback(
    async (signal: AbortSignal) => {
      const [grants, candidates] = await Promise.all([
        api.privateAccess(scope, signal),
        api.privateAccessCandidates(scope, signal),
      ])
      return { grants, candidates }
    },
    [scope.workspaceId, scope.executiveId],
  )
  const { remote, reload } = useRemote(
    `${scope.workspaceId}:${scope.executiveId}:private-access`,
    load,
  )
  return (
    <section className="panel section-block" aria-labelledby="private-grants-heading">
      <div className="section-heading">
        <div>
          <p className="eyebrow">OWNER-ONLY PERMISSION</p>
          <h2 id="private-grants-heading">Private-reference access</h2>
        </div>
        <button type="button" className="button secondary" onClick={reload}>
          Reload private grants
        </button>
      </div>
      <Notice tone="warning">
        <strong>Private reference does not grant Editor or Approver.</strong>
        <p>
          This is separate permission to reference private knowledge internally. It does not
          transfer ownership or clear anything for public use. Public drafts still use only
          specifically cleared excerpts.
        </p>
      </Notice>
      {remote.status === 'loading' && (
        <Loading label="Loading owner-authorized private-access candidates…" />
      )}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <>
          {remote.data.candidates.length === 0 &&
            remote.data.grants.every((grant) => !grant.granted) && (
              <Empty title="No eligible private-reference candidates">
                Only active candidates returned by this profile’s owner-only endpoint can receive a
                new grant. No workspace member list or arbitrary account ID is substituted.
              </Empty>
            )}
          <ul className="private-grant-list">
            {remote.data.candidates.map((candidate) => (
              <GrantRow
                key={candidate.id}
                account={candidate}
                accountId={candidate.id}
                grant={remote.data.grants.find((item) => item.accountId === candidate.id)}
                scope={scope}
                refreshAccess={refreshAccess}
                reload={reload}
              />
            ))}
            {remote.data.grants
              .filter(
                (grant) =>
                  grant.granted &&
                  !remote.data.candidates.some((candidate) => candidate.id === grant.accountId),
              )
              .map((grant) => (
                <GrantRow
                  key={grant.accountId}
                  account={undefined}
                  accountId={grant.accountId}
                  grant={grant}
                  scope={scope}
                  refreshAccess={refreshAccess}
                  reload={reload}
                />
              ))}
          </ul>
        </>
      )}
    </section>
  )
}

function GrantRow({
  account,
  accountId,
  grant,
  scope,
  refreshAccess,
  reload,
}: {
  account: AccountDto | undefined
  accountId: string
  grant: PrivateAccessDto | undefined
  scope: Scope
  refreshAccess: RefreshAccess
  reload: () => void
}) {
  const task = useTask()
  const [confirm, setConfirm] = useState(false)
  const granted = grant?.granted === true
  const name = account?.name ?? 'No longer an eligible candidate'
  const stale = task.error instanceof ApiError && task.error.problem.code === 'staleVersion'
  function save() {
    void task.run(async () => {
      await api.setPrivateAccess(scope, {
        accountId,
        granted: !granted,
        expectedVersion: grant?.version ?? 0,
      })
      if (task.isActive()) await refreshAccess()
    })
  }
  return (
    <li className="private-grant-row">
      <div className="section-topline">
        <strong>{name}</strong>
        <span className={`badge ${granted ? 'badge-private' : ''}`}>
          {granted ? 'Private reference granted' : 'Not granted'}
        </span>
      </div>
      {account ? (
        <p className="meta">{account.email}</p>
      ) : (
        <p className="identifier">{accountId}</p>
      )}
      <p className="meta">
        Grant revision {grant?.version ?? 0}
        {!grant && ' · no grant record yet'}
      </p>
      <div className="actions">
        {!confirm ? (
          <button
            type="button"
            className={`button ${granted ? 'danger' : 'secondary'}`}
            disabled={task.busy}
            onClick={() => setConfirm(true)}
          >
            {granted ? 'Revoke' : 'Grant'} private reference for {name}
          </button>
        ) : (
          <fieldset className="confirmation">
            <legend>Confirm private-reference {granted ? 'revocation' : 'grant'}</legend>
            <p>
              {granted
                ? 'Remove this internal access. Approvals that relied on the permission may need fresh sign-off. Earlier external copies may still exist.'
                : `Allow ${name} to reference private knowledge internally? This does not grant editing, approval, or public clearance.`}
            </p>
            <div className="actions">
              <button
                type="button"
                className={`button ${granted ? 'danger' : 'primary'}`}
                disabled={task.busy || stale}
                onClick={save}
              >
                Confirm {granted ? 'revoke' : 'grant'} private reference
              </button>
              <button
                type="button"
                className="button secondary"
                disabled={task.busy}
                onClick={() => setConfirm(false)}
              >
                Cancel private-access change
              </button>
            </div>
          </fieldset>
        )}
      </div>
      <TaskFeedback {...task} />
      {task.error != null && (
        <button type="button" className="text-button" onClick={reload}>
          Reload current grant versions
        </button>
      )}
    </li>
  )
}
