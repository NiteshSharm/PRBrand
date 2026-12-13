import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type ChiefDiscoveryRunDto, type ChiefProjectDto } from './api'
import { useRemote, useTask } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink, TaskFeedback } from './ui'
import { ChiefFundingChecklist, ChiefFundingInvestorRoutes } from './ChiefFundingChecklist'
import './ChiefDiscovery.css'

function researchFailure(code: string | null) {
  switch (code) {
    case 'discoveryNoUsableCandidates':
      return 'Researcher found no usable sources. Try a more specific query.'
    case 'fundingNoCitedFindings':
      return 'Researcher could not verify any details with usable citations. Try the check again.'
    case 'discoveryNotConfigured':
    case 'discoveryWebSearchUnavailable':
    case 'discoveryAuthenticationFailed':
      return 'Public search is unavailable in this environment. Your project is saved.'
    case 'discoveryTimedOut':
    case 'discoveryRateLimited':
      return 'Public search could not finish this time. Try again when ready.'
    default:
      return 'Researcher could not finish this search. Your project is saved.'
  }
}

const fundingSections = [
  ['eligibility', 'Eligibility', 'Confirm the published criteria with the funder.'],
  [
    'application',
    'Where to apply',
    'An official application or contact route could not be verified.',
  ],
  ['documents', 'Documents to prepare', 'A published checklist could not be verified.'],
  [
    'compatibility',
    'Combining debt and equity',
    'Ask the lender about outside equity and co-funding terms.',
  ],
  ['equity', 'Equity investors', 'No equity investor was verified for this brief.'],
  ['debt', 'Other lenders', 'No alternative lender was verified for this brief.'],
] as const

function FinancingBrief({ funding }: { funding: NonNullable<ChiefDiscoveryRunDto['funding']> }) {
  const [selectedSection, setSelectedSection] =
    useState<(typeof fundingSections)[number][0]>('eligibility')
  const section = fundingSections.find(([id]) => id === selectedSection) ?? fundingSections[0]
  const findings = funding.findings.filter((finding) => finding.section === selectedSection)

  return (
    <div className="chief-financing-brief">
      <p className="subtle">
        Preliminary research · confirm eligibility and current terms with the funder.
      </p>
      <div className="chief-financing-sections" role="group" aria-label="Financing brief sections">
        {fundingSections.map(([id, label]) => (
          <button
            className={id === selectedSection ? 'button' : 'button secondary'}
            key={id}
            type="button"
            aria-pressed={id === selectedSection}
            onClick={() => setSelectedSection(id)}
          >
            {label}
          </button>
        ))}
      </div>
      <section className="chief-financing-findings" aria-label={section[1]}>
        {selectedSection === 'documents' && funding.checklist && (
          <ChiefFundingChecklist checklist={funding.checklist} />
        )}
        {findings.length ? (
          <ul>
            {findings.map((finding) => (
              <li key={finding.text}>
                <p>{finding.text}</p>
                <SafeSourceLink url={finding.sourceUrl}>{finding.sourceTitle}</SafeSourceLink>
              </li>
            ))}
          </ul>
        ) : (
          !(selectedSection === 'documents' && funding.checklist) && (
            <p className="subtle">{section[2]}</p>
          )
        )}
        {selectedSection === 'equity' && !!funding.investorRoutes?.length && (
          <ChiefFundingInvestorRoutes routes={funding.investorRoutes} />
        )}
      </section>
    </div>
  )
}

