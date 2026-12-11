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
- Preserve the existing Communications privacy, clearance, approval, and
  exact-version handoff rules. No direct publication.

## Screen model

~~~text
Home     [ Describe your goal                         🎙 Speak ]
Plan     [ Outcome ]  [ Researcher ]  [ Human task ]  [ Start team ]
Today    [ Working ]  [ Needs you ]  [ Ready ]
Project  [ Activity ] [ Results ] [ Sources ] [ Communications ]
~~~

Home, Today, and a decision inbox are the primary navigation. Project detail
holds advanced controls. Show agent activity as a small visual timeline with
clear labels; color or animation alone never communicates status.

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

1. **Goal-first home.** Make speaking visible without opening a disclosure.
   Limit follow-up to what is needed for an executable first plan. Defer profile,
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
4. **Today redesign.** One compact card per goal or project: outcome, current
   worker, progress, next action, blocker, and last update. Put source controls,
   watch history, assignment forms, and Communications inside project views.
   Keep the same status available to keyboard and screen-reader users.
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
- **Project Communications:** reuse the existing private insight, specific
  excerpt clearance, evidence checks, immutable approval, and deliberate
  handoff inside a project.

### P2 — Validation and delivery

- Exercise the same mission/task model with Tejomay fundraising, Shuddhilok
  operations, and a scoped software task. They are acceptance examples, not
  hardcoded tenants or flows.
- Measure time to first useful artifact, completed goal steps, correction rate,
  unsupported claims, founder interventions, and task recovery. Targets are
  hypotheses until people actually try the product.
- Verify local synthetic journeys, direct API boundaries, migrations, Azure
  configuration, and authorized live integrations separately. A passing local
  fixture is not a live-provider or hosted release check.

## Current implementation boundary

The repository has Chief voice/text intake, reviewable project proposals, SQL
projects and grants, human delegation, a compact Today view of decisions and
human assignments, selected project detail, selected private and website
context, accepted-summary research scans, opt-in website watches, and the
existing Communications capability. These are foundations for the core journey.
Autonomous specialist execution, public source discovery and analysis,
run-aware Today progress, result-driven replanning, project Communications
integration, and full release verification remain to be delivered.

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
