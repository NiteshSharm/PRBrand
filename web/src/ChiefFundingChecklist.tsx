import { useCallback, useState } from 'react'
import { api, type ChiefDiscoveryRunDto, type ChiefProjectDto } from './api'
import { useRemote } from './hooks'
import { ErrorNotice, Loading, SafeSourceLink } from './ui'

type Funding = NonNullable<ChiefDiscoveryRunDto['funding']>

export function ChiefProjectFundingReadiness({ project }: { project: ChiefProjectDto }) {
  const [open, setOpen] = useState(false)
  const load = useCallback(
    (signal: AbortSignal) =>
      open
        ? api.chiefFundingReadiness(project.workspaceId, project.id, signal)
        : Promise.resolve(null),
    [open, project.workspaceId, project.id],
  )
  const { remote, reload } = useRemote(
    `funding-readiness-${project.workspaceId}-${project.id}`,
    load,
  )

  return (
    <details
      className="chief-funding-detail"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>CBG funding readiness</summary>
      {open && remote.status === 'loading' && <Loading label="Checking project passages…" />}
      {open && remote.status === 'error' && <ErrorNotice error={remote.error} retry={reload} />}
      {open && remote.status === 'ready' && remote.data && (
        <div className="chief-financing-findings">
          <ChiefFundingChecklist checklist={remote.data.checklist} />
          <ChiefFundingInvestorRoutes routes={remote.data.investorRoutes} />
          <button type="button" className="button secondary" onClick={reload}>
            Recheck project evidence
          </button>
        </div>
      )}
    </details>
  )
}

export function ChiefFundingChecklist({
  checklist,
}: {
  checklist: NonNullable<Funding['checklist']>
}) {
  const found = checklist.items.filter((item) => item.status === 'possibleEvidence').length
  const unverified = checklist.items.length - found

  return (
    <details className="chief-funding-detail">
      <summary>IREDA CBG appraisal checklist</summary>
      <p className="chief-funding-links">
        <SafeSourceLink url={checklist.sourceUrl}>Official checklist PDF</SafeSourceLink>
        <SafeSourceLink url={checklist.publisherPageUrl}>IREDA forms and Part B</SafeSourceLink>
      </p>
      {checklist.status === 'publishedSummary' && (
        <p className="subtle">
          Published checklist summary. Open the official PDF to confirm the latest version.
        </p>
      )}
      <>
        <p>
          <strong>{unverified} without matching evidence</strong> · {found} possible matches ·{' '}
          {checklist.passagesChecked} project passages checked
        </p>
        <p className="subtle">
          Possible matches need review. Add relevant passages to this project to check them here.
        </p>
        <ol className="chief-funding-checklist">
          {checklist.items.map((item) => (
            <li key={item.number} value={item.number}>
              <p>{item.requirement}</p>
              <span className="chief-discovery-state">
                {item.status === 'possibleEvidence' ? 'Possible evidence' : 'Evidence not found'}
                {item.conditional ? ' · Check applicability' : ''}
              </span>
              {item.evidencePreview && (
                <details>
                  <summary>Review matching project passage</summary>
                  <blockquote>{item.evidencePreview}</blockquote>
                </details>
              )}
            </li>
          ))}
        </ol>
      </>
    </details>
  )
}

export function ChiefFundingInvestorRoutes({
  routes,
}: {
  routes: NonNullable<Funding['investorRoutes']>
}) {
  return (
    <section aria-label="Investor enquiry routes">
      <h4>Who to ask</h4>
      <ul>
        {routes.map((route) => (
          <li key={route.investor}>
            <strong>{route.investor}</strong>
            <p>
              Ask for {route.askFor} via {route.officialInbox}.
            </p>
            <p className="subtle">{route.role}</p>
            <div className="chief-funding-links">
              <SafeSourceLink url={route.contactUrl}>Official enquiry route</SafeSourceLink>
              <SafeSourceLink url={route.roleUrl}>Investment team</SafeSourceLink>
            </div>
          </li>
        ))}
      </ul>
    </section>
  )
}
