# Provider implementations and verification boundaries

The SDK-free [ports](../src/Erio.Ports/) contain distinct public/internal generation
and revision, interview, speech, audio, queue and feed interfaces. The
[provider library](../src/Erio.Providers/) implements interview suggestions,
generation/revision, transcription, audio storage, Azure
Queue notifications, and draft-only Buffer transport. These are adapters, not proof
that a live service or complete application workflow has been exercised.

## Local and production behavior

- Public generation accepts only typed public evidence. Internal generation uses
  a different private-context type and method. The application must authorize
  retrieval before constructing either context and recheck eligibility before
  committing generated output.
- Structured generation rejects unknown JSON fields, unknown evidence IDs,
  classification/evidence-type mismatches, missing citations, and output beyond
  format limits. These checks do not prove factual support; human claim-level
  checks remain required. X is limited to 280 UTF-16 code units and LinkedIn to 3000.
- Deterministic generation uses selected source passages and exact excerpt text.
  It is an explicitly selected local/CI provider, never a recovery fallback for
  failed Azure calls.
- The deterministic audio provider recognizes only the exact generated
  `SyntheticAudioFixture` bytes. That WAV is a synthetic tone fixture, not speech
  recognition. Any other audio returns `manualTranscriptRequired` with no canned
  transcript. The user can enter/correct text through the equivalent intake path.
- Azure Speech uses fast transcription `2025-10-15`, inline private audio upload,
  a custom Speech resource subdomain, and Entra bearer authentication. It returns
  text for correction, not an accepted insight or public clearance. Browser WebM
  is among the documented service formats; actual microphone/device/service
  compatibility still needs an authorized live check.
- Foundry generation uses the Azure OpenAI .NET client for a configured structured-
  output-capable deployment on an `*.openai.azure.com` endpoint. A generic Foundry
  project URL is not interchangeable with that endpoint. Model, prompt and token
  usage metadata are returned without logging input/output content. Credentials,
  deployment/model capability, quota, residency and live behavior remain unverified.
- Use `ProviderCredentials.Create` with local development credentials only for
  explicitly configured local Azure calls; hosted composition must use managed
  identity. No credentials are committed or needed for deterministic tests.

## Storage, queue and retries

Audio keys consist of trusted server-resolved workspace/executive/recording GUIDs,
not client filenames or URLs. The local adapter stores outside the web root; this
is not an encrypted multi-user hosted storage solution. The Azure adapter uses a
private Blob container and Entra authentication. A raw `AudioKey` is not proof of
authorization: the API/worker must check current membership and authoritative
record scope first.

Azure Queue messages contain job/scope/correlation identifiers only. SQL remains
the durable job ledger; consumers must compare notification scope with the stored
job, acquire an atomic fenced lease, acknowledge completed notifications, and
reconcile missed/duplicate notifications. The adapter exposes receive/renew/
complete/poison operations. Poison records omit raw message bodies. This does not
make queue delivery exactly-once.

The storage/queue SDKs have bounded retries. Generation has no hidden SDK retry;
the application job policy owns attempts and error states. Selected providers
must surface configuration, authentication, rate-limit and processing failures.
They must not silently return fixtures.

Blob deletion may retain recoverable versions, snapshots or soft-deleted objects
according to the deployed account policy. SQL backups and provider processing have
their own retention. No deployment configuration or physical-erasure guarantee
has been verified. See [the operating runbook](operations.md) once available for
the chosen environment policy and restore/revocation procedure.

## Buffer, authorization and ambiguous outcomes

Official documentation inspected on 2026-11-30 establishes authorization code +
PKCE, server token exchange/refresh, account organizations/channels, and
`createPost` with `saveToDraft: true`.

- `BufferOAuthClient` requests only `posts:write posts:read account:read offline_access`.
  The application must protect the verifier/tokens, hash/bind one-use state to
  the initiating account/workspace, enforce expiry, and serialize single-use refresh.
  Secret-bearing objects suppress token serialization and diagnostic string output.
- `BufferDraftClient` uses only the fixed official endpoint and hardcodes draft-only
  creation. It verifies the returned channel, exact text, and `draft` status.
  Organization membership is checked before listing its channels.
- The application must persist the customer-authorized workspace connection and
  selected allowed destination, then revalidate current approval, evidence,
  membership and explicit consent before dispatch.
