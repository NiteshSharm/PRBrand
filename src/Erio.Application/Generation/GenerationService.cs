using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Erio.Application.Jobs;
using Erio.Application.Capture;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Generation;

internal sealed record GenerationPayload(
    Guid DraftId, CreateDraftRequest Request, Guid[] InsightIds,
    Dictionary<Guid, int> Dependencies, int? BaseRevision, Guid? BaseVersionId, string Instruction);
internal sealed record PreparedGeneration(
    GenerationPayload Payload, EvidenceDto[] Evidence, Dictionary<Guid, int> Versions,
    IReadOnlyList<GeneratedSegment> BaseSegments, string BaseText) : JobInput;
internal sealed record GenerationOutput(GeneratedDraft Draft) : JobOutput;

public sealed class GenerationService(
    WorkspaceGate gate, JobLedger ledger,
    EditorialService editorial, GenerationRuntime runtime, CaptureRuntime captureRuntime)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<JobDto> CreateAsync(
        EditorialActor actor, Guid w, Guid e, CreateDraftRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            runtime.Require();
            captureRuntime.Queue.Require("workQueue");
            Validation.Id(key, "Idempotency-Key");
            if (request.Format == ContentFormat.InternalMemo)
                throw EditorialException.Conflict("internalPurposeRequired", "Use the separately authorized internal generation path.");
            var fingerprint = Fingerprint(actor, w, e, "public", request);
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            var prepared = await editorial.PrepareGenerationUnderGuardAsync(actor, w, e,
                new(ResourceId(actor, w, e, key), request, [], [], null, null, ""), false, ct);
            return await EnqueueAsync(actor, w, e, prepared.Payload, key, fingerprint, ct);
        }, ct);

    public Task<JobDto> CreateInternalAsync(
        EditorialActor actor, Guid w, Guid e, CreateInternalDraftRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async scope =>
        {
            if (!scope.Private) throw EditorialException.Denied();
            runtime.Require();
            captureRuntime.Queue.Require("workQueue");
            Validation.Id(key, "Idempotency-Key");
            var fingerprint = Fingerprint(actor, w, e, "internal", request);
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            if (request.InsightIds is null)
                throw EditorialException.Invalid("insightIds must be provided.");
            var publicShape = new CreateDraftRequest(request.Title, ContentFormat.InternalMemo,
                request.Audience, request.Tone, request.Angle, request.ExcerptIds, request.SignalIds);
            var prepared = await editorial.PrepareGenerationUnderGuardAsync(actor, w, e,
                new(ResourceId(actor, w, e, key), publicShape, request.InsightIds.ToArray(), [], null, null, ""), false, ct);
            return await EnqueueAsync(actor, w, e, prepared.Payload, key, fingerprint, ct);
        }, ct);

    public Task<JobDto> ReviseAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, ReviseDraftRequest request, Guid key, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            runtime.Require();
            captureRuntime.Queue.Require("workQueue");
            Validation.Id(key, "Idempotency-Key");
            Validation.Text(request.Instruction, "instruction", 2000);
            var fingerprint = Fingerprint(actor, w, e, "revision:" + id.ToString("D"), request);
            if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
                return JobLedger.Dto(replay);
            var payload = await editorial.PrepareRevisionUnderGuardAsync(actor, w, e, id, request, ct);
            return await EnqueueAsync(actor, w, e, payload, key, fingerprint, ct);
        }, ct);

    private async Task<JobDto> EnqueueAsync(
        EditorialActor actor, Guid w, Guid e, GenerationPayload payload, Guid key, string fingerprint, CancellationToken ct)
    {
        var serialized = JsonSerializer.Serialize(payload, Json);
        if (await ledger.ReplayAsync(w, e, actor.AccountId, key, "enqueue", fingerprint, ct) is { } replay)
            return JobLedger.Dto(replay);
        var job = await ledger.EnqueueAsync(new(w, e, actor.AccountId, payload.DraftId,
            payload.BaseRevision ?? 1, GenerationJobHandler.JobKind, runtime.Provider, runtime.Model,
            "editorial-jobs-v1", serialized, key, fingerprint), ct);
        return JobLedger.Dto(job);
    }

    private static string Fingerprint(EditorialActor actor, Guid w, Guid e, string operation, object request) =>
        Validation.Hash($"{actor.AccountId:D}|{w:D}|{e:D}|{operation}|{JsonSerializer.Serialize(request, Json)}");

    private static Guid ResourceId(EditorialActor actor, Guid w, Guid e, Guid key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{actor.AccountId:D}|{w:D}|{e:D}|{key:D}"))[..16]);
}

