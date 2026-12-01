# Hosting decision and authorization gates

Status: **dev Bicep authored and compiled locally; not provisioned or live-verified**
(2026-12-01). See [the dev runbook](../infra/README.md).
This records D006's agreement between Architect and Azure/DevOps. The original
assignment prepared local verification and build artifacts only. Dev Bicep and
packaging have since been added, but there is no authorized subscription, region,
budget, identity registration, model deployment, `azure.yaml`, deployment
workflow, preview environment, or provisioned cloud resource.

## One coherent preferred topology

- One externally accessible Azure Container Apps (ACA) Consumption app serves the
  built React/Vite assets and ASP.NET Core API/cookie-OIDC BFF on one HTTPS origin.
  Packaging those two outputs into a Linux image is **future work**; the current
  API must not be assumed to serve the frontend artifact already.
- A separate `Erio.Worker` image runs finite scheduled/event-driven ACA Jobs in
  the same environment. Jobs consume durable Azure Storage Queue messages;
  SQL is the authoritative job/outbox/idempotency/reconciliation ledger. Jobs have
  no public ingress. An unimplemented worker is not included in an artifact.
- Azure SQL Database, initially evaluate General Purpose serverless for an
  intermittent pilot. Confirm workload/latency and pause eligibility before
  choosing it over provisioned compute. Use the EF Core SQL Server provider.
- Private audio Blob containers; separate containers for provider results and
  persistent ASP.NET Data Protection keys where needed. Blob SDK access, not a
  presumed Blob filesystem mount. Container-local storage is ephemeral.
- Separate managed identities for API, worker, migration runner, and deletion
  maintenance. Key Vault holds only unavoidable secrets/certificates or encryption
  keys. Prefer identity-based SQL/Storage/Speech/model access where the selected
  endpoint supports it. No storage account keys in application configuration.
- Azure Monitor/Application Insights and a deliberately retained Log Analytics
  workspace receive content-free telemetry. Retention and daily volume are budget
  inputs, not unlimited defaults.

Development, staging, and production must have isolated databases, queues, blob
containers/accounts, identities, cookie key rings, and provider credentials.
Hosted development is still hosted: **no demo authentication or synthetic-login
fallback**. A later authorized, parameterized Bicep assignment must encode this
design and validate it before any readiness claim.

## Alternatives compared before provisioning

Pilot sizing below is a **planning scenario, not measured usage or a commitment**:
1-3 workspaces, 2-10 executives, 10-50 draft requests/day, 0-20 audio jobs/day
(up to 30 minutes of audio each), and bounded hourly source checks. Obtain actual
concurrency, latency, retention, audio-duration and token forecasts from Lead.

| Choice | Idle cost / execution model | Operational tradeoff and decision |
| --- | --- | --- |
| ACA Consumption web/API | HTTP service; replicas may scale to zero. Running minimum replicas can have idle or active charges. Request and dependent-service meters remain relevant. | Preferred for intermittent demand and a common container/identity/networking model with Jobs. Cold starts, SQL resume, persistent cookie keys and revision health/traffic control need explicit testing. A warm minimum replica is a paid latency decision. |
| App Service dedicated plan | Long-running web host; allocated plan VMs are billed even when application traffic stops. Multiple apps can share plan capacity. | Simpler established web hosting/slots, but the pilot has no already-paid spare plan. Not selected for an idle-heavy pilot; reconsider for sustained traffic or a team preference for App Service operations. Free/shared tiers are not the assumed private-networked production design. |
| ACA Jobs | Finite containers, manually started, UTC cron scheduled, or event-triggered. Consumption executions accrue active compute charges while running, not between completed executions. | Preferred for the same worker image/libraries and environment as the API. Configure execution timeout, concurrency, replica retry limit and queue visibility together. The scaler is not an exactly-once message processor. Long audio duration is not itself a guaranteed job execution duration. |
| Azure Functions | Trigger/binding programming model; Flex Consumption can scale down, while always-ready/Premium/dedicated capacity changes idle cost. Execution limits and networking depend on plan. | Valid alternative for small trigger-centric work and managed bindings. Rejected for now to avoid a second host/programming model and plan-specific timeout behavior. Do not equate Functions-on-ACA with finite ACA Jobs. Revisit when measured trigger volume or binding benefits justify it. |

ACA is not universally cheaper. Private endpoints, virtual networking, logging,
registry, SQL, backup storage and provider usage may dominate a small pilot.
Scheduled polling and database-touching health checks can eliminate SQL idle
periods. Benchmark total cost and cold-start/resume latency, not just HTTP compute.

## SQL Server-compatible options and licensing

| Option | Assumption / suitability |
| --- | --- |
| Azure SQL Database General Purpose serverless | Preferred option to evaluate: automatic compute scaling and eligible auto-pause/resume suit intermittent demand. A running database has minimum compute/memory billing; a paused database still incurs storage/backup costs. Connections, features and background activity can prevent pausing. Allow transient resume retries without blindly replaying external effects. |
| Azure SQL Database provisioned | Prefer when predictable latency or regular sustained activity makes resume/cache trimming unacceptable. Allocated compute is billed without relying on idle pauses. Compare a small vCore configuration and applicable DTU options using the same storage/backup/availability assumptions. No SKU or price is selected. |
| Azure SQL elastic pool | Reassess if multiple independently managed databases justify shared capacity. One pilot application database does not establish a pool saving. |
| Azure SQL Managed Instance | SQL Server instance-level compatibility can justify it if the application needs those features. No such dependency is established; its capacity/networking/operations are not justified for this slice. |
| SQL Server on an Azure VM | Greatest instance/OS control, but patching, HA, backups, security and licensing are our responsibility. Not selected for this pilot. |

