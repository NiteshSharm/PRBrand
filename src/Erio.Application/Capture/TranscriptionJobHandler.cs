using System.Text.Json;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Capture;

internal sealed record TranscriptionPayload(Guid RecordingId, string Locale);
internal sealed record TranscriptionInput(AudioKey Key, int Version, string ContentType, string Locale) : JobInput;
internal sealed record TranscriptionOutput(TranscriptionResult Result) : JobOutput;

public sealed class TranscriptionJobHandler(
    EditorialDbContext db, IAudioStore audio, ISpeechTranscriber speech, CaptureRuntime runtime) : IJobHandler
{
    public const string JobKind = "capture.transcription";
    public string Kind => JobKind;
    public Capability Capability => Capability.Knowledge;

    public async Task<JobInput> PrepareAsync(BackgroundJob job, CancellationToken ct)
    {
        runtime.Speech.Require("speech"); runtime.Audio.Require("audioStorage");
        if (runtime.Speech.Provider != job.Provider || runtime.Speech.Model != job.Model)
            throw new ProviderFailureException("selectedSpeechProviderUnavailable");
        var payload = JsonSerializer.Deserialize<TranscriptionPayload>(job.InputPayload ?? "",
            new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new ProviderOutputException("invalidJobPayload");
        if (payload.RecordingId != job.ResourceId || payload.Locale != "en-US")
            throw new ProviderOutputException("invalidJobPayload");
        var recording = await FindAsync(job, ct);
        if (recording.Status is not ("queued" or "failed") || recording.Version != job.ResourceVersion || recording.AcceptedInsightId is not null)
            throw EditorialException.Conflict("captureChanged", "The recording changed after enqueue.");
        recording.Status = "processing"; recording.Version++;
        recording.ErrorCode = null;
        job.ResourceVersion = recording.Version;
        CaptureAudit.Add(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "job.dispatched.authorized", "job", job.Id);
        return new TranscriptionInput(new(job.WorkspaceId, job.ExecutiveId, job.ResourceId),
            recording.Version, recording.ContentType, payload.Locale);
    }

    public async Task<JobOutput> ExecuteAsync(JobInput input, CancellationToken ct)
    {
        var value = (TranscriptionInput)input;
        MemoryStream buffer;
        // Release the authorized blob handle before the provider await. A
        // concurrent delete can physically purge local audio while work is in flight.
        await using (var source = await audio.OpenReadAsync(value.Key, ct))
            buffer = await AudioValidation.ReadAsync(source, ct);
        await using (buffer)
        {
            var result = await speech.TranscribeAsync(buffer, value.ContentType, value.Locale, ct);
            Validate(result);
            CaptureTelemetry.Provider("speech", "succeeded");
            return new TranscriptionOutput(result);
        }
    }

    public async Task<Guid?> CommitAsync(BackgroundJob job, JobInput input, JobOutput output, CancellationToken ct)
    {
        var expected = (TranscriptionInput)input;
        var result = ((TranscriptionOutput)output).Result;
        Validate(result);
        var recording = await FindAsync(job, ct);
        if (recording.Status != "processing" || recording.Version != expected.Version ||
            recording.Version != job.ResourceVersion || recording.AcceptedInsightId is not null)
            throw EditorialException.Conflict("captureChanged", "The recording changed while processing.");
        recording.Transcript = result.Text; recording.Status = result.Status;
        recording.TranscriptReviewed = false; recording.Provider = result.Provider;
        recording.ErrorCode = null; recording.Version++;
        CaptureAudit.Add(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "job.succeeded.reviewRequired", "job", job.Id);
        return null;
    }

    public async Task ApplyFailureAsync(BackgroundJob job, string code, CancellationToken ct)
    {
        var recording = await db.Recordings.SingleOrDefaultAsync(x => x.WorkspaceId == job.WorkspaceId &&
            x.ExecutiveId == job.ExecutiveId && x.Id == job.ResourceId && x.Status != "deleted", ct);
        if (recording is not null && recording.Version == job.ResourceVersion && recording.Status is "queued" or "processing")
        {
            recording.Status = "failed"; recording.ErrorCode = JobLedger.SafeCode(code);
            recording.Version++;
            // The retry must bind the current resource revision, not the failed
            // attempt's obsolete revision.
            job.ResourceVersion = recording.Version;
        }
        CaptureTelemetry.Provider("speech", "failed");
    }

    public async Task PrepareRetryAsync(BackgroundJob job, CancellationToken ct)
    {
        var recording = await FindAsync(job, ct);
        if (recording.Status != "failed" || recording.AcceptedInsightId is not null || recording.Version != job.ResourceVersion)
            throw EditorialException.Conflict("captureChanged", "This recording changed after the failed attempt.");
        recording.Status = "queued"; recording.ErrorCode = null; recording.Version++;
        job.ResourceVersion = recording.Version;
    }

    private async Task<Recording> FindAsync(BackgroundJob job, CancellationToken ct) =>
        await db.Recordings.SingleOrDefaultAsync(x => x.WorkspaceId == job.WorkspaceId &&
            x.ExecutiveId == job.ExecutiveId && x.Id == job.ResourceId && x.Status != "deleted", ct)
            ?? throw EditorialException.Missing();

    private static void Validate(TranscriptionResult result)
    {
        if (result is null || result.Status is not ("manualTranscriptRequired" or "readyForCorrection") ||
            (result.Status == "manualTranscriptRequired" && result.Text is not null) ||
            (result.Status == "readyForCorrection" && string.IsNullOrWhiteSpace(result.Text)) ||
            string.IsNullOrWhiteSpace(result.Provider) || result.Provider.Length > 100 ||
            result.Provider.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.') ||
            (result.DurationSeconds is { } seconds && (!double.IsFinite(seconds) || seconds < 0)))
            throw new ProviderOutputException("invalidTranscriptionOutput");
        if (result.Text is not null)
        {
            try { Validation.Text(result.Text, "transcript", 50000); }
            catch (EditorialException) { throw new ProviderOutputException("invalidTranscriptionText"); }
        }
    }

    private static EditorialActor Actor(BackgroundJob j) => new(j.ActorId, j.CorrelationId);
}
