import { useCallback, useRef, useState, type FormEvent } from 'react'
import { api } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, Notice, TaskFeedback } from './ui'

function fileIdFromInput(value: string) {
  const trimmed = value.trim()
  if (/^[A-Za-z0-9_-]{3,200}$/.test(trimmed)) return trimmed
  try {
    const url = new URL(trimmed)
    if (
      url.protocol !== 'https:' ||
      !['drive.google.com', 'docs.google.com'].includes(url.hostname)
    )
      return ''
    const match = url.pathname.match(/\/d\/([A-Za-z0-9_-]{3,200})(?:\/|$)/)
    const id = match?.[1] ?? url.searchParams.get('id') ?? ''
    return /^[A-Za-z0-9_-]{3,200}$/.test(id) ? id : ''
  } catch {
    return ''
  }
}

export function ChiefGoogleDrive({
  conversationId,
  onImported,
  onDisconnected,
}: {
  conversationId: string
  onImported: () => void
  onDisconnected: () => void
}) {
  const connectionLoad = useCallback((signal: AbortSignal) => api.chiefGoogleConnection(signal), [])
  const selectionsLoad = useCallback(
    (signal: AbortSignal) => api.chiefDriveSelections(conversationId, signal),
    [conversationId],
  )
  const connection = useRemote('chief-google-connection', connectionLoad)
  const selections = useRemote(`chief-google-selections-${conversationId}`, selectionsLoad)
  const connect = useTask()
  const disconnect = useTask()
  const select = useTask()
  const remove = useTask()
  const importFile = useTask()
  const importKeys = useRef(new Map<string, string>())
  const [fileInput, setFileInput] = useState('')
  const [fileError, setFileError] = useState('')
  const [importedName, setImportedName] = useState('')
  const [disconnectNotice, setDisconnectNotice] = useState('')

  function chooseFile(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const fileId = fileIdFromInput(fileInput)
    if (!fileId) {
      setFileError('Paste a Google Drive file link or its file ID.')
      return
    }
    setFileError('')
    void select.run(
      () => api.selectChiefDriveFile(conversationId, fileId),
      () => {
        setFileInput('')
        selections.reload()
      },
    )
  }

  return (
    <section className="section-block stack" aria-label="Google Drive connection">
      <h2>Selected Google Drive files</h2>
      <p className="subtle">
        Connect read-only Drive access, then choose individual files. Selecting a file saves its
        name and type; importing it creates a private extracted source for this conversation.
        Neither step sends its text to the planner or a project automatically.
      </p>
      {connection.remote.status === 'loading' && <Loading label="Checking Drive connection…" />}
      {connection.remote.status === 'error' && (
        <ErrorNotice error={connection.remote.error} retry={connection.reload} />
      )}
      {connection.remote.status === 'ready' && !connection.remote.data.connected && (
        <button
          type="button"
          className="button secondary"
          disabled={connect.busy}
          onClick={() =>
            void connect.run(
              () => api.connectChiefGoogle(conversationId),
              (result) => {
                window.location.assign(result.authorizationUrl)
              },
            )
          }
        >
          Connect Google Drive read-only
        </button>
      )}
      <TaskFeedback {...connect} />
      {connection.remote.status === 'ready' && connection.remote.data.connected && (
        <>
          <Notice>
            Google Drive is connected to your account. Only files you select here can be imported.
          </Notice>
          <form className="stack" onSubmit={chooseFile}>
            <label htmlFor="chief-drive-file">Google Drive file link or ID</label>
            <input
              id="chief-drive-file"
              value={fileInput}
              onChange={(event) => {
                setFileInput(event.target.value)
                setFileError('')
              }}
              placeholder="https://drive.google.com/file/d/…"
              maxLength={500}
            />
            {fileError && <p role="alert">{fileError}</p>}
            <button
              type="submit"
              className="button secondary"
              disabled={select.busy || !fileInput.trim()}
            >
              Select this Drive file
            </button>
          </form>
          <TaskFeedback {...select} />
          {selections.remote.status === 'loading' && (
            <Loading label="Loading selected Drive files…" />
          )}
          {selections.remote.status === 'error' && (
            <ErrorNotice error={selections.remote.error} retry={selections.reload} />
          )}
          {selections.remote.status === 'ready' && selections.remote.data.length === 0 && (
            <p className="subtle">No Drive files selected for this conversation.</p>
          )}
          {selections.remote.status === 'ready' && selections.remote.data.length > 0 && (
            <ul className="chief-source-list">
              {selections.remote.data.map((item) => (
                <li key={item.fileId}>
                  <span>
                    <strong>{item.name}</strong> · {item.mediaType}
                    {!item.canDownload && ' · Download unavailable'}
                  </span>
                  <div className="actions">
                    <button
                      type="button"
                      className="button secondary"
                      disabled={!item.canDownload || importFile.busy}
                      onClick={() => {
                        const key = importKeys.current.get(item.fileId) ?? crypto.randomUUID()
                        importKeys.current.set(item.fileId, key)
                        void importFile.run(
                          () => api.importChiefDriveFile(conversationId, item.fileId, key),
                          () => {
                            importKeys.current.delete(item.fileId)
                            setImportedName(item.name)
                            onImported()
                          },
                        )
                      }}
                    >
                      Import privately
                    </button>
                    <button
                      type="button"
                      className="button secondary"
                      disabled={remove.busy}
                      onClick={() =>
                        void remove.run(
                          () => api.removeChiefDriveFile(conversationId, item.fileId),
                          () => {
                            importKeys.current.delete(item.fileId)
                            selections.reload()
                          },
                        )
                      }
                    >
                      Unselect
                    </button>
                  </div>
                </li>
              ))}
            </ul>
          )}
          {importedName && (
            <Notice>
              Imported {importedName} into private reference documents. Review or delete the
              extracted text above.
            </Notice>
          )}
          <TaskFeedback {...importFile} />
          <TaskFeedback {...remove} />
          <button
            type="button"
            className="button secondary"
            disabled={disconnect.busy}
            onClick={() =>
              void disconnect.run(
                () => api.disconnectChiefGoogle(),
                (result) => {
                  setDisconnectNotice(
                    result.providerRevocationConfirmed
                      ? 'Drive access was removed locally and Google confirmed token revocation.'
                      : 'Drive access was removed locally. Google did not confirm token revocation; review your Google account permissions.',
                  )
                  connection.reload()
                  selections.reload()
                  onDisconnected()
                },
              )
            }
          >
            Disconnect all Google access
          </button>
          <TaskFeedback {...disconnect} />
        </>
      )}
      {disconnectNotice && <Notice>{disconnectNotice}</Notice>}
      <p className="subtle">
        Disconnecting stops future imports, including Gmail and Calendar access, and removes
        selections. Already imported private text remains in reference documents until you delete
        that source separately.
      </p>
    </section>
  )
}
