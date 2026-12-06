import { useCallback, useRef, useState, type FormEvent } from 'react'
import { api, type ChiefCalendarFreeBusyDto, type ChiefGmailPreviewDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, Notice, TaskFeedback } from './ui'

type Capability = 'gmail' | 'calendar'

function ConnectedContext({
  conversationId,
  conversationVersion,
  onImported,
  onDisconnected,
  onAvailabilitySelected,
  onRefreshConversation,
}: {
  conversationId: string
  conversationVersion: number
  onImported: () => void
  onDisconnected: () => void
  onAvailabilitySelected: () => void
  onRefreshConversation: () => void
}) {
  const load = useCallback((signal: AbortSignal) => api.chiefGoogleConnections(signal), [])
  const { remote, reload } = useRemote('chief-google-capabilities', load)
  const connect = useTask()
  const disconnect = useTask()
  const search = useTask()
  const previewTask = useTask()
  const importMessage = useTask()
  const availability = useTask()
  const selectForPlan = useTask()
  const importKeys = useRef(new Map<string, string>())
  const rangeRevision = useRef(0)
  const [query, setQuery] = useState('')
  const [messageIds, setMessageIds] = useState<string[] | null>(null)
  const [preview, setPreview] = useState<ChiefGmailPreviewDto | null>(null)
  const [importConsent, setImportConsent] = useState(false)
  const [importedName, setImportedName] = useState('')
  const [timeMin, setTimeMin] = useState('')
  const [timeMax, setTimeMax] = useState('')
  const [readConsent, setReadConsent] = useState(false)
  const [timeError, setTimeError] = useState('')
  const [busyTimes, setBusyTimes] = useState<ChiefCalendarFreeBusyDto | null>(null)
  const [planConsent, setPlanConsent] = useState(false)
  const [selectionReadConsent, setSelectionReadConsent] = useState(false)
  const [windowSelected, setWindowSelected] = useState(false)
  const [selectionKey, setSelectionKey] = useState(() => crypto.randomUUID())
  const [disconnectNotice, setDisconnectNotice] = useState('')
  const gmailConnected =
    remote.status === 'ready' &&
    remote.data.some((item) => item.capability === 'gmail' && item.connected)
  const calendarConnected =
    remote.status === 'ready' &&
    remote.data.some((item) => item.capability === 'calendar' && item.connected)

  function connectCapability(capability: Capability) {
    void connect.run(
      () => api.connectChiefGoogleCapability(conversationId, capability),
      (result) => window.location.assign(result.authorizationUrl),
    )
  }

  function searchMessages(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!query.trim()) return
    setMessageIds(null)
    setPreview(null)
    setImportConsent(false)
    setImportedName('')
    void search.run(
      () => api.searchChiefGmail(conversationId, query.trim()),
      (result) => setMessageIds(result.messageIds),
    )
  }

  function checkAvailability(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!readConsent) return
    setBusyTimes(null)
    setPlanConsent(false)
    setSelectionReadConsent(false)
    setWindowSelected(false)
    if (!timeMin || !timeMax || new Date(timeMin) >= new Date(timeMax)) {
      setTimeError('Choose an end after the start.')
      return
    }
    setTimeError('')
    const checkedRevision = rangeRevision.current
    void availability.run(
      () =>
        api.chiefCalendarFreeBusy(
          conversationId,
          new Date(timeMin).toISOString(),
          new Date(timeMax).toISOString(),
        ),
      (result) => {
        if (rangeRevision.current !== checkedRevision) return
        setBusyTimes(result)
        setReadConsent(false)
        setSelectionReadConsent(false)
      },
    )
  }

  return (
    <div className="stack">
      <p className="subtle">
        Connect only the Google capability you need. Search returns Gmail message IDs; preview reads
        sender, date, and subject only. Importing one message saves private text for your review.
        Availability reads only busy times. None of this is sent to the planner or a project
        automatically.
      </p>
      {remote.status === 'loading' && <Loading label="Checking optional Google connections…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && (
        <>
          <div className="stack">
            <h3>Gmail message</h3>
            {!gmailConnected ? (
              <button
                type="button"
                className="button secondary"
                disabled={connect.busy}
                onClick={() => connectCapability('gmail')}
              >
                Connect Gmail read-only
              </button>
            ) : (
              <>
                <Notice>Gmail is connected. Search and choose a message explicitly.</Notice>
                <form className="stack" onSubmit={searchMessages}>
                  <label htmlFor="chief-gmail-query">Gmail search query</label>
                  <input
                    id="chief-gmail-query"
                    value={query}
                    maxLength={300}
                    onChange={(event) => setQuery(event.target.value)}
                    placeholder="from:example@example.com"
                  />
                  <button
                    type="submit"
                    className="button secondary"
                    disabled={!query.trim() || search.busy}
                  >
                    {search.busy ? 'Searching Gmail…' : 'Search message IDs'}
                  </button>
                </form>
                <TaskFeedback {...search} />
                {messageIds?.length === 0 && (
                  <p className="subtle">No messages matched this query.</p>
                )}
                {messageIds && messageIds.length > 0 && (
                  <ul className="chief-source-list" aria-label="Gmail search results">
                    {messageIds.map((id) => (
                      <li key={id}>
                        <span>Message {id}</span>
                        <button
                          type="button"
                          className="button secondary"
                          disabled={previewTask.busy}
                          onClick={() => {
                            setPreview(null)
                            setImportConsent(false)
                            void previewTask.run(
                              () => api.previewChiefGmail(conversationId, id),
                              setPreview,
                            )
                          }}
                        >
                          Preview sender and subject
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
                <TaskFeedback {...previewTask} />
                {preview && (
                  <div className="stack" aria-label="Gmail message preview">
                    <p>
                      <strong>From:</strong> {preview.from}
                    </p>
                    <p>
                      <strong>Date:</strong> {preview.date}
                    </p>
                    <p>
                      <strong>Subject:</strong> {preview.subject}
                    </p>
                    <p className="subtle">
                      The message body has not been fetched for this preview.
                    </p>
                    <label className="check-label">
                      <input
                        type="checkbox"
                        checked={importConsent}
                        onChange={(event) => setImportConsent(event.target.checked)}
                      />
                      I consent to import this message body as a private source for this
                      conversation.
                    </label>
                    <button
                      type="button"
                      className="button secondary"
                      disabled={!importConsent || importMessage.busy}
                      onClick={() => {
                        const key = importKeys.current.get(preview.id) ?? crypto.randomUUID()
                        importKeys.current.set(preview.id, key)
                        void importMessage.run(
                          () => api.importChiefGmail(conversationId, preview.id, key),
                          (source) => {
                            importKeys.current.delete(preview.id)
                            setImportedName(source.fileName)
                            setImportConsent(false)
                            onImported()
                          },
                        )
                      }}
                    >
                      {importMessage.busy
                        ? 'Importing privately…'
                        : 'Import this message privately'}
                    </button>
                  </div>
                )}
                <TaskFeedback {...importMessage} />
                {importedName && (
                  <Notice>
                    Imported {importedName} into private reference documents. Review or delete the
                    text above.
                  </Notice>
                )}
              </>
            )}
          </div>
          <div className="stack">
            <h3>Calendar availability</h3>
            {!calendarConnected ? (
              <button
                type="button"
                className="button secondary"
                disabled={connect.busy}
                onClick={() => connectCapability('calendar')}
              >
                Connect Calendar free/busy
              </button>
            ) : (
              <>
                <Notice>Calendar is connected. Choose a time range to check availability.</Notice>
                <form className="stack" onSubmit={checkAvailability}>
                  <label htmlFor="chief-calendar-start">Availability start</label>
                  <input
                    id="chief-calendar-start"
                    type="datetime-local"
                    value={timeMin}
                    required
                    onChange={(event) => {
                      rangeRevision.current += 1
                      setTimeMin(event.target.value)
                      setBusyTimes(null)
                      setReadConsent(false)
                      setPlanConsent(false)
                      setSelectionReadConsent(false)
                      setWindowSelected(false)
                      setSelectionKey(crypto.randomUUID())
                      setTimeError('')
                    }}
                  />
                  <label htmlFor="chief-calendar-end">Availability end</label>
                  <input
                    id="chief-calendar-end"
                    type="datetime-local"
                    value={timeMax}
                    required
                    onChange={(event) => {
                      rangeRevision.current += 1
                      setTimeMax(event.target.value)
                      setBusyTimes(null)
                      setReadConsent(false)
                      setPlanConsent(false)
                      setSelectionReadConsent(false)
                      setWindowSelected(false)
                      setSelectionKey(crypto.randomUUID())
                      setTimeError('')
                    }}
                  />
                  <label className="check-label">
                    <input
                      type="checkbox"
                      checked={readConsent}
                      onChange={(event) => setReadConsent(event.target.checked)}
                    />
                    I consent to read busy times for this range.
                  </label>
                  {timeError && <p role="alert">{timeError}</p>}
                  <button
                    type="submit"
                    className="button secondary"
                    disabled={!readConsent || availability.busy}
                  >
                    {availability.busy ? 'Checking availability…' : 'Check busy times'}
                  </button>
                </form>
                <TaskFeedback {...availability} />
                {busyTimes && (
                  <div aria-label="Calendar busy times">
                    <p>Checked {new Date(busyTimes.checkedAt).toLocaleString()}.</p>
                    {busyTimes.busy.length === 0 ? (
                      <p>No busy times returned in this range.</p>
                    ) : (
                      <ul>
                        {busyTimes.busy.map((item, index) => (
                          <li key={`${item.start}-${item.end}-${index}`}>
                            {new Date(item.start).toLocaleString()} to{' '}
                            {new Date(item.end).toLocaleString()}
                          </li>
                        ))}
                      </ul>
                    )}
                    <p className="subtle">
                      This read checked availability only. The range is not used in Chief planning
                      unless you select it below.
                    </p>
                    {busyTimes.busy.length > 0 ? (
                      <p className="subtle">
                        This range includes busy time and cannot be selected for planning. Choose
                        another window and check it again.
                      </p>
                    ) : busyTimes.checkId ? (
                      <>
                        <p className="subtle">
                          Selecting this window triggers a fresh Calendar free/busy read. If it is
                          busy then, the window will not be selected.
                        </p>
                        <label className="check-label">
                          <input
                            type="checkbox"
                            checked={planConsent}
                            onChange={(event) => setPlanConsent(event.target.checked)}
                          />
                          I separately consent to use this checked range in Chief planning.
                        </label>
                        <label className="check-label">
                          <input
                            type="checkbox"
                            checked={selectionReadConsent}
                            onChange={(event) => setSelectionReadConsent(event.target.checked)}
                          />
                          I consent to re-read Calendar free/busy for this range when selecting it.
                        </label>
                        <button
                          type="button"
                          className="button secondary"
                          disabled={
                            !planConsent ||
                            !selectionReadConsent ||
                            selectForPlan.busy ||
                            windowSelected
                          }
                          onClick={() =>
                            void selectForPlan.run(
                              () =>
                                api.selectChiefAvailability(
                                  conversationId,
                                  {
                                    expectedVersion: conversationVersion,
                                    kind: 'calendar',
                                    startUtc: new Date(timeMin).toISOString(),
                                    endUtc: new Date(timeMax).toISOString(),
                                    calendarCheckId: busyTimes.checkId ?? null,
                                    useInPlanConsent: true,
                                    calendarReadConsent: true,
                                  },
                                  selectionKey,
                                ),
                              () => {
                                setPlanConsent(false)
                                setSelectionReadConsent(false)
                                setWindowSelected(true)
                                onAvailabilitySelected()
                              },
                            )
                          }
                        >
                          {selectForPlan.busy
                            ? 'Selecting checked window…'
                            : 'Select checked window for planning'}
                        </button>
                        {windowSelected && (
                          <Notice tone="success">
                            This checked window is selected for Chief planning.
                          </Notice>
                        )}
                        <TaskFeedback {...selectForPlan} />
                        {Boolean(selectForPlan.error) && (
                          <button
                            type="button"
                            className="button secondary"
                            onClick={onRefreshConversation}
                          >
                            Refresh conversation version
                          </button>
                        )}
                      </>
                    ) : (
                      <p className="subtle">
                        This Calendar check cannot be selected for planning. Check again to receive
                        a usable reference.
                      </p>
                    )}
                  </div>
                )}
              </>
            )}
          </div>
          <TaskFeedback {...connect} />
          {(gmailConnected || calendarConnected) && (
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
                        ? 'All Google access was removed locally and Google confirmed token revocation.'
                        : 'All Google access was removed locally. Google did not confirm token revocation; review your Google account permissions.',
                    )
                    onDisconnected()
                  },
                )
              }
            >
              Disconnect all Google access
            </button>
          )}
          <TaskFeedback {...disconnect} />
          {disconnectNotice && <Notice>{disconnectNotice}</Notice>}
          <p className="subtle">
            Disconnecting stops future imports and availability checks, including Drive. Previously
            imported private sources remain until you delete them separately.
          </p>
        </>
      )}
    </div>
  )
}

export function ChiefGoogleContext({
  conversationId,
  conversationVersion,
  onImported,
  onDisconnected,
  onAvailabilitySelected,
  onRefreshConversation,
}: {
  conversationId: string
  conversationVersion: number
  onImported: () => void
  onDisconnected: () => void
  onAvailabilitySelected: () => void
  onRefreshConversation: () => void
}) {
  const [open, setOpen] = useState(false)
  return (
    <details
      className="section-block stack"
      aria-label="Optional Gmail and Calendar context"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>Optional Gmail and Calendar context</summary>
      {open && (
        <ConnectedContext
          conversationId={conversationId}
          conversationVersion={conversationVersion}
          onImported={onImported}
          onDisconnected={onDisconnected}
          onAvailabilitySelected={onAvailabilitySelected}
          onRefreshConversation={onRefreshConversation}
        />
      )}
    </details>
  )
}
