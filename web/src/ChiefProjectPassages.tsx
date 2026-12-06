import { useCallback, useState } from 'react'
import { api } from './api'
import { useRemote } from './hooks'
import { ErrorNotice, Loading } from './ui'

export function ChiefProjectPassages({
  workspaceId,
  projectId,
}: {
  workspaceId: string
  projectId: string
}) {
  const [open, setOpen] = useState(false)
  const load = useCallback(
    (signal: AbortSignal) =>
      open ? api.chiefProjectPassages(workspaceId, projectId, signal) : Promise.resolve([]),
    [workspaceId, projectId, open],
  )
  const { remote, reload } = useRemote(`chief-project-passages-${workspaceId}-${projectId}`, load)
  return (
    <details
      className="chief-project-passages"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>Selected reference passages</summary>
      {remote.status === 'loading' && <Loading label="Loading selected passages…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No private source passage has been shared with this project.</p>
      )}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <ul>
          {remote.data.map((passage) => (
            <li key={passage.id}>
              <blockquote>{passage.text}</blockquote>
              <p className="subtle">Selected from a private conversation source.</p>
            </li>
          ))}
        </ul>
      )}
    </details>
  )
}