- Use `ProviderHttpClients.Create()` when composing HTTP-based adapters: automatic
  redirects are disabled, connections are bounded, and each operation has a timeout.
  Do not attach request-body/token logging or automatic mutation retries.
- A timeout, connection loss, cancellation or invalid create result can mean a
  draft already exists. The adapter marks such outcomes uncertain and does not
  retry. The durable transfer workflow must require reconciliation before resend.
- SQL and Buffer do not share a transaction. An already-authorized in-flight
  transfer cannot be recalled by subsequent revocation. Audit its exact version
  and warn that external copies may exist. New transfers must fail after revocation.
- Manual export must remain independent; there is no scheduling/publishing API
  in this adapter. No live Buffer account or real content has been used.

Sources:

- [Azure OpenAI .NET client](https://learn.microsoft.com/en-us/dotnet/api/overview/azure/ai.openai-readme)
- [Fast transcription and formats](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/fast-transcription-create)
- [Speech authentication](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/how-to-configure-azure-ad-auth)
- [Buffer authentication/OAuth](https://developers.buffer.com/guides/authentication.html)
- [Buffer draft creation](https://developers.buffer.com/examples/create-draft-post.md)
- [Buffer organizations](https://developers.buffer.com/examples/get-organizations.md)
- [Buffer channels](https://developers.buffer.com/examples/get-channels.md)
- [Buffer post result fields](https://developers.buffer.com/types/Post.md)

## Curated ingestion

`CuratedFeedReader` fetches only configured HTTPS DNS hosts on port 443, never
arbitrary editor-entered URLs. Its production HTTP handler disables proxies,
cookies and automatic redirects. Each bounded redirect is revalidated; DNS
answers are checked at connection time and the socket connects to that validated
address while normal hostname/TLS verification remains with the HTTP handler.
Mixed public/private DNS answers are rejected, as are loopback, private,
link-local, metadata, multicast and reserved address ranges.

Responses have time/header/decompressed-size bounds; XML prohibits DTDs and
external entity resolution. It does not retrieve linked pages, images or
enclosures. Canonicalization removes tracking fragments/parameters and reports
bad/truncated entries. Unknown publication dates remain null, not ingestion time
masquerading as publication time. The application still owns durable scheduling,
deduplication, source-quality controls and tenant-isolated matching.

For a configured `text/html` source, the same reader extracts plain text from
`main`, `article` or `body`, removes scripts, styles, navigation, footers and
forms, and returns one attributed article. Text is capped at 4,000 characters,
its date remains unknown, and warnings require review. Linked resources are not
fetched. Interview URLs are references only; source creation, enabling and
running remain separately authorized actions in Intelligence.

## Checks actually run

`dotnet test tests\Erio.Providers.Tests\Erio.Providers.Tests.csproj --nologo --verbosity minimal`
initially passed 12 tests with zero failures/skips, then passed 44 after the
curated-reader tests were added, then 48 after malformed interview/Buffer response
and response-read recovery cases. They cover output shape/evidence rejection,
the exact X threshold, deterministic evidence dependencies, arbitrary-audio exclusion,
Speech HTTP/auth/processing behavior through an in-process fake, draft-only Buffer
requests and ambiguous outcomes through a fake, and tenant-keyed local audio storage.
The ingestion cases exercise private/metadata/reserved CIDR boundaries, mixed DNS,
single-resolution address pinning, forbidden redirects/credentials/ports, XML
entities, normalization/deduplication, missing dates, content type and payload size.
An independent Security Reviewer identified ambiguous Buffer response paths.
Non-object/unknown result responses and body-read failures now require
reconciliation, with no automatic retry; the three targeted regression cases pass.
Independent fix re-review remains pending.

After extracting SDK-free ports and adding explicit revision inputs, all 53
provider tests passed. Added cases verify real passage reordering with unchanged
evidence, unsupported local revision requests failing explicitly, exact assembled
LinkedIn/newsletter/internal-memo thresholds, and Atom updated timestamps remaining
distinct from unknown publication dates. The local fixture feed is an explicitly
selected three-signal synthetic source, never a fallback for failed real feeds.

No Azure, OIDC or Buffer live integration, cloud RBAC/networking, complete worker
dispatch, browser recording, hosted retention or deployment is verified by those tests.