Azure SQL is SQL Server-compatible, not a guarantee of every on-premises feature.
Backend must test migrations, transaction/locking/concurrency behavior and the
chosen compatibility level against Azure SQL before release. LocalDB is
development/test only, not production hosting or evidence of Azure SQL validation.
Assume **license-included** Azure SQL pricing. Azure Hybrid Benefit requires
separately verified eligible licenses; neither a developer installation nor
LocalDB proves production SQL Server license entitlement. No license purchase is
authorized.

## Networking, identity and regional prerequisites

The target network design is public HTTPS ingress only for the BFF, with private
SQL/Blob/Queue/Key Vault connectivity and public data-plane access disabled after
private routing/DNS is proven. Provider private connectivity depends on the exact
Speech/Foundry endpoint and feature. Choose an ACA environment/subnet configuration
that supports the needed egress/private endpoints; budget private DNS, endpoint,
egress/NAT and any ACA private-endpoint management charges. A private endpoint is
not authorization, and RBAC is not network isolation.

GitHub-hosted runners do not automatically reach private SQL or Key Vault.
Future migrations/smoke checks need an approved private execution path (for
example a narrowly controlled migration Job and an authorized networked verifier).
Do not open SQL to all Azure services or public runners as a convenience.

Required decisions/access, to be obtained **through Lead before cloud work**:

1. App-onboarding approval, subscription/tenant IDs, allowed locations/data
   residency, naming, quotas, budget owner and explicit provisioning authority.
2. Region support for ACA workload profiles/Jobs, the chosen Azure SQL tier and
   redundancy, private networking, Speech locale/transcription mode, and the exact
   model/version/deployment type, structured-output capability and token quota.
   One service's presence in a region does not establish the others' presence.
3. Entra/other OIDC registration authority, user population (agency/customer
   accounts), redirect/logout domains, consent, test accounts and recovery owner.
4. Bootstrap operator able to create the approved resources and assign scoped
   roles; Entra SQL administrator able to create contained identity users and
   narrow schema permissions. Runtime principals must not be database owners.
5. Registry access/image build design, TLS/DNS ownership, separate environment
   identities, private DNS resolution, observability access and retention approval.
6. Speech and Foundry accounts/deployments, endpoint-specific RBAC, network
   access, contractual data handling and provider deletion/reconciliation policy.
   Global/DataZone model processing is not equivalent to single-region processing.
7. Later GitHub repository/environment administration, protected promotion
   approvals and narrowly scoped Azure workload-federation trust. No Azure
   identity is needed by these build-only workflows.

See [operations](operations.md) for role separation, local hooks, release gates,
retention/recovery and authenticated hosted verification.

## Cost controls and pricing assumptions

No monetary estimate has been approved or fabricated. At authorized sizing time,
save a dated calculator/export in the selected region/currency, including:

- ACA requested CPU/memory, active and idle seconds, HTTP requests, minimum/maximum
  replicas, job runtime/concurrency/retries and private networking charges.
- SQL tier/hardware, min/max compute, actual pause eligibility, data/log storage,
  backup redundancy/retention, restore drills and any HA/DR replicas.
- Blob active/deleted/version/snapshot capacity, transactions, Queue operations and
  polling, private endpoints/DNS, registry storage/build, Key Vault operations,
  telemetry ingestion/retention/alerts and outbound transfer.
- Speech audio minutes/locale/mode and Foundry input/output token limits, retries,
  quotas and selected model/deployment pricing. Do not assume capacity or free
  grants are available to this subscription.
- Environment uptime, currency/tax/discount assumptions, license-included SQL and
  operator time. No reserved capacity, savings plan or production license is assumed.

Set budgets/alerts, maximum replicas and Job parallelism, upload/duration limits,
per-workspace token/request quotas and bounded ingestion schedules. Budget alerts
are notifications, not a guaranteed spending stop. Review observed aggregate
usage before changing to provisioned/warm capacity or committing to discounts.

## Official capability references

Public documentation read on 2026-11-30; this is not a subscription/region probe.
Recheck the selected features, terms and current regional pricing before approval.

- [ACA billing](https://learn.microsoft.com/en-us/azure/container-apps/billing)
  and [finite Jobs, triggers and permissions](https://learn.microsoft.com/en-us/azure/container-apps/jobs).
- [App Service plans and billing](https://learn.microsoft.com/en-us/azure/app-service/overview-hosting-plans);
  [Functions hosting/scale comparison](https://learn.microsoft.com/en-us/azure/azure-functions/functions-scale).
- [Azure SQL serverless compute](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-overview?view=azuresql).
- [ACA storage lifetime and mount limitations](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts).
- [Foundry processing, stateful data and monitoring](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/openai/data-privacy?view=foundry-classic).
