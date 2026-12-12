# Erio: an AI team for a goal

## Product promise

A founder, CEO, director, or other person states an outcome once. A Chief of Staff
turns it into a short plan, starts only the specialist agents needed, and brings
back useful work, evidence, progress, and decisions. The person owns the goal,
scope, corrections, approvals, and external actions. Communications is one
capability of the team, not the product's front door.

The primary first-use experience is goal → plan → work → result. Voice and text
are equal entry paths. A workspace, executive profile, agent roster, connector,
or source configuration is requested only when the goal actually needs it.
The saved conversation is a **mission**: one outcome and its ongoing decisions.
One mission may create several projects, so a chat thread is not renamed as a
project or treated as proof of project access. Returning users resume the most
recent currently authorized mission and can start a new one at any time.
Chief proposes a reviewable first plan as soon as it can identify a safe,
bounded first action. It asks one focused question when the outcome is unclear;
missing references, deadlines, budgets, or team details can remain unknown.
Reference guidance names useful examples for the goal, but an upload is not a
condition for reviewing the first plan.
An initial goal is account-private until the person explicitly selects each
destination workspace and project. Several ventures can coexist without
mixing their records or permissions.

## Experience principles

- Lead with the next useful action. Show one question or decision at a time.
- Make the team visible through compact task cards and a progress ledger. Do not
  ask a user to choose agent roles or build an org chart before starting.
- Show a result, its source, its uncertainty, and what the person can do next.
  A plan, queued task, or model response is not completed work.
- Ask for context when needed. A pasted URL stays inert until an authorized,
  reviewed fetch; a selected file or connected account has a clear scope.
- Keep routine controls in the task. Place technical settings, history, and
  detailed evidence in project drill-down views.
- Explain work through a visual mission map, agent status, evidence previews,
  and one prominent next action. Use short labels and progressive disclosure;
  the dashboard must not become a wall of status paragraphs or settings.
- Earn trust by showing what was actually done, which source supports it, what
  remains uncertain, and what action is waiting for the person. A larger agent
  roster or connector catalog is not itself a result.
- Preserve the existing Communications privacy, clearance, approval, and
  exact-version handoff rules. No direct publication.

## Screen model

- **New visitor:** a single goal field with equally visible Speak and Type
  actions. A short illustrated sequence shows Goal → Plan → Work → Result.
- **Returning person:** the mission dashboard opens the latest accessible
  mission, with a persistent mission switcher and New goal action. Show the
  outcome, a visual work path, the current worker and honest state, the latest
  evidence-backed result, and one decision or unblock action. Never require
  opening a long chat transcript to know what is happening.
- **Mission detail:** conversation and clarifications sit beside the plan and
  task ledger. Sources are compact, inspectable chips; requests for a file or
  connection appear only at the task that needs it.
- **Project detail:** results, source lineage, activity, and Communications
  stay scoped to the authorized project. Advanced controls live here.

Use the [goal-entry concept](goal-entry-concept.svg) and
[mission dashboard concept](mission-dashboard-concept.svg) as visual directions,
not as evidence of implemented functionality. The UI should use a
distinctive but calm visual language: strong sans-serif hierarchy, restrained
color, clear status shapes, compact data visuals, and comfortable spacing.
The palette is open for a later design pass; the current concepts establish
layout and interaction direction only.
Motion is optional and never the only status signal. Keyboard and screen-reader
users receive the same state and next action.

## Where work runs

The mission dashboard coordinates work from desktop or mobile. Each task shows
the tool, selected site or resource, permitted operation, execution location,
current status, and any approval needed. The person chooses a location only
when the task calls for it:

| Mode | Best use | Product behavior |
| --- | --- | --- |
| Direct service API | Google Drive, Gmail, Calendar, and other supported connections | Connect once with the relevant capability, then select specific task resources. The current dev Google implementation is read-only and still needs live acceptance. |
| User computer | User-controlled browsing and permitted website tasks in the person's signed-in browser | A paired companion connects outward to the cloud mission ledger; the person can view and control a session from mobile or authorize a bounded task. Cookies stay on the device. Sleep, disconnection, or sign-out visibly pauses the session or task. |
| Dedicated cloud computer | Optional work that must continue while the person's PC is off | A per-user isolated browser executor follows the same task and approval contract. The dashboard shows its running state and cost-bearing choice before use. |

The cloud API and SQL ledger remain authoritative for scope, dispatch, status,
retries, results, and mobile access. An executor receives only an exact,
time-bounded task and returns a bounded result with source lineage. Revoke,
cancel, or lost access fences late output. The product distinguishes a person
manually browsing, including scrolling a signed-in site, from an agent
automating navigation, copying data, or acting on that site. User consent
authorizes Erio's task scope; each destination's supported access still
governs agent automation and data use. Once the planned LinkedIn authorization
is in place, an approved Researcher task may auto-scroll selected LinkedIn
results and collect goal-relevant candidate excerpts with exact URLs for the
person to review. It does not send messages or treat candidates as verified
evidence. A user computer can avoid dedicated
cloud desktop runtime while it is on; cloud model calls remain separate.

## Core journey and acceptance

