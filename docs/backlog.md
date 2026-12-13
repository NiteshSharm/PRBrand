# Current delivery state

This is a current work queue, not a chronological log. The product direction
and acceptance criteria live in [the product brief](product-brief.md).
The founder owns product and deployment decisions; this file records only work
status, unresolved requirements, and the next checks.

## Available foundation

- Chief accepts a goal by text or editable speech transcription, asks for
  essential missing context, and creates reviewable SQL-backed projects and
  first actions. The goal and follow-up forms show the speech option directly;
  a clear synthetic goal can reach plan review without a second turn or source.
- Workspaces, project grants, human delegation, decisions, selected sources,
  website review, bounded public website discovery, a one-host website scout,
  bounded project Researcher runs, and recurring website watches have local
  implementations. The scout reads up to five pages, keeps page provenance,
  and requires page review before its compact site findings card appears.
- Chief resumes the newest account-owned conversation, exposes New goal, and
  shows a compact mission overview for a committed plan. Today has compact
  decision, human-assignment, latest Researcher, and website-scout status cards; Projects
  opens one freshly authorized project detail at a time. Research previews
  require current project access and current selected source snapshots. Mission
  cards rank the next recorded decision, review, blocker, or task and open the
  authorized project directly.
- Communications retains its private insight, excerpt clearance, evidence,
  approval, and deliberate export workflows.
- Bicep, dev GitHub Actions, a local Worker, synthetic tests, and an existing
  Azure dev setup are present. Their presence does not establish a current
  hosted release.
- A local companion browser acquisition module can auto-scroll a synthetic
  feed and return bounded, unverified goal-relevant candidate excerpts. It is
  not connected to a user device, SQL task, or live LinkedIn account.

## Build next, in order

1. **Visual journey and design system:** UX Designer produces desktop and
   mobile mission-dashboard, goal-entry, plan, working, result, blocked, and
   decision states, plus typography, icon, motion, and accessibility
   rules. Test the prototype with nontechnical first-time and returning users:
   they can point to the current goal, actual work state, source of a result,
   and next action without reading a long explanation. Frontend implements
   approved designs; the concept SVGs are illustrative, not acceptance. At
   390px wide, order mission switcher, next action, work state, result, then
   activity; avoid horizontal scroll and keep targets at least 44px. Choose
   the final colour palette in a later design pass; it does not block the
   layout or workflow improvements.
2. **Return to the mission — local implementation, hosted acceptance open:**
   Chief opens the newest account-owned mission and offers New goal and a
   switcher. The committed view uses freshly authorized Today projects and
   has an access-recovery state. Verify sign-out, reload, multiple ventures,
   stale selection, and wrong-account access in the browser and hosted dev.
3. **One useful fundraising run — local discovery and review path implemented:** Chief names the next needed reference at
   the task, if any. The founder approves a bounded Researcher task using
   public search and explicitly selected sources, sees durable progress, and
   reviews a cited artifact or honest partial/failed result. The current
   Researcher now points to website review when no accepted source exists and
   returns to the task after the founder accepts a source;
   its accepted-website summary scan is not investor discovery. Public discovery
   now saves bounded, unverified URL candidates in SQL; the founder selects a
   public HTTPS page for guarded DNS/redirect-checked fetch, reviews its text,
   then selects it for Researcher. Local direct API tests cover access,
   idempotency, cancellation, revocation, retry and late output; a synthetic browser journey covers
   discovery through review. Verify live Foundry web-search support, actual
   investor-source quality, hosted dev timing and results, retry, and source
   revocation before calling the fundraising run complete. The result still
   now has a reviewed, multi-page site card with published contact routes for
   one selected host. It still lacks goal-specific target fit, recent signals,
   person matching, multi-target ranking, and a path to an introduction. Build
   these in the source-intelligence sequence below.
