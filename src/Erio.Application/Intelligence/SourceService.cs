using System.Text.Json;
using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Intelligence;

public sealed class SourceService(
    EditorialDbContext db, WorkspaceGate gate, JobLedger ledger,
    IntelligenceRuntime runtime, CaptureRuntime capture, TimeProvider time)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<SourceDto[]> ListAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
            (await db.Sources.Where(x => x.WorkspaceId == w && x.ExecutiveId == e)
                .OrderBy(x => x.Name).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(Dto).ToArray(), ct);

    public Task<SourceDto> CreateAsync(EditorialActor actor, Guid w, Guid e, CreateSourceRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var topics = Validate(r.Name, r.Quality, r.Topics, r.FrequencyMinutes);
            Validation.Url(r.Url);
            var uri = new Uri(r.Url);
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.Fragment.Length != 0 || IntelligenceRuntime.HasCredentials(uri))
                throw EditorialException.Invalid("Sources require HTTPS on its default port, without credentials or fragments.");
            var hash = SignalUrls.Hash(r.Url);
            if (await db.Sources.AnyAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.UrlHash == hash, ct))
                throw EditorialException.Conflict("duplicateSource", "This source already exists in this executive scope.");
            var source = new Source
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                ActorId = actor.AccountId,
                Name = r.Name,
                Url = r.Url,
                UrlHash = hash,
                Quality = r.Quality,
                TopicsJson = JsonSerializer.Serialize(topics, Json),
                FrequencyMinutes = r.FrequencyMinutes,
                Enabled = false,
                CreatedAt = time.GetUtcNow()
            };
            db.Sources.Add(source);
            IntelligenceData.Audit(db, actor, w, e, "source.created.disabled", "source", source.Id);
            return Dto(source);
        }, ct);

    public Task<SourceDto> UpdateAsync(EditorialActor actor, Guid w, Guid e, Guid id, UpdateSourceRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var source = await FindAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, source.Version);
            var topics = Validate(r.Name, r.Quality, r.Topics, r.FrequencyMinutes);
            if (r.Enabled)
            {
                runtime.Require(); capture.Queue.Require("workQueue");
                if (!runtime.Approved(source.Url))
                    throw EditorialException.Conflict("sourceNotApproved", "Only an operator-configured curated hostname or the exact local fixture can be enabled.");
            }
            source.Name = r.Name; source.Quality = r.Quality; source.TopicsJson = JsonSerializer.Serialize(topics, Json);
            source.FrequencyMinutes = r.FrequencyMinutes; source.Enabled = r.Enabled; source.ActorId = actor.AccountId;
            source.NextRunAt = r.Enabled ? time.GetUtcNow() : null; source.Version++;
            IntelligenceData.Audit(db, actor, w, e, r.Enabled ? "source.configured.enabled" : "source.configured.disabled", "source", id);
            return Dto(source);
        }, ct);

    public Task<JobDto> RunAsync(EditorialActor actor, Guid w, Guid e, Guid id, VersionRequest r, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var source = await FindAsync(w, e, id, ct);
            RequireEligible(source);
            var fingerprint = Validation.Hash(JsonSerializer.Serialize(new
            {
                operation = "sourceRun",
                workspaceId = w,
                executiveId = e,
                actorId = actor.AccountId,
                sourceId = id,
                expectedVersion = r.ExpectedVersion
            }, Json));
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            Validation.Version(r.ExpectedVersion, source.Version);
            if (await PendingAsync(source, ct))
                throw EditorialException.Conflict("sourceRunPending", "This source already has pending work or an outcome needing reconciliation.");
            source.NextRunAt = time.GetUtcNow().AddMinutes(source.FrequencyMinutes); source.Version++;
            var job = await EnqueueAsync(source, actor.AccountId, key, fingerprint, ct);
            IntelligenceData.Audit(db, actor, w, e, "source.run.requested", "source", id);
            return JobLedger.Dto(job);
        }, ct);

    internal Task<bool> ScheduleAsync(Guid actor, Guid w, Guid e, Guid id, CancellationToken ct) =>
        gate.RunAsync(actor, w, e, Capability.Draft, async _ =>
        {
            var source = await FindAsync(w, e, id, ct);
            var now = time.GetUtcNow();
            if (!source.Enabled || source.NextRunAt is not { } slot || slot > now ||
                source.ActorId != actor || !runtime.Approved(source.Url) || await PendingAsync(source, ct)) return false;
            RequireEligible(source);
            if (source.LastScheduledSlot >= slot) return false;
            var keyHash = Validation.Hash($"feed-slot|{w:D}|{e:D}|{id:D}|{slot.UtcTicks}");
            var key = Guid.ParseExact(keyHash[..32], "N");
            var fingerprint = Validation.Hash($"feed-slot|{actor:D}|{id:D}|{slot.UtcTicks}");
            source.LastScheduledSlot = slot;
            // Skip missed intervals rather than flooding SQL after downtime.
            var intervals = (long)((now - slot).TotalMinutes / source.FrequencyMinutes) + 1;
            source.NextRunAt = slot.AddMinutes(intervals * source.FrequencyMinutes); source.Version++;
            await EnqueueAsync(source, actor, key, fingerprint, ct);
            IntelligenceData.Audit(db, new(actor, key.ToString("N")), w, e, "source.run.scheduled", "source", id);
            return true;
        }, ct);

    internal void RequireEligible(Source source)
        => RequireEligible(source, runtime, capture);

    internal static void RequireEligible(Source source, IntelligenceRuntime runtime, CaptureRuntime capture)
    {
        runtime.Require(); capture.Queue.Require("workQueue");
        if (!source.Enabled || !runtime.Approved(source.Url))
            throw EditorialException.Conflict("sourceNotEligible", "The source must remain enabled and approved by current operator configuration.");
        _ = Validate(source.Name, source.Quality, Topics(source), source.FrequencyMinutes);
    }

    internal Task<Source> FindAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        FindCoreAsync(w, e, id, ct);

    private async Task<Source> FindCoreAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.Sources.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id, ct)
            ?? throw EditorialException.Missing();

    private Task<bool> PendingAsync(Source source, CancellationToken ct) =>
        db.BackgroundJobs.AnyAsync(x => x.WorkspaceId == source.WorkspaceId && x.ExecutiveId == source.ExecutiveId &&
            x.ResourceId == source.Id && x.Kind == FeedIngestionJobHandler.JobKind && x.PurgedAt == null &&
            (x.Status == "queued" || x.Status == "processing" || x.Status == "needsReconciliation" ||
                (x.Status == "failed" && x.Recoverable && x.Attempts < x.MaxAttempts)), ct);

    private Task<BackgroundJob> EnqueueAsync(Source source, Guid actor, Guid key, string fingerprint, CancellationToken ct) =>
        ledger.EnqueueAsync(new(source.WorkspaceId, source.ExecutiveId, actor, source.Id, source.Version,
            FeedIngestionJobHandler.JobKind, runtime.Provider, "rss-atom-v1", "",
            JsonSerializer.Serialize(new FeedPayload(source.Id), Json), key, fingerprint), ct);

    internal static string[] Topics(Source source) => JsonSerializer.Deserialize<string[]>(source.TopicsJson, Json) ?? [];

    private SourceDto Dto(Source source) => new(source.Id, source.ExecutiveId, source.Name, source.Url,
        source.Quality, Topics(source), source.FrequencyMinutes, source.Enabled, runtime.Approved(source.Url),
        source.LastRunAt, source.LastSuccessAt, source.LastErrorCode, source.Version);

    private static string[] Validate(string name, int quality, IReadOnlyList<string>? topics, int frequency)
    {
        Validation.Text(name, "name", 200);
        if (quality is < 1 or > 5 || frequency is < 15 or > 10080)
            throw EditorialException.Invalid("Source quality must be 1–5 and frequency 15–10080 minutes.");
        if (topics is null || topics.Count > 10)
            throw EditorialException.Invalid("Provide at most ten distinct source topics.");
        foreach (var topic in topics) Validation.Text(topic, "topic", 100);
        var normalized = topics.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length != topics.Count) throw EditorialException.Invalid("Source topics must be distinct.");
        return normalized;
    }
}

internal sealed record FeedPayload(Guid SourceId);