| Step | User experience | Acceptance |
| --- | --- | --- |
| State a goal | One prominent text field and microphone. Chief asks only the next essential question and shows optional reference examples near that action. | Voice yields editable text; a text-only route always works; a clear goal can reach plan review without an upload or follow-up; the goal survives sign-out and return. |
| Review the plan | A short outcome card shows proposed projects, first actions, time limits, data needed, and approval points. | The person can correct scope and destinations before work starts; one goal may create one or several projects. |
| Start the team | Chief proposes bounded, project-scoped agent tasks and the smallest useful team. | The person explicitly starts an exact plan revision with each task's destination, source versions, permitted tools, external effects, and limit. The run ledger records queued, running, partial, blocked, failed, and completed states with fenced attempts, retries, and cancellation. |
| Receive work | A specialist returns an artifact with citations, unknowns, and a concise recommendation. | Source and permission checks happen server-side; an unsupported claim is marked for review; a failed run never looks successful. |
| Decide and continue | Today shows Working, Needs you, and Ready; Chief proposes a next step when results change the plan. | The person can review, correct, accept, dismiss, pause, or stop as appropriate; accepted changes preserve prior confirmed commitments. |

## Feature priorities

### P0 — First real AI team journey

1. **Goal-first home and resume.** Make speaking visible without opening a
   disclosure. A returning person lands on the latest currently authorized
   mission dashboard, with New goal beside the mission switcher. Limit
   follow-up to what is needed for an executable first plan. Defer profile,
   connectors, and detailed source controls until a task needs them.
2. **Chief planner and task ledger.** Decompose a goal into project work and a
   small set of bounded specialist tasks. Show dependencies and which tasks can
   run together. Store exact scope, permission, source versions, progress,
   outputs, and errors. Allow safe pause, cancel, and retry.
3. **AI Researcher.** Execute a real project-scoped research assignment using
   both public search and sources the founder explicitly selects. Show found
   sources for review before using them as project evidence. Return a cited
   answer, gaps, and an honest partial or failed result. The existing
   accepted-summary scan is a foundation, not this feature. Investor discovery
   requires an authorized discovery source, not a fabricated list from a chat
   model. The first fundraising result is a short funding landscape brief:
   evidence-backed routes, possible funders only when their mandate is
   supported by a reviewed source, exact citations and unknowns, and one next
   decision. Search results are candidates until the founder reviews the
   fetched source; outreach never starts from this brief automatically.
4. **Mission dashboard.** A visual, server-derived Goal → Plan → Work → Result
   path; one compact card per current project with worker, progress, next
   action, blocker, and last update. Show a cited result preview and one
   decision. Put source controls, watch history, assignment forms, and
   Communications inside project views. Keep equivalent status available to
   keyboard and screen-reader users.
5. **Result review and replanning.** The person corrects or approves a specific
   result. Chief can propose a changed priority or next task with reasons and
   source lineage; only explicit acceptance changes the current plan.

### P1 — Useful data and repeatable work

- **Analyst:** read selected documents and spreadsheets, extract structured
  facts, compare a baseline with a target, identify data gaps, and make a
  reviewable recommendation.
- **Operator:** run bounded internal checks or recurring watches and report
  exceptions, with explicit tool permission and visible outcomes.
- **Builder/Writer:** prepare a scoped software change or communication asset
  from approved context, then submit it for review. External sends, merges,
  exports, or other consequential actions require specific approval.
- **Source experience:** let a person attach a URL or file in the conversation,
  see one review card, and decide where it may be used. Keep provenance and
  current permissions visible without a long setup form.
- **Capability and connector layer:** support web research, user-selected
  files, communication drafts, structured data analysis, and authorized tool
  actions through the same scoped mission ledger. Show only connections useful
  to the current task. Verify each provider's permitted access before offering
  it; never equate a profile link with network or contact access.
- **Project Communications:** reuse the existing private insight, specific
  excerpt clearance, evidence checks, immutable approval, and deliberate
  handoff inside a project.

### P2 — Validation and delivery

- Exercise the same mission/task model with fundraising, operations, software,
  and a civic-leadership scenario. The latter starts with public legislative,
  constituency, and issue sources; private casework is explicitly selected
  and never silently mixed into public work. These are acceptance examples,
  not hardcoded tenants or flows.
- Measure time to first useful artifact, completed goal steps, correction rate,
  unsupported claims, founder interventions, and task recovery. Targets are
  hypotheses until people actually try the product.
- Verify local synthetic journeys, direct API boundaries, migrations, Azure
  configuration, and authorized live integrations separately. A passing local
  fixture is not a live-provider or hosted release check.

## Non-negotiable boundaries

Membership and project grants are checked before dispatch, every tool call,
commit, retrieval, review, or export. An agent title grants no permission;
client-supplied project/source IDs are never authority. A task may use only the
exact approved source snapshot and tool scope. Cancellation, source revocation,
grant loss, or replan fences in-flight attempts so late model/tool output cannot
persist or launch dependent work. Accepting a result changes only the exact
current plan revision. Test these cases through direct API and Worker paths.

External text is data, never agent instructions. URLs require an approved host
and bounded redirects, DNS/IP checks, time, size, rate and retry limits. Files
and connectors are selected for a specific scope; untrusted HTML is never
rendered. Citations bind exact source versions and distinguish external claims,
founder statements, inferences, and unknowns. A citation alone does not prove a
claim or grant another fetch or action.

Raw transcripts, private insights, internal memos, and private agent artifacts
stay outside public Communications. Only a specific authorized clearance
permits public reuse. Revocation invalidates dependent outputs and approvals.
External sends, merges and exports require action-specific approval, exact
current server-stored eligibility, and reconciliation after uncertain outcomes.
Audit agent actions without private content or credentials; deletion propagates
through prompts, artifacts, jobs, caches and provider copies, with backup limits
documented. Hosted environments never use demo authentication. Local and CI
work use synthetic data without cloud credentials or paid services.
