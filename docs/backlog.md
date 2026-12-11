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
  website review, bounded project Researcher runs, and recurring website
  watches have local implementations.
- Today has compact decision and human-assignment cards; Projects opens one
  freshly authorized project detail at a time.
- Communications retains its private insight, excerpt clearance, evidence,
  approval, and deliberate export workflows.
- Bicep, dev GitHub Actions, a local Worker, synthetic tests, and an existing
  Azure dev setup are present. Their presence does not establish a current
  hosted release.

## Build next, in order

1. **One real AI team path:** a founder starts a bounded project Researcher,
   sees durable progress, and reviews a cited artifact or an honest partial or
   failed result. Combine reviewed public-search sources with explicitly
   selected founder sources. Use actual model/tool execution; deterministic
   local behavior remains available for tests.
2. **Run-aware Today:** derive Working, Needs you, and Ready, one next action,
   and a last update from current server-side assignment, decision, and agent
   run state. Keep detailed tools in the selected project view.
3. **Result-driven replanning:** Chief proposes a priority or next-task change
   from a reviewed result; the founder corrects, accepts, or dismisses it.
4. **Data work:** selected document and spreadsheet analysis, bounded
   operations checks, and scoped software work on the same mission/run model.
5. **Project Communications:** make the existing editorial workflow an
   authorized project capability without weakening its clearance or approval
   rules.
6. **Scenario acceptance and release:** exercise fundraising, operations, and
   software scenarios; then verify migrations, recovery, boundaries, dev
   deployment, and live integrations with authorization.

## Current acceptance gaps

- Hosted Chief planning still needs acceptance after a model proposal was
  rejected for `firstAssignment` text; an earlier attempt rejected a decision
  option ID. The Foundry adapter now bounds the reviewable task heading and
  assigns stable internal option IDs. Other rejected proposals get one
  validation-aware model retry before the API reports failure. Local provider
  and SQL-backed retry tests pass. A new dev deployment and retry of the saved
  conversation are still required; no hosted recovery is yet verified.
- Project Researcher runs now produce a cited artifact or an honest partial or
  failed result from selected accepted summaries. Local deterministic behavior
  is synthetic; live Foundry and hosted behavior remain unverified. The
  Researcher does not discover investors or fetch new sources, and its claims
  remain unverified until human review. The existing dev model's Responses
  `web_search` capability has not been checked; public search and exact URL
  review are not implemented. Cancellation fences late output but does not
  yet interrupt an in-flight provider call.
- Voice is transcription into editable text, not a real-time spoken call.
- Google connections require separate operator OAuth setup and have not been
  accepted through a live account flow. They are optional to goal intake.
- Today currently summarizes only decisions and human assignments. Researcher
  runs and watch checks require project detail; no run-aware server projection
  or activity timestamp is available in Today yet. Project Communications is
  still in its separate workspace section.
- Result-driven replanning, data/operations/software agents, and project
  Communications are not complete.
- Researcher source, grant, cancellation, and late-result fences have direct
  SQL-backed coverage; membership-removal and interrupted-worker recovery still
  need direct checks. Verify cancellation of an in-flight provider request.
  Concurrent watch cleanup paths also need race checks before release claims.

## Next verification

After the next backend integration, rerun repository verification, dev/prod
Bicep compilation, and the full synthetic SQL-backed browser suite. Check
direct API paths for wrong workspace/project, revoked grant/source, stale
version, duplicate request, concurrent cancellation, and late Worker output.
Record exact results in the delivery response or CI run, not as permanent
dated entries here. Live provider and Azure checks need authorized access;
keep them distinct from local fixture evidence.
