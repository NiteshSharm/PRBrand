# Activate and verify the agent team

## Codex runtime for the founder AI team pivot

The `.github/agents/` files remain the repository role definitions and Copilot
custom-agent configuration. In Codex, Lead Developer uses bounded Codex
subagents with those role instructions and reports their actual calls/results.
That does not verify Copilot's named custom-agent inventory. Do not require a
VS Code chat restart to continue Codex delivery. The Copilot-specific steps
below remain for sessions using that target.

## Configuration

Seven workspace agents live in [the agent directory](../.github/agents/):

| Agent | Project picker | Tools | Delegates |
| --- | --- | --- | --- |
| Lead Developer | Visible | read, search, edit, execute, agent, web, todo | Yes |
| Product Owner | Hidden | read, search | No |
| Architect | Hidden | read, search, web | No |
| Frontend Developer | Hidden | read, search, edit, execute | No |
| Backend Developer | Hidden | read, search, edit, execute, web | No |
| Azure/DevOps Engineer | Hidden | read, search, edit, execute, web | No |
| Security Reviewer | Hidden | read, search | No |

This controls these seven project agents, not visibility of built-in, organization,
or personal agents. All specialists have `disable-model-invocation: false`.
Lead Developer has it set to `true` to avoid invoking the coordinator as a worker.
No Local-only `agents` allowlist or handoffs are configured. Models inherit the
session/harness defaults.

## Fresh-chat handoff

1. Keep this workspace (`C:\AIPRBuilder`) open in VS Code.
2. Open a **new chat** and choose **Copilot** in the session target/harness control,
   not the deprecated Local harness.
3. Run **Chat: Open Customizations** from the Command Palette, then open **Agents**.
   Confirm all seven workspace definitions appear without file errors. Inspect the
   source location so similarly named personal agents are not mistaken for these.
4. Select **Lead Developer** in the new chat's agent picker. Only Lead Developer
   among these seven should be selectable; hidden specialists remain available for
   model invocation. Do not select or unhide a specialist as a workaround.
5. Send the prompt below. Inspect the subagent activity and returned result before
   accepting activation as verified. If necessary use **Developer: Reload Window**
   once, then start another fresh Copilot chat and repeat the inventory check.

```text
Resume this project's delivery as Lead Developer. Read AGENTS.md,
docs/product-brief.md, docs/backlog.md, and docs/decisions.md.

Use the Founder AI Team pivot now saved in docs/product-brief.md. Preserve
existing Communications records, routes, privacy rules, and the SQL Server stack.

Confirm all six specialists are in the live named delegation inventory, including
Azure/DevOps Engineer. First invoke workspace Product Owner as an actual named
subagent for the Chief of Staff outcome, Milestone 1 slice, and observable
acceptance criteria. Verify the returned result and actual read-only tool activity.
Do not simulate roles or substitute built-ins. If a required custom agent is
unavailable, report the exact inventory/error and stop product implementation.

Consult Architect and Security Reviewer independently/in parallel, and obtain an
actual named Azure/DevOps Engineer result for delivery compatibility. Synthesize
contracts and explicit implementation ownership.
Delegate disjoint frontend, backend, and infra/workflow work only with stable
contracts and one owner per migration/contract/shared configuration file.

Verify Milestone 0, then deliver SQL Server-backed text intake, two projects,
first assignments, and Today. Continue through the remaining pivot milestones.
Integrate actual diffs,
run builds/types/tests/browser checks and available Bicep/workflow validation,
obtain product/architecture/security acceptance, fix/recheck blockers, and update
the backlog/decisions. Use synthetic deterministic local/CI providers.

Prepare Azure/GitHub configuration but obtain authorization before remote repository
creation, pushing, paid provisioning, external deployment, real-content transfer,
or live customer-account integration tests. No direct publishing. Continue
independent local work when credentials are missing and label live paths unverified.
```

## Evidence required

- Files found in the default agent directory and statically valid frontmatter are
  configuration checks, not proof of runtime discovery.
- Runtime discovery requires the Copilot customization inventory to list the
  definitions, with no file errors and the intended visibility.
- Delegation requires an actual native `task` call selecting the discovered Product
  Owner custom agent and a returned result. A prompt asking a generic worker to
  pretend to be Product Owner, or creating a nested chat, does not pass.
- Inspect effective tools: Product Owner, Architect, and Security Reviewer must
  have no edit/execute/delegation capabilities. Implementers must have no onward
  delegation. Tool configuration must be checked, not assumed from role prose.
- Record which checks passed, the actual call/result, and any gaps in the backlog.
  Do not claim that any specialist participated before receiving its result.

## If activation is blocked

Historical Copilot session (2026-11-30): all six specialists appeared in the
native task inventory and four named read-only consultations returned. This
does not verify a future Copilot session or the current Codex runtime.

Historical bootstrap: only built-ins were initially exposed; later five specialists
appeared but not the newly added Azure/DevOps Engineer. Three earlier attempts
were interrupted and cannot be credited. If a future session has stale discovery,
use the fresh-chat procedure above. This chat has no supported custom-agent reload action.
The SDK extension reload tool reloads SDK extensions, not workspace custom agents;
it is not a solution to this inventory boundary.

No installation setting or organization-policy blocker has been established.
If the fresh chat still cannot invoke a listed specialist, capture the actual
error and tool inventory, confirm Copilot harness/workspace and tool permissions,
and report any explicit policy denial. Do not assume a Local subagent setting
controls Copilot, alter user-wide security settings, or bypass organization policy.
Continue independent documentation/configuration only; leave product work gated.

## Reference and inspection baseline

Historical bootstrap inspection on 2026-11-30 (superseded by current repository
and baseline evidence in `docs/backlog.md`):

- Original bootstrap: empty workspace, no project Git metadata or existing
  instruction/agent files. The repository now has the app, tests, CI and Git.
- VS Code 1.147.0, bundled GitHub Copilot extension 0.75.0.
- Installed agent-host code reads `name`, `description`, `tools`,
  `user-invocable`, and `disable-model-invocation`, and maps invocation visibility
  to the SDK custom-agent configuration.
- No matching delegation override was found in the inspected user VS Code
  settings. This is not an exhaustive organization-policy audit.
- SQL Server is the required database, not PostgreSQL or SQLite. Current
  toolchain, local, Bicep and live read-only results are in `docs/backlog.md`.

Official references:

- [Custom agent file reference](https://code.visualstudio.com/docs/agents/reference/custom-agent-file-reference)
- [Custom agent creation and verification](https://code.visualstudio.com/docs/agent-customization/custom-agents)
- [Named subagents in Copilot](https://code.visualstudio.com/docs/agents/run/subagents)

The Copilot `agent` tool alias enables native `task` delegation. Read/search/edit/
execute/web/todo are documented aliases. Do not copy Local `agents` or
`agent/runSubagent` configuration into this team.