4. **Truthful mission dashboard — partly implemented:** the current compact
   mission view and Today show latest selected-source Researcher and website
   scout status and a
   bounded preview, label human assignments as human, and link each mission
   card to its project action. Derive a fuller
   Goal → Plan → Work → Result state with current worker, one next action,
   blocker, last update, and cited artifact from server-owned mission data.
   Keep source and tool forms in detail views. Verify desktop, mobile,
   keyboard, screen reader, and returning-user workflows.
5. **Connector execution layer:** present task-relevant direct APIs, user-
   controlled remote browsing, permitted agent browser tasks, files, and later
   tools. The same task contract records read/search/action capability,
   executor location, credential owner,
   project scope, source version, revocation, and exact action approval. A
   person may manually scroll a signed-in LinkedIn session. Build an agent
   that can also navigate and auto-scroll selected LinkedIn results, extract
   goal-relevant candidate profiles or posts, and return exact URLs and
   excerpts for founder review. Live LinkedIn execution starts after the
   planned LinkedIn authorization and a task-scoped account connection.
   Verify Boardy's agent/email path before offering it as a live connector.
   Research civic public-data sources for the same mission model; private
   constituent information needs an explicit separate scope.
6. **Result-driven replanning:** Chief proposes a priority or next-task change
   from a reviewed result; the founder corrects, accepts, or dismisses it.
7. **Additional capabilities:** selected document/spreadsheet analysis,
   bounded operations checks, scoped software work, and project
   Communications with its existing clearance and approval rules.
8. **Scenario acceptance and release:** exercise fundraising, operations,
   software, and civic scenarios; then verify migrations, recovery,
   permissions, dev deployment, and live integrations with authorization.

## Capability discovery

The target is useful goal execution, not a feature-count claim. Inventory
web/news and permitted public-social search, selected files, document and
spreadsheet analysis, voice, image understanding/generation, code/data tools,
email/calendar, and approved external actions against the same
mission/run/evidence contract. Each offered capability must show what it can
read or do, what the person selected, and the current task result.