export function ChiefDiscovery({
  project,
  onChooseWebsite,
}: {
  project: ChiefProjectDto
  onChooseWebsite: (url: string, title: string) => void
}) {
  const [query, setQuery] = useState('')
  const [consent, setConsent] = useState(false)
  const [selected, setSelected] = useState<{ runId: string; url: string } | null>(null)
  const [fundingFacts, setFundingFacts] = useState('')
  const [fundingConsent, setFundingConsent] = useState(false)
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)
  const key = useRef<string | null>(null)
  const fundingKey = useRef<string | null>(null)
  const task = useTask()
  const load = useCallback(
    (signal: AbortSignal) => api.chiefDiscoveryRuns(project.workspaceId, project.id, signal),
    [project.workspaceId, project.id],
  )
  const { remote, reload } = useRemote(`chief-discovery-${project.workspaceId}-${project.id}`, load)
  const active =
    remote.status === 'ready' &&
    remote.data.some((run) => run.status === 'queued' || run.status === 'running')
  useEffect(() => {
    if (!active) return
    const timer = window.setTimeout(reload, 4000)
    return () => window.clearTimeout(timer)
  }, [active, reload, remote])

  return (
    <section className="chief-discovery" aria-label="Researcher options">
      <h3>Researcher options</h3>
      {project.canManage && project.canExecute && (
        <details>
          <summary>Run another public search</summary>
          <form
            className="chief-discovery-form"
            onSubmit={(event) => {
              event.preventDefault()
              const idempotencyKey = key.current ?? crypto.randomUUID()
              key.current = idempotencyKey
              void task.run(
                () =>
                  api.startChiefDiscoveryRun(
                    project.workspaceId,
                    project.id,
                    {
                      expectedProjectVersion: project.version,
                      query: query.trim(),
                      maxCandidates: 5,
                      searchConsent: consent,
                    },
                    idempotencyKey,
                  ),
                () => {
                  key.current = null
                  setConsent(false)
                  reload()
                },
              )
            }}
          >
            <label htmlFor={`discovery-query-${project.id}`}>What should we find?</label>
            <div className="chief-discovery-query">
              <input
                id={`discovery-query-${project.id}`}
                value={query}
                minLength={10}
                maxLength={300}
                required
                onChange={(event) => {
                  key.current = null
                  setQuery(event.target.value)
                }}
                placeholder="Investors in waste-to-energy infrastructure"
              />
              <button
                className="button"
                type="submit"
                disabled={task.busy || active || !consent || query.trim().length < 10}
              >
                Find sources
              </button>
            </div>
            <label className="checkbox-row">
              <input
                type="checkbox"
                checked={consent}
                onChange={(e) => setConsent(e.target.checked)}
              />
              Send this query for public web search
            </label>
          </form>
        </details>
      )}
      <TaskFeedback busy={task.busy} error={task.error} message={task.message} />
      {remote.status === 'loading' && <Loading label="Loading public searches…" />}
      {remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {remote.status === 'ready' && remote.data.length === 0 && (
        <p className="subtle">No public research has started for this project.</p>
      )}
      {remote.status === 'ready' &&
        remote.data.map((run) => (
          <section
            className="chief-discovery-run"
            key={run.id}
            aria-label={
              run.funding ? `Financing brief: ${run.funding.targetName}` : `Search: ${run.query}`
            }
          >
            <div className="chief-discovery-run-head">
              <strong>
                {run.funding ? `Financing brief · ${run.funding.targetName}` : run.query}
              </strong>
              <span className="chief-discovery-state">
                {run.status === 'completed' && !run.funding
                  ? `${run.candidates.length} options`
                  : run.status}
              </span>
            </div>
            {(run.status === 'queued' || run.status === 'running') && (
              <p className="subtle">
                {run.funding
                  ? 'Checking published financing terms and alternatives…'
                  : 'Searching public websites…'}
              </p>
            )}
            {run.status === 'failed' && (
              <p className="subtle">{researchFailure(run.errorCode ?? null)}</p>
            )}
            {run.status === 'invalidated' && (
              <p className="subtle">
                This search is no longer available with the current project access.
              </p>
            )}
            {run.status === 'completed' && run.funding && <FinancingBrief funding={run.funding} />}
            {run.status === 'completed' && !run.funding && run.candidates.length === 0 && (
              <p className="subtle">No usable website was found. Try a more specific query.</p>
            )}
            {run.candidates.length > 0 && (
              <ul className="chief-discovery-candidates">
                {run.candidates.map((candidate) => (
                  <li key={candidate.url} className="chief-discovery-candidate">
                    <div>
                      <strong>{candidate.title}</strong>
                      {candidate.researchNote && <p>{candidate.researchNote}</p>}
                      <p>
                        <SafeSourceLink url={candidate.url}>{candidate.url}</SafeSourceLink>
                      </p>
                      <small>
                        {candidate.researchNote
                          ? 'Preliminary AI research · source review pending'
                          : 'Unverified search result'}
                      </small>
                    </div>
                    <div className="chief-discovery-actions">
                      {project.canManage && project.canExecute && (
                        <button
                          className="button"
                          type="button"
                          disabled={task.busy || active}
                          aria-expanded={
                            selected?.runId === run.id && selected.url === candidate.url
                          }
                          onClick={() => {
                            fundingKey.current = null
                            setFundingFacts('')
                            setFundingConsent(false)
                            setSelected({ runId: run.id, url: candidate.url })
                          }}
                        >
                          Check financing fit
                        </button>
                      )}
                      {candidate.fetchAvailable && (
                        <button
                          className="button secondary"
                          type="button"
                          onClick={() => onChooseWebsite(candidate.url, candidate.title)}
                        >
                          Investigate this option
                        </button>
                      )}
                    </div>
                    {selected?.runId === run.id &&
                      selected.url === candidate.url &&
                      project.canManage &&
                      project.canExecute && (
                        <form
                          className="chief-discovery-form chief-financing-form"
                          onSubmit={(event) => {
                            event.preventDefault()
                            const idempotencyKey = fundingKey.current ?? crypto.randomUUID()
                            fundingKey.current = idempotencyKey
                            void task.run(
                              () =>
                                api.startChiefDiscoveryRun(
                                  project.workspaceId,
                                  project.id,
                                  {
                                    expectedProjectVersion: project.version,
                                    query: 'Financing diligence',
                                    maxCandidates: 1,
                                    searchConsent: fundingConsent,
                                    funding: {
                                      sourceRunId: run.id,
                                      expectedSourceRunVersion: run.version,
                                      url: candidate.url,
                                      publicProjectFacts: fundingFacts.trim(),
                                    },
                                  },
                                  idempotencyKey,
                                ),
                              () => {
                                setSelected(null)
                                reload()
                              },
                            )
                          }}
                        >
                          <label htmlFor="financing-project-facts">
                            Public project facts (optional)
                          </label>
                          <textarea
                            id="financing-project-facts"
                            value={fundingFacts}
                            maxLength={450}
                            rows={3}
                            placeholder="Country, project stage, capacity, and debt or equity needed"
                            onChange={(event) => {
                              setFundingFacts(event.target.value)
                              setFundingConsent(false)
                              fundingKey.current = null
                            }}
                          />
                          <label className="checkbox-row">
                            <input
                              type="checkbox"
                              checked={fundingConsent}
                              onChange={(event) => setFundingConsent(event.target.checked)}
                            />
                            Send this option and the facts above for public research
                          </label>
                          <div className="chief-discovery-actions">
                            <button
                              className="button"
                              type="submit"
                              disabled={!fundingConsent || active || task.busy}
                            >
                              Start financing check
                            </button>
                            <button
                              className="button secondary"
                              type="button"
                              onClick={() => setSelected(null)}
                            >
                              Close
                            </button>
                          </div>
                        </form>
                      )}
                  </li>
                ))}
              </ul>
            )}
            {(run.status === 'queued' || run.status === 'running') && project.canManage && (
              <button
                className="button secondary"
                type="button"
                disabled={task.busy}
                onClick={() =>
                  void task.run(
                    () =>
                      api.cancelChiefDiscoveryRun(project.workspaceId, project.id, run.id, {
                        expectedVersion: run.version,
                      }),
                    reload,
                  )
                }
              >
                {run.funding ? 'Stop financing check' : 'Stop search'}
              </button>
            )}
            {run.status === 'failed' &&
              run.attempts < 2 &&
              project.canManage &&
              project.canExecute && (
                <button
                  className="button secondary"
                  type="button"
                  disabled={task.busy}
                  onClick={() =>
                    void task.run(
                      () =>
                        api.retryChiefDiscoveryRun(project.workspaceId, project.id, run.id, {
                          expectedVersion: run.version,
                        }),
                      reload,
                    )
                  }
                >
                  {run.funding ? 'Retry financing check' : 'Retry search'}
                </button>
              )}
            {project.canManage && (
              <div className="chief-discovery-actions">
                {confirmDeleteId === run.id ? (
                  <>
                    <button
                      className="button secondary"
                      type="button"
                      disabled={task.busy}
                      onClick={() =>
                        void task.run(
                          () =>
                            api.deleteChiefDiscoveryRun(
                              project.workspaceId,
                              project.id,
                              run.id,
                              run.version,
                            ),
                          () => {
                            setConfirmDeleteId(null)
                            reload()
                          },
                        )
                      }
                    >
                      {run.funding
                        ? 'Confirm delete financing brief'
                        : 'Confirm delete search history'}
                    </button>
                    <button
                      className="button secondary"
                      type="button"
                      onClick={() => setConfirmDeleteId(null)}
                    >
                      {run.funding ? 'Keep financing brief' : 'Keep search'}
                    </button>
                  </>
                ) : (
                  <button
                    className="button secondary"
                    type="button"
                    onClick={() => setConfirmDeleteId(run.id)}
                  >
                    {run.funding ? 'Delete financing brief' : 'Delete search history'}
                  </button>
                )}
              </div>
            )}
          </section>
        ))}
      {remote.status === 'ready' && remote.data.length > 0 && (
        <button className="button secondary" type="button" onClick={reload}>
          Refresh searches
        </button>
      )}
    </section>
  )
}
