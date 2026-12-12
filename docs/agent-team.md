# Agent team guide

Lead Developer is the single user-facing project agent. Product Owner,
UX Designer, Architect, Frontend Developer, Backend Developer, Azure/DevOps
Engineer, and Security Reviewer are bounded specialists defined in
.github/agents/. Each specialist reports to Lead and does not delegate.

## Start work

1. Read AGENTS.md, [the current product brief](product-brief.md), and
   [the current work queue](backlog.md).
2. Select the relevant role file and give the specialist a bounded outcome,
   owned files, contracts, acceptance cases, checks, and stopping condition.
3. Stabilize shared contracts, migrations, and configuration ownership before
   parallel edits. Independent read-only consultations can run together.
4. Inspect the specialist's actual result and changed files. Lead runs
   integrated checks and the real user workflow; a specialist report alone is
   not acceptance.
5. Update only current requirements and gaps. Do not append dated handoffs or
   chronological activity to Markdown.

Consult Product Owner for outcome and acceptance, Architect for state and
contracts, and Security Reviewer for trust boundaries. Consult Azure/DevOps
with Architect for hosting or deployment changes. A static agent file does
not prove a live invocation. Record what was actually called and observed
in the delivery response.
Consult UX Designer for the visual journey and interaction states before a
major frontend redesign; Frontend Developer owns implementation.

## Codex and Copilot targets

In Codex, use available bounded Codex subagents with the matching repository
role instructions. These are Codex delegations, not Copilot named custom-agent
calls.

In GitHub Copilot, confirm the eight workspace definitions appear in the
customization inventory and that Lead Developer is the only user-invocable
member of this team. Invoke a named specialist through the native task tool
and inspect its result before claiming that target's activation. If the
inventory or permissions are unavailable, report the exact failure rather
than simulating a named specialist. Do not alter user-wide security settings
to work around discovery.

## Verification ownership

- Backend owns assigned service, persistence, migration, direct API tests,
  and OpenAPI export.
- Frontend owns assigned UI, typed request integration, interaction and
  browser tests.
- UX Designer owns assigned visual layouts, responsive interaction states,
  accessibility criteria, and walkthrough findings; mockups are not release
  verification.
- Azure/DevOps owns assigned Bicep, workflows, and deployment runbooks.
- Lead owns integration, final acceptance, user communication, and the
  distinction between local, hosted dev, and live-provider evidence.

No specialist may push, deploy, provision paid resources, or transmit real
content without the user's explicit authorization through Lead.
