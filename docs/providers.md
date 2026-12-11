# Provider boundaries

The SDK-free interfaces in [Erio.Ports](../src/Erio.Ports/) separate
generation, revision, interview, speech, audio, queue, and source reading.
[Erio.Providers](../src/Erio.Providers/) supplies deterministic local/CI
implementations and configured Azure or Buffer adapters. An adapter's presence
is not proof of a live integration.

## AI and speech

- Deterministic generation and the exact synthetic audio fixture are selected
  explicitly in local/CI. A failed Azure call must surface an error, never a
  fixture answer. Arbitrary audio cannot receive a canned transcript.
- The configured Azure Speech custom-domain endpoint returns editable text.
  The user confirms a separate intake action before it becomes a saved turn.
  Recording and transcription are not a real-time voice conversation.
- Foundry generation requires a configured structured-output-capable deployment
  on the Azure OpenAI account endpoint. A Foundry project URL is not the same
  adapter endpoint. Validate model output, evidence IDs, source versions, and
  format limits before persistence. Prompt/model/usage metadata may be
  recorded; private prompt and output text must not enter routine logs.
- The project Researcher runs a bounded SQL-backed task against one to three
  explicitly selected, currently accepted website summaries. It snapshots
  source versions, validates verbatim citations, returns gaps and partial or
  failed states, and fences late results against current source and execution
  authority. A persisted cancel prevents a late commit, but does not interrupt
  an in-flight provider call; that request may continue until its own timeout.
  The local deterministic provider is synthetic only;
  `Research:Provider=azurefoundry` uses the configured Foundry endpoint,
  deployment, and managed identity. Adapter presence is not live-provider
  acceptance; no live Foundry call or hosted run has been verified.

## Sources and storage

- A pasted URL is inert until an authorized, consented fetch. The curated
  reader accepts configured HTTPS hosts, validates redirects and resolved
  public addresses, bounds time/size/retries, and extracts plain text. Linked
  resources and untrusted HTML are not rendered. Publication dates remain
  unknown when the source provides none.
- Project and executive permissions are checked before reading audio, blobs,
  SQL sources, or connector credentials. Storage keys use server-resolved
  scope identifiers, not client filenames.
- SQL remains the durable work ledger. Queue messages carry only scope/job
  identifiers and can be duplicated; consumers use leases, versions, and
  reconciliation. A timeout after an external action is uncertain, not
  permission to retry blindly.
- Deletion of a SQL row does not establish erasure from backups, Blob
  versions, provider copies, or external recipients. See
  [operations](operations.md) for the current deletion and recovery procedure.

## Optional integrations

Drive, Gmail, and Calendar use separate read-only grants and selected items.
They are optional to goal intake and require separate operator OAuth setup.
Buffer is an optional draft handoff: only explicit current approval may send
current server-stored text, and an ambiguous response needs reconciliation.
No direct publishing is supported.

## Verification rule

Run provider unit tests and the local SQL-backed browser journey with
synthetic data. Check real Speech, Foundry, Google, and Buffer behavior only
with authorized access and synthetic content. Record those results in the
delivery response or CI, not as a dated diary in this file.

References:
[Speech fast transcription](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/fast-transcription-create),
[Azure OpenAI .NET client](https://learn.microsoft.com/en-us/dotnet/api/overview/azure/ai.openai-readme),
[Buffer draft creation](https://developers.buffer.com/examples/create-draft-post.md).