public sealed class GenerationJobHandler(
    EditorialService editorial, IEditorialGenerator generator, GenerationRuntime runtime) : IJobHandler
{
    public const string JobKind = "editorial.generation";
    public string Kind => JobKind;
    public Capability Capability => Capability.Draft;

    public async Task<JobInput> PrepareAsync(BackgroundJob job, CancellationToken ct)
    {
        runtime.Require();
        if (runtime.Provider != job.Provider || runtime.Model != job.Model)
            throw new ProviderFailureException("selectedGenerationProviderChanged");
        GenerationPayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<GenerationPayload>(job.InputPayload ?? "", GenerationService.Json)
                ?? throw new ProviderOutputException("generationPayloadMissing");
        }
        catch (JsonException) { throw new ProviderOutputException("generationPayloadInvalid"); }
        if (payload.DraftId != job.ResourceId || payload.Request is null ||
            payload.InsightIds is null || payload.Dependencies is null)
            throw new ProviderOutputException("generationPayloadScopeInvalid");
        return await editorial.PrepareGenerationUnderGuardAsync(
            new(job.ActorId, job.CorrelationId), job.WorkspaceId, job.ExecutiveId, payload, true, ct);
    }

    public async Task<JobOutput> ExecuteAsync(JobInput input, CancellationToken ct)
    {
        var prepared = (PreparedGeneration)input;
        var request = prepared.Payload.Request;
        GeneratedDraft output;
        if (request.Format == ContentFormat.InternalMemo)
        {
            var context = new InternalDraftInput(request.Audience, request.Tone, request.Angle,
                prepared.Evidence.Select(e => new PrivateEvidence(e.Id, e.Text, e.Attribution, e.Attribution)).ToArray());
            output = prepared.Payload.BaseVersionId is { } version
                ? await generator.ReviseInternalAsync(new(version, prepared.BaseText,
                    prepared.Payload.Instruction, prepared.BaseSegments, context), ct)
                : await generator.GenerateInternalAsync(context, ct);
        }
        else
        {
            var context = new PublicDraftInput(request.Format, request.Audience, request.Tone, request.Angle,
                prepared.Evidence.Select(e => new PublicEvidence(
                    e.Id, e.Kind, e.Revision, e.Text, e.Attribution, e.SourceUrl, e.SourceDate)).ToArray());
            output = prepared.Payload.BaseVersionId is { } version
                ? await generator.RevisePublicAsync(new(version, prepared.BaseText,
                    prepared.Payload.Instruction, prepared.BaseSegments, context), ct)
                : await generator.GeneratePublicAsync(context, ct);
        }
        return new GenerationOutput(output);
    }

    public async Task<Guid?> CommitAsync(BackgroundJob job, JobInput input, JobOutput output, CancellationToken ct)
    {
        var generated = ((GenerationOutput)output).Draft;
        var result = await editorial.CommitGenerationUnderGuardAsync(new(job.ActorId, job.CorrelationId),
            job.WorkspaceId, job.ExecutiveId, (PreparedGeneration)input,
            generated, ct);
        job.Model = generated.Model;
        job.PromptVersion = generated.PromptVersion;
        return result;
    }

    public Task ApplyFailureAsync(BackgroundJob job, string code, CancellationToken ct) => Task.CompletedTask;
    public Task PrepareRetryAsync(BackgroundJob job, CancellationToken ct) => Task.CompletedTask;
}
