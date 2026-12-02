using System.Text.Json;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Capture;

public sealed partial class CaptureService
{
    public Task<RecordingDto[]> RecordingsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
            (await db.Recordings.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Status != "deleted")
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(Dto).ToArray(), ct);

    public async Task<RecordingDto> UploadAsync(
        EditorialActor actor, Guid w, Guid e, bool consent, string fileName, string contentType, Stream source, CancellationToken ct)
    {
        await AuthorizeUploadAsync(actor, w, e, ct);
        Consent(consent);
        runtime.Audio.Require("audioStorage");
        // Both HTTP and direct application callers authorize BEFORE reading.
        await using var buffer = await AudioValidation.ReadAsync(source, ct);
        var type = AudioValidation.Validate(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)), contentType);
        var name = AudioValidation.FileName(fileName);
        var record = await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, _ =>
        {
            var recording = new Recording
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                ActorId = actor.AccountId,
                FileName = name,
                ContentType = type,
                Size = buffer.Length,
                Provider = runtime.Speech.Provider,
                ConsentAt = time.GetUtcNow(),
                CreatedAt = time.GetUtcNow()
            };
            db.Recordings.Add(recording);
            Audit(actor, w, e, "recording.consent.uploadStarted.private", "recording", recording.Id);
            return Task.FromResult(recording.Id);
        }, ct);
        try
        {
            var size = await audio.SaveAsync(new(w, e, record), buffer, type, ct);
            if (size != buffer.Length) throw new ProviderOutputException("audioSizeMismatch");
            return await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
            {
                var recording = await RecordingAsync(w, e, record, ct);
                if (recording.Status != "uploading") throw EditorialException.Conflict("invalidTransition", "This upload is no longer active.");
                recording.Status = "uploaded"; recording.Version++;
                Audit(actor, w, e, "recording.uploaded.private", "recording", record);
                return Dto(recording);
            }, ct);
        }
        catch (Exception ex) when (ex is not StackOverflowException and not OutOfMemoryException)
        {
            // An ID/key was committed before blob IO, so an interrupted upload is
            // discoverable. Cleanup is durable even if physical deletion fails.
            await erasure.AbortUploadAsync(w, e, record, CancellationToken.None);
            if (ex is EditorialException or OperationCanceledException) throw;
            throw new EditorialException(503, "audioUploadFailed", "Audio storage failed. No recording was made available; retry the upload.");
        }
    }

    public Task<JobDto> TranscribeAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, Guid key, VersionRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var recording = await RecordingAsync(w, e, id, ct);
            var fingerprint = Validation.Hash(JsonSerializer.Serialize(new
            {
                operation = "transcribe",
                workspaceId = w,
                executiveId = e,
                actorId = actor.AccountId,
                recordingId = id,
                expectedVersion = r.ExpectedVersion
            }, Json));
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            Validation.Version(r.ExpectedVersion, recording.Version);
            runtime.Speech.Require("speech");
            runtime.Audio.Require("audioStorage");
            runtime.Queue.Require("workQueue");
            if (recording.AcceptedInsightId is not null || recording.Status is "uploading" or "accepted")
                throw EditorialException.Conflict("invalidTransition", "Only an uploaded, unaccepted recording can be transcribed.");
            if (await db.BackgroundJobs.AnyAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.ResourceId == id &&
                x.PurgedAt == null && (x.Status == "queued" || x.Status == "processing" ||
                    x.Status == "needsReconciliation" || (x.Status == "failed" && x.Recoverable && x.NextAttemptAt != null)), ct))
                throw EditorialException.Conflict("jobAlreadyActive", "This recording already has active or unreconciled processing.");
            recording.Status = "queued"; recording.ErrorCode = null; recording.Provider = runtime.Speech.Provider;
            recording.TranscriptReviewed = false; recording.Version++;
            var job = await ledger.EnqueueAsync(new(w, e, actor.AccountId, id, recording.Version,
                TranscriptionJobHandler.JobKind, runtime.Speech.Provider, runtime.Speech.Model, "speech-transcription-v1",
                JsonSerializer.Serialize(new TranscriptionPayload(id, "en-US"), Json), key, fingerprint), ct);
            Audit(actor, w, e, "recording.transcription.queued", "job", job.Id);
            return JobLedger.Dto(job);
        }, ct);

    public Task<RecordingDto> CorrectTranscriptAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, CorrectTranscriptRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var recording = await RecordingAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, recording.Version);
            Validation.Text(r.Transcript, "transcript", 50000);
            if (recording.AcceptedInsightId is not null || recording.Status is "uploading" or "accepted" or "queued" or "processing")
                throw EditorialException.Conflict("invalidTransition", "Wait for processing, or correct an unaccepted transcript.");
            recording.Transcript = r.Transcript; recording.TranscriptReviewed = true;
            recording.Status = "corrected"; recording.ErrorCode = null; recording.Version++;
            Audit(actor, w, e, "recording.transcript.corrected.private", "recording", id);
            return Dto(recording);
        }, ct);

    public Task<InsightDto> AcceptRecordingAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, AcceptRecordingRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var recording = await RecordingAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, recording.Version);
            if (recording.Status != "corrected" || !recording.TranscriptReviewed ||
                recording.Transcript is null || recording.AcceptedInsightId is not null)
                throw EditorialException.Conflict("transcriptReviewRequired", "Correct and explicitly review this transcript before accepting it once.");
            var insight = await AcceptReviewedTranscriptAsync(actor, w, e, recording.Transcript,
                r.Topic, r.Context, $"Private recording {id:D}", r.SourceDate, ct);
            recording.AcceptedInsightId = insight.Id; recording.Status = "accepted"; recording.Version++;
            Audit(actor, w, e, "recording.accepted.private", "recording", id);
            return insight;
        }, ct);

    public async Task<bool> DeleteRecordingAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, VersionRequest r, CancellationToken ct)
    {
        await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var recording = await RecordingAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, recording.Version);
            await erasure.TombstoneRecordingAsync(recording, ct);
            Audit(actor, w, e, "recording.deleted.purgeRequested", "recording", id);
            return true;
        }, ct);
        if (!await erasure.PurgeAudioAsync(w, e, id, ct))
            throw new EditorialException(503, "audioPurgePending",
                "Capture content is tombstoned and blocked. Physical audio deletion is pending operator/worker retry; external retention may apply.");
        return true;
    }

    private async Task<Recording> RecordingAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.Recordings.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.Id == id && x.Status != "deleted", ct) ?? throw EditorialException.Missing();

    private static RecordingDto Dto(Recording r) => new(r.Id, r.ExecutiveId, r.FileName, r.ContentType,
        r.Size, r.Status, r.Transcript, r.Provider, r.ErrorCode, r.Version, r.CreatedAt);
}
