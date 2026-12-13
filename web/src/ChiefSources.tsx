import { useCallback, useRef, useState } from 'react'
import { api, type ChiefSourceDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Field, Loading, Notice, TaskFeedback } from './ui'
import { ChiefConversationWebsites } from './ChiefConversationWebsites'

function originLabel(origin: string) {
  if (origin === 'googleDrive') return 'Google Drive'
  if (origin === 'googleGmail') return 'Gmail message'
  if (origin === 'upload') return 'User-supplied file'
  if (origin === 'website') return 'Reviewed website'
  return 'Private source'
}

export function ChiefSources({
  conversationId,
  conversationVersion,
  onPlanningContextChanged,
  onRefreshConversation,
  suggestedUrls = [],
}: {
  conversationId: string
  conversationVersion: number
  onPlanningContextChanged: () => void
  onRefreshConversation: () => void
  suggestedUrls?: string[]
}) {
  const load = useCallback(
    (signal: AbortSignal) => api.chiefSources(conversationId, signal),
    [conversationId],
  )
  const { remote, reload } = useRemote(`chief-sources-${conversationId}`, load)
  const passageLoad = useCallback(
    (signal: AbortSignal) => api.chiefPlanningPassages(conversationId, signal),
    [conversationId],
  )
  const { remote: passages, reload: reloadPassages } = useRemote(
    `chief-planning-passages-${conversationId}`,
    passageLoad,
  )
  const [shareOpen, setShareOpen] = useState(false)
  const projectLoad = useCallback(
    (signal: AbortSignal) =>
      shareOpen
        ? api.chiefToday(signal)
        : Promise.resolve({
            generatedAt: new Date(0).toISOString(),
            projects: [],
            researchRuns: [],
            scoutRuns: [],
            discoveryRuns: [],
          }),
    [shareOpen],
  )
  const { remote: projects, reload: reloadProjects } = useRemote(
    `chief-source-projects-${conversationId}`,
    projectLoad,
  )
  const [file, setFile] = useState<File | null>(null)
  const [uploadKey, setUploadKey] = useState(() => crypto.randomUUID())
  const [selected, setSelected] = useState<ChiefSourceDto | null>(null)
  const [range, setRange] = useState({ start: 0, end: 0 })
  const [planRange, setPlanRange] = useState({ start: 0, end: 0 })
  const [planConsent, setPlanConsent] = useState(false)
  const [planKey, setPlanKey] = useState(() => crypto.randomUUID())
  const [planSaved, setPlanSaved] = useState(false)
  const revokeKeys = useRef(new Map<string, string>())
  const [targetProject, setTargetProject] = useState('')
  const [passageKey, setPassageKey] = useState(() => crypto.randomUUID())
  const [shared, setShared] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState('')
  const upload = useTask()
  const view = useTask()
  const remove = useTask()
  const share = useTask()
  const selectForPlan = useTask()
  const revokeFromPlan = useTask()
  const eligibleProjects =
    projects.status === 'ready'
      ? projects.data.projects.filter((project) => project.sourceConversationId === conversationId)
      : []

  function chooseSource(source: ChiefSourceDto) {
    setSelected(source)
    setShareOpen(false)
    setRange({ start: 0, end: 0 })
    setPlanRange({ start: 0, end: 0 })
    setPlanConsent(false)
    setPlanKey(crypto.randomUUID())
    setPlanSaved(false)
    setTargetProject('')
    setPassageKey(crypto.randomUUID())
    setShared(false)
  }

  return (
    <section className="section-block stack" aria-label="Private conversation sources">
      <h2>Private reference documents</h2>
      <p className="subtle">
        Upload a UTF-8 text or Markdown file, DOCX, or text-bearing PDF up to 2 MiB. Images and
        scanned PDFs need OCR and cannot be extracted here. For those, manually transcribe or OCR
        into a UTF-8 .txt file and upload it as user-supplied text for private review or deletion.
        The original file is discarded after extraction; only the private text is kept.
      </p>
      <Notice>
        These documents are for your review. Their text is not sent to the Chief of Staff planner or
        shared with any project automatically.
      </Notice>
      <ChiefConversationWebsites
        conversationId={conversationId}
        suggestedUrls={suggestedUrls}
        onAccepted={reload}
      />
      <label htmlFor="chief-source-file">Choose a private reference document</label>
      <input
        key={uploadKey}
        id="chief-source-file"
        type="file"
        accept=".txt,.md,.docx,.pdf,text/plain,text/markdown,application/vnd.openxmlformats-officedocument.wordprocessingml.document,application/pdf"
        onChange={(event) => {
          setFile(event.target.files?.[0] ?? null)
          setUploadKey(crypto.randomUUID())
        }}
      />
      {file && <p className="subtle">Selected: {file.name}</p>}
      <button
        type="button"
        className="button secondary"
        disabled={!file || upload.busy}
        onClick={() => {
          if (!file) return
          void upload.run(
            () => api.uploadChiefSource(conversationId, file, uploadKey),
            (source) => {
              chooseSource(source)
              setFile(null)
              setUploadKey(crypto.randomUUID())
              reload()
            },
          )
        }}
      >
        {upload.busy ? 'Extracting private text…' : 'Extract and review privately'}
      </button>
      <TaskFeedback {...upload} />
      {remote.status === 'loading' && <Loading label="Loading private sources…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No private reference documents saved for this conversation.</p>
      )}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <ul className="chief-source-list">
          {remote.data.map((source) => (
            <li key={source.id}>
              <span>
                <strong>{source.fileName}</strong> · {originLabel(source.origin)} ·{' '}
                {source.textLength} extracted characters ·{' '}
                {passages.status === 'ready'
                  ? passages.data.some((item) => item.sourceId === source.id)
                    ? 'exact passage selected for planning'
                    : 'private, not selected for planning'
                  : 'planning selection status unavailable'}
              </span>
              <button
                type="button"
                className="button secondary"
                disabled={view.busy}
                onClick={() =>
                  void view.run(() => api.chiefSource(conversationId, source.id), chooseSource)
                }
              >
                Review text
              </button>
            </li>
          ))}
        </ul>
      )}
      <TaskFeedback {...view} />
      <h3>Passages selected for Chief planning</h3>
      {passages.status === 'loading' && <Loading label="Loading selected planning passages…" />}
      {passages.status === 'error' && <ErrorNotice error={passages.error} retry={reloadPassages} />}
      {passages.status === 'ready' && passages.data.length === 0 && (
        <p className="subtle">No private passage is selected for Chief planning.</p>
      )}
      {passages.status === 'ready' && passages.data.length > 0 && (
        <ul className="chief-source-list" aria-label="Selected planning passages">
          {passages.data.map((passage) => (
            <li key={passage.id}>
              <span>
                <strong>
                  {remote.status === 'ready'
                    ? (remote.data.find((source) => source.id === passage.sourceId)?.fileName ??
                      'Private source')
                    : 'Private source'}
                </strong>{' '}
                · Passage {passage.id} · <q>{passage.text}</q>
              </span>
              <button
                type="button"
                className="button secondary"
                disabled={revokeFromPlan.busy}
                onClick={() => {
                  const key = revokeKeys.current.get(passage.id) ?? crypto.randomUUID()
                  revokeKeys.current.set(passage.id, key)
                  void revokeFromPlan.run(
                    () =>
                      api.removeChiefPlanningPassage(
                        conversationId,
                        passage.id,
                        conversationVersion,
                        key,
                      ),
                    () => {
                      revokeKeys.current.delete(passage.id)
                      reloadPassages()
                      onPlanningContextChanged()
                    },
                  )
                }}
              >
                Revoke passage from planning
              </button>
            </li>
          ))}
        </ul>
      )}
      <TaskFeedback {...revokeFromPlan} />
      {Boolean(revokeFromPlan.error) && (
        <button type="button" className="button secondary" onClick={onRefreshConversation}>
          Refresh conversation version
        </button>
      )}
      {selected && (
        <div className="chief-source-detail stack">
          <h3>{selected.fileName}</h3>
          <p className="subtle">Private extracted text · {originLabel(selected.origin)}</p>
          <pre>{selected.extractedText}</pre>
          <details className="stack">
            <summary>Use an exact passage in Chief planning</summary>
            <Notice tone="warning">
              Only the highlighted words will be selected as private planning input. Confirm this
              separately from sharing a passage with a project. A later project commit requires
              explicit acknowledgement for each destination.
            </Notice>
            <label htmlFor="chief-plan-passage-selection">Select text for Chief planning</label>
            <textarea
              id="chief-plan-passage-selection"
              readOnly
              rows={8}
              value={selected.extractedText}
              onSelect={(event) => {
                setPlanRange({
                  start: event.currentTarget.selectionStart,
                  end: event.currentTarget.selectionEnd,
                })
                setPlanConsent(false)
                setPlanKey(crypto.randomUUID())
                setPlanSaved(false)
              }}
            />
            <p className="field-hint">
              {planRange.end > planRange.start
                ? `${planRange.end - planRange.start} selected characters for planning`
                : 'No text selected for planning yet.'}
            </p>
            {planRange.end > planRange.start && (
              <blockquote>
                {selected.extractedText.slice(planRange.start, planRange.end)}
              </blockquote>
            )}
            <label className="check-label">
              <input
                type="checkbox"
                checked={planConsent}
                onChange={(event) => setPlanConsent(event.target.checked)}
              />
              I consent to use only these highlighted words in Chief planning.
            </label>
            <button
              type="button"
              className="button secondary"
              disabled={
                !planConsent ||
                planSaved ||
                planRange.end <= planRange.start ||
                planRange.end - planRange.start > 4000 ||
                selectForPlan.busy
              }
              onClick={() =>
                void selectForPlan.run(
                  () =>
                    api.selectChiefPlanningPassage(
                      conversationId,
                      {
                        expectedVersion: conversationVersion,
                        sourceId: selected.id,
                        startOffset: planRange.start,
                        length: planRange.end - planRange.start,
                        expectedSourceSha256: selected.sha256,
                        useInPlanConsent: true,
                      },
                      planKey,
                    ),
                  () => {
                    setPlanConsent(false)
                    setPlanSaved(true)
                    reloadPassages()
                    onPlanningContextChanged()
                  },
                )
              }
            >
              Select exact passage for planning
            </button>
            {planSaved && (
              <Notice tone="success">The exact passage is selected for Chief planning.</Notice>
            )}
            <TaskFeedback {...selectForPlan} />
            {Boolean(selectForPlan.error) && (
              <button type="button" className="button secondary" onClick={onRefreshConversation}>
                Refresh conversation version
              </button>
            )}
          </details>
          <details className="stack" onToggle={(event) => setShareOpen(event.currentTarget.open)}>
            <summary>Share an exact passage with a project</summary>
            <Notice>
              Highlight only the words this project needs. The selected text becomes visible to
              people with access to that project. The full private document remains in this
              conversation. Deleting the source removes its shared passages.
            </Notice>
            <label htmlFor="chief-passage-selection">Select text to share</label>
            <textarea
              id="chief-passage-selection"
              readOnly
              rows={8}
              value={selected.extractedText}
              onSelect={(event) => {
                setRange({
                  start: event.currentTarget.selectionStart,
                  end: event.currentTarget.selectionEnd,
                })
                setPassageKey(crypto.randomUUID())
                setShared(false)
              }}
            />
            <p className="field-hint">
              {range.end > range.start
                ? `${range.end - range.start} selected characters`
                : 'No text selected yet.'}
            </p>
            {range.end > range.start && (
              <blockquote>{selected.extractedText.slice(range.start, range.end)}</blockquote>
            )}
            {projects.status === 'loading' && <Loading label="Finding authorized projects…" />}
            {projects.status === 'error' && (
              <ErrorNotice error={projects.error} retry={reloadProjects} />
            )}
            {projects.status === 'ready' && eligibleProjects.length === 0 && (
              <p className="subtle">
                Create a project from this conversation before sharing a passage.
                <button type="button" className="button secondary" onClick={reloadProjects}>
                  Refresh projects
                </button>
              </p>
            )}
            {eligibleProjects.length > 0 && (
              <Field label="Project that may use this passage">
                {(id) => (
                  <select
                    id={id}
                    value={targetProject}
                    onChange={(event) => {
                      setTargetProject(event.target.value)
                      setPassageKey(crypto.randomUUID())
                      setShared(false)
                    }}
                  >
                    <option value="">Choose one project</option>
                    {eligibleProjects.map((project) => (
                      <option
                        key={`${project.workspaceId}:${project.id}`}
                        value={`${project.workspaceId}:${project.id}`}
                      >
                        {project.title}
                      </option>
                    ))}
                  </select>
                )}
              </Field>
            )}
            <button
              type="button"
              className="button primary"
              disabled={
                !targetProject ||
                range.end <= range.start ||
                range.end - range.start > 4000 ||
                share.busy
              }
              onClick={() => {
                const [workspaceId, projectId] = targetProject.split(':')
                if (!workspaceId || !projectId) return
                void share.run(
                  () =>
                    api.shareChiefSourcePassage(
                      workspaceId,
                      projectId,
                      {
                        conversationId,
                        sourceId: selected.id,
                        startOffset: range.start,
                        length: range.end - range.start,
                        expectedSourceSha256: selected.sha256,
                      },
                      passageKey,
                    ),
                  () => setShared(true),
                )
              }}
            >
              {share.busy ? 'Sharing selected passage…' : 'Share selected passage'}
            </button>
            {shared && (
              <Notice tone="success">The exact passage is now available in that project.</Notice>
            )}
            <TaskFeedback {...share} />
          </details>
          {confirmDelete !== selected.id ? (
            <button
              type="button"
              className="button secondary"
              onClick={() => setConfirmDelete(selected.id)}
            >
              Delete this private source
            </button>
          ) : (
            <div className="actions">
              <button
                type="button"
                className="button secondary"
                disabled={remove.busy}
                onClick={() =>
                  void remove.run(
                    () => api.deleteChiefSource(conversationId, selected.id),
                    () => {
                      setSelected(null)
                      setConfirmDelete('')
                      reload()
                      reloadPassages()
                      onPlanningContextChanged()
                    },
                  )
                }
              >
                Confirm deletion
              </button>
              <button
                type="button"
                className="button secondary"
                onClick={() => setConfirmDelete('')}
              >
                Keep source
              </button>
            </div>
          )}
          <TaskFeedback {...remove} />
        </div>
      )}
    </section>
  )
}