| Candidate | Next task | Current boundary |
| --- | --- | --- |
| Public web and official funder sites | Scout relevant pages on a selected site, verify mandates and professional contact routes, then produce reviewed target dossiers. | Discovery returns unverified URL candidates; Researcher reads only accepted one-page website text. Live search is unverified. |
| Official records and public activity | Start with relevant [SEC EDGAR APIs](https://www.sec.gov/search-filings/edgar-application-programming-interfaces) and [Companies House API](https://developer.company-information.service.gov.uk/overview/), then grant and investment announcements, portfolios, conference programs, interviews, publications, and public offices. Match the entity and cite the exact record or passage. | Candidate sources; none is connected to the dossier workflow yet. |
| User-selected relationship sources | Add task-scoped contacts and correspondence from [Google People](https://developers.google.com/people/api/rest) or supported Microsoft 365 APIs, then CRM, to find evidenced warm introductions. Show the relationship path without silently importing or sending. | Existing Google read-only flow needs live acceptance; no relationship graph exists. |
| Google files, mail, calendar | Finish optional live OAuth acceptance and task-scoped selection. | Configuration and live account flow remain unverified. |
| User-controlled browser session | Pilot a paired PC session that the person can view and control from mobile, including manual scrolling; show connection and pause state. Let the person explicitly select any material for review. | No remote session or paired device exists yet. Do not silently capture or import viewed content. |
| Permitted agent browser tasks | Pilot one bounded read-only task on a paired user computer; record selected site, operation, and source snapshot. | No browser executor exists yet; supported access and login challenges are destination-specific. |
| LinkedIn agent research | Implement task-scoped navigation, automatic scrolling, and goal-relevant candidate extraction from a selected signed-in session. Show exact source URL, excerpt, capture time, uncertainty, and review controls. | Local browser acquisition can be built with synthetic pages now. Obtain LinkedIn authorization and finish account connection, server-scoped dispatch, and live acceptance before enabling live runs. No automatic outreach. |
| Boardy | Prototype a founder-approved exact email request and response review, if desired. | [Boardy documents an agent-to-email route](https://www.boardy.ai/agents); no direct network API was verified. |
| Civic and political work | Choose one jurisdiction and public official sources for a sourced issue/constituency brief. | Private casework and outreach require separate scoped access and approval. |

## Source intelligence build sequence

The first local slice is one selected-company site scout. It is not a broad
crawl or an investor list. Its hosted and live-source acceptance is open.

1. **Scout a selected site — local implementation:** From a discovery result or user-entered URL,
   identify the organization and let the person approve one exact host. Follow at
   most one link hop and fetch up to five relevant public pages, prioritizing
   About, Team, Portfolio or Investment Criteria, Contact, and News or Events.
   Recheck DNS, address, redirect, response type, size, and time for every page.
   Keep a page-level URL, title, captured text, time, digest, and version.
   Preserve contact and event sections that the current 4,000-character
   single-page summary drops. Show fetch failures and partial results honestly.
   Stage fetches as recoverable jobs or leases so cancellation and an
   unexpected reader failure do not strand a `fetching` row; bound requests
   per project, account, and host as the scout expands across pages.
2. **Review and resolve — page review implemented, matching open:** Show a compact manifest of fetched pages. The person can currently accept or dismiss whole pages for this project; exact passage selection is still open. Disambiguate
   company names, people, roles, and similarly named organizations before
   joining facts; allow correction. A fetched page remains candidate material
   until accepted. Search snippets and browser excerpts remain candidates.
3. **Create a target dossier — next build:** Extract mandate or activity, professional
   interests, current role, recent signals, published business contact routes,
   and possible intermediary routes. Store each factual claim with its exact
   source passage and version. Validate that the passage supports the specific
   claim; merely finding the quote in the source is insufficient. Published
   contacts, inferred paths, and unknown routes have separate states, and a
   person reviews a route before it can feed an outreach draft. Keep unknown
   fields empty and conflicts visible.
   Generate one or two goal-specific message angles as labeled suggestions,
   with the evidence used to suggest them. Do not invent personal preferences,
   private contact details, mutual relationships, or a full list to meet a
   target count.
4. **Show an actionable visual result.** Return three to five cards when the
   evidence supports them. Each card shows Fit, Why now, Route, Opening angle,
   confidence, and a one-tap evidence view. A route map can show direct,
   intermediary, and in-person paths; a public-figure route may go through an
   office, team, event, association, board, or evidenced mutual contact.
   Offer one next decision: deeper research, save route, or review an exact
   draft. The Researcher never sends outreach automatically.
5. **Expand sources in order of value.** Add official registries and filings,
   investment portfolios and announcements, interviews and event programs;
   then user-selected contacts, correspondence, calendar, and CRM for warm
   paths; then authorized, task-scoped browser/social and network sources.
   Treat Boardy as a possible introduction route after its actual agent
   interface is verified. Record each source's scope and limitations in the
   task, not as a first-use connector wall.

The first slice is accepted when a local four-page synthetic site produces a
reviewable company card with an exact mandate passage and a real published
contact or event route, and a person can finish the flow without reading a
long page. Direct API and Worker tests must cover wrong project, revoked
grant or source, same-name target mix-up, blocked redirect or internal address,
page truncation, an unrelated valid quote attached to a fabricated contact,
burst fetching, duplicate request, cancellation during fetch, late output,
and source change invalidating the card and draft. Browser checks cover
selecting a target, reviewing pages, inspecting evidence, and choosing a next
action. Hosted and live-source quality are separate acceptance checks.

## Executor build sequence

1. **Direct APIs first:** finish read-only Google OAuth acceptance and
   reviewed public-web discovery. Show connected, disconnected, and selected
   resource state at the task, with no first-use setup wall.
2. **Shared task contract:** add executor target (cloud API, user device, or
   dedicated cloud computer), exact account/project/tool/source scope,
   idempotency key, lease epoch, heartbeat, bounded result, and cancellation
   fence. Keep cloud SQL authoritative. The existing Worker coordinates cloud
   jobs but cannot drive a person's PC today.
3. **User-PC companion pilot:** pair and revoke one Windows device; have it
   connect outward to the cloud coordinator. First let the person view and
   control their own browser session from mobile without automatic collection.
   Then execute one synthetic, read-only browser task on an explicitly selected
   permitted site. Keep browser session credentials local, bind device
   authentication, and limit
   each task to its approved domain and operation. The user completes
   login/MFA challenges. From mobile, show online, paused,
   waiting for approval, running, failed, and completed states; test sleep,
   disconnect, duplicate dispatch, wrong account/project/device, and
   revocation during a run. Do not claim 24/7 when the PC is off.
   The LinkedIn task must show the selected account, goal/query, allowed
   read/scroll/extract operations, page/scroll/time/item limits, and exact
   approval before dispatch. Extracted records are unverified candidates;
   the founder reviews them before they become project evidence.
4. **Optional dedicated computer:** use the same executor protocol in one
   isolated per-user Azure computer. Show runtime and availability before
   enablement; no VM is provisioned in the current dev scope.
5. **External actions:** add email, introductions, outreach, or browser writes
   only with exact content approval and recovery after uncertain outcomes.
   Website automation remains subject to each site's permitted use.

## Current acceptance gaps

- The latest account-owned mission opens in the local UI with a New goal
  action. The local Chief browser journey covers return, Researcher work,
  source review, and delegation. Hosted dev and cross-account acceptance of
  returning-user access, compact plan review, blockers, and one next action
  remain open.
- Chief planning recovery and a complete saved-conversation retry need hosted
  dev acceptance. The API must report a failed plan honestly and preserve the
  founder's words without requiring re-entry.
- The Researcher can use selected accepted website summaries in local
  deterministic runs. Public discovery and its website-review handoff pass a
  local synthetic browser journey; investor evidence review and a complete live
  Foundry and hosted research run remain open. The configured model's web-search
  capability must be checked in dev. Cancellation fences late output but does
  not interrupt an in-flight provider request. Its legacy one-page extraction
  can discard footer, form, and later-page contact information, and truncates
  text at 4,000 characters. The separate site scout now keeps relevant text
  and published contact links across up to five pages, with whole-page review;
  those findings do not yet feed a goal-specific Researcher dossier. No person
  disambiguation, route map, or verified warm-introduction graph exists yet.
- Voice currently yields editable transcription, not a real-time call. Google
  read-only connections need operator OAuth setup and live account acceptance;
  both remain optional to goal intake.
- Today includes current-access projections of the latest selected-source
  Researcher and website scout runs per project. It is not a full mission ledger or public
  discovery flow. Project Communications remains separate. Result-driven
  replanning and data, operations, and software agents remain open.
- Direct checks remain for membership removal, interrupted Worker recovery,
  in-flight provider cancellation, and concurrent watch cleanup. Keep local
  synthetic, hosted dev, and live-provider evidence distinct.
- LinkedIn auto-scroll acquisition needs the paired-device task contract,
  server authority checks before each action and result commit, cancellation
  fencing, candidate review, and live authorization. A local acquisition
  kernel alone is not a connected agent or a hosted run.

## Next verification

Run repository verification, dev/prod Bicep compilation, and the remaining
synthetic SQL-backed browser suites. Recheck the Chief browser suite after
mission or Researcher changes. Check direct API paths for wrong
workspace/project, revoked
grant/source, stale version, duplicate request, concurrent cancellation, and
late Worker output.
Record exact results in the delivery response or CI run, not as permanent
dated entries here. Live provider and Azure checks need authorized access;
keep them distinct from local fixture evidence.
