using Erio.Api.Auth;
using Erio.Api.Infrastructure;
using Erio.Application;
using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal sealed record CaptureUploadMetadata;
internal sealed record ProfileDictationUploadMetadata;
internal sealed record ChiefDictationUploadMetadata;
internal sealed record ChiefSourceUploadMetadata;
internal sealed record RecordingUploadForm(IFormFile File, bool ConsentToProcessing);

internal static class CaptureEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) => TypedResults.Ok(new ApiResponse<T>(await task));

    public static void MapCapture(this WebApplication app)
    {
        var e = app.MapGroup("/api/workspaces/{workspaceId:guid}/executives/{executiveId:guid}").RequireAuthorization();
        e.MapGet("/interviews", (Guid workspaceId, Guid executiveId, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.InterviewsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/interviews", (Guid workspaceId, Guid executiveId, CreateInterviewRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.CreateInterviewAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapPost("/interviews/{id:guid}/turns", (Guid workspaceId, Guid executiveId, Guid id, InterviewTurnRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.TurnAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/interviews/{id:guid}/state", (Guid workspaceId, Guid executiveId, Guid id, InterviewStateRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.InterviewStateAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/interviews/{id:guid}/accept", (Guid workspaceId, Guid executiveId, Guid id, AcceptInterviewRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.AcceptInterviewAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapGet("/recordings", (Guid workspaceId, Guid executiveId, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.RecordingsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/recordings", UploadAsync)
            .WithMetadata(new CaptureUploadMetadata(), new RequestSizeLimitAttribute(AudioValidation.MaximumRequestBytes))
            .Accepts<RecordingUploadForm>("multipart/form-data")
            .Produces<ApiResponse<RecordingDto>>();
        e.MapPost("/recordings/{id:guid}/transcribe", async (Guid workspaceId, Guid executiveId, Guid id, VersionRequest r,
            [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, HttpContext h, CaptureService s, CancellationToken ct) =>
        {
            var job = await s.TranscribeAsync(h.Actor(), workspaceId, executiveId, id, Key(idempotencyKey), r, ct);
            return TypedResults.Accepted($"/api/workspaces/{workspaceId:D}/executives/{executiveId:D}/jobs/{job.Id:D}", new ApiResponse<JobDto>(job));
        });
        e.MapPut("/recordings/{id:guid}/transcript", (Guid workspaceId, Guid executiveId, Guid id, CorrectTranscriptRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.CorrectTranscriptAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/recordings/{id:guid}/accept", (Guid workspaceId, Guid executiveId, Guid id, AcceptRecordingRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
            Reply(s.AcceptRecordingAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/recordings/{id:guid}/delete", async (Guid workspaceId, Guid executiveId, Guid id, VersionRequest r, HttpContext h, CaptureService s, CancellationToken ct) =>
        {
            await s.DeleteRecordingAsync(h.Actor(), workspaceId, executiveId, id, r, ct);
            return TypedResults.Ok(new ApiResponse<object>(new { deleted = true }));
        });
        e.MapGet("/jobs", (Guid workspaceId, Guid executiveId, HttpContext h, JobService s, CancellationToken ct) =>
            Reply(s.ListAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapGet("/jobs/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, HttpContext h, JobService s, CancellationToken ct) =>
            Reply(s.GetAsync(h.Actor(), workspaceId, executiveId, id, ct)));
        e.MapPost("/jobs/{id:guid}/retry", (Guid workspaceId, Guid executiveId, Guid id, VersionRequest r,
            [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, HttpContext h, JobService s, CancellationToken ct) =>
            Reply(s.RetryAsync(h.Actor(), workspaceId, executiveId, id, Key(idempotencyKey), r, ct)));
    }

    // Must run AFTER authentication and BEFORE antiforgery/form handling. Even
    // an unauthorised multipart request without a CSRF header cannot cause form
    // buffering or read private audio. No IFormFile parameter binding is used.
    public static void UseCaptureUploadGuard(this WebApplication app) => app.Use(async (http, next) =>
    {
        var recordingUpload = http.GetEndpoint()?.Metadata.GetMetadata<CaptureUploadMetadata>() is not null;
        var profileDictation = http.GetEndpoint()?.Metadata.GetMetadata<ProfileDictationUploadMetadata>() is not null;
        var chiefDictation = http.GetEndpoint()?.Metadata.GetMetadata<ChiefDictationUploadMetadata>() is not null;
        var chiefSource = http.GetEndpoint()?.Metadata.GetMetadata<ChiefSourceUploadMetadata>() is not null;
        if (!recordingUpload && !profileDictation && !chiefDictation && !chiefSource)
        {
            await next(http);
            return;
        }
        if (http.User.Identity?.IsAuthenticated != true)
        {
            await ApiProblems.WriteAsync(http, 401, "unauthenticated", "Sign in before uploading private material.");
            return;
        }
        if (string.IsNullOrWhiteSpace(http.Request.Headers["X-CSRF-TOKEN"]))
        {
            await ApiProblems.WriteAsync(http, 403, "invalidCsrf", "Send the session antiforgery token in X-CSRF-TOKEN.");
            return;
        }
        if (chiefSource)
        {
            var conversationId = Guid.Parse((string)http.Request.RouteValues["conversationId"]!);
            _ = await http.RequestServices.GetRequiredService<ChiefService>().GetAsync(
                http.Actor(), conversationId, http.RequestAborted);
        }
        else if (chiefDictation)
        {
            var rawId = http.Request.RouteValues["conversationId"]?.ToString();
            Guid? conversationId = Guid.TryParse(rawId, out var parsed) ? parsed : null;
            await http.RequestServices.GetRequiredService<ChiefService>().AuthorizeDictationAsync(
                http.Actor(), conversationId, http.RequestAborted);
        }
        else if (profileDictation)
        {
            var w = Guid.Parse((string)http.Request.RouteValues["workspaceId"]!);
            await http.RequestServices.GetRequiredService<WorkspaceGate>().RunAsync(
                http.Actor().AccountId, w, null, Capability.Admin, _ => Task.FromResult(true), http.RequestAborted);
        }
        else
        {
            var w = Guid.Parse((string)http.Request.RouteValues["workspaceId"]!);
            var e = Guid.Parse((string)http.Request.RouteValues["executiveId"]!);
            await http.RequestServices.GetRequiredService<CaptureService>().AuthorizeUploadAsync(http.Actor(), w, e, http.RequestAborted);
        }
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = chiefSource
            ? ChiefDocumentExtractor.MaximumRequestBytes : AudioValidation.MaximumRequestBytes;
        await next(http);
    });

    private static async Task<Ok<ApiResponse<RecordingDto>>> UploadAsync(
        Guid workspaceId, Guid executiveId, HttpContext h, CaptureService s, CancellationToken ct)
    {
        if (!h.Request.HasFormContentType || h.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            throw EditorialException.Invalid("Upload one multipart file with explicit consentToProcessing=true.");
        IFormCollection form;
        try
        {
            form = await h.Request.ReadFormAsync(new FormOptions
            {
                MultipartBodyLengthLimit = AudioValidation.MaximumBytes,
                ValueLengthLimit = 1024,
                ValueCountLimit = 4,
                MultipartHeadersLengthLimit = 4096,
                MultipartBoundaryLengthLimit = 128
            }, ct);
        }
        catch (InvalidDataException) { throw EditorialException.Invalid("The multipart upload exceeds its file, field or header limits."); }
        if (form.Count != 1 || form.Files.Count != 1 || form.Files[0].Name != "file" ||
            form["consentToProcessing"].Count != 1 || form["consentToProcessing"][0] != "true")
            throw EditorialException.Invalid("Upload exactly one file and consentToProcessing=true.");
        var file = form.Files[0];
        if (file.Length is < 12 or > AudioValidation.MaximumBytes)
            throw EditorialException.Invalid("Audio files must be between 12 bytes and 20 MiB.");
        await using var source = file.OpenReadStream();
        return TypedResults.Ok(new ApiResponse<RecordingDto>(await s.UploadAsync(h.Actor(), workspaceId, executiveId,
            true, file.FileName, file.ContentType, source, ct)));
    }

    private static Guid Key(string value) =>
        Guid.TryParseExact(value, "D", out var key) && key != Guid.Empty
            ? key : throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID in canonical hyphenated form.");
}
