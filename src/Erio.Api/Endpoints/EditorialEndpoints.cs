using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Generation;
using Erio.Application.Capture;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http.Features;

namespace Erio.Api.Endpoints;

internal static class EditorialEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) => TypedResults.Ok(new ApiResponse<T>(await task));

    public static void MapEditorial(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/workspaces", (HttpContext h, EditorialService s, CancellationToken ct) => Reply(s.WorkspacesAsync(h.Actor(), ct)));
        var w = api.MapGroup("/workspaces/{workspaceId:guid}");
        w.MapGet("/executives", (Guid workspaceId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ExecutivesAsync(h.Actor(), workspaceId, ct)));
        w.MapPost("/executives", (Guid workspaceId, CreateExecutiveRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateExecutiveAsync(h.Actor(), workspaceId, r, ct)));
        w.MapPost("/profile-dictation", DictateProfileAsync)
            .WithMetadata(new ProfileDictationUploadMetadata(), new RequestSizeLimitAttribute(AudioValidation.MaximumRequestBytes))
            .Accepts<RecordingUploadForm>("multipart/form-data")
            .Produces<ApiResponse<ProfileDictationDto>>();
        w.MapGet("/audit", (Guid workspaceId, HttpContext h, EditorialService s, CancellationToken ct) => Reply(s.AuditAsync(h.Actor(), workspaceId, ct)));
        var e = w.MapGroup("/executives/{executiveId:guid}");
        e.MapPut("", (Guid workspaceId, Guid executiveId, UpdateExecutiveRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.UpdateExecutiveAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapGet("/insights", (Guid workspaceId, Guid executiveId, string? search, string? topic, string? status, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.InsightsAsync(h.Actor(), workspaceId, executiveId, search, topic, status, ct)));
        e.MapPost("/insights", (Guid workspaceId, Guid executiveId, CreateInsightRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateInsightAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapPut("/insights/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, CorrectInsightRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CorrectInsightAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/insights/{id:guid}/delete", async (Guid workspaceId, Guid executiveId, Guid id, VersionRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
        {
            await s.DeleteInsightAsync(h.Actor(), workspaceId, executiveId, id, r, ct);
            return TypedResults.Ok(new ApiResponse<object>(new { deleted = true }));
        });
        e.MapGet("/excerpts", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ExcerptsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/excerpts", (Guid workspaceId, Guid executiveId, CreateExcerptRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateExcerptAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapGet("/excerpts/eligible", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.EligibleExcerptsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/excerpts/{id:guid}/clear", (Guid workspaceId, Guid executiveId, Guid id, ClearanceRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ClearanceAsync(h.Actor(), workspaceId, executiveId, id, r, true, ct)));
        e.MapPost("/excerpts/{id:guid}/revoke", (Guid workspaceId, Guid executiveId, Guid id, ClearanceRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ClearanceAsync(h.Actor(), workspaceId, executiveId, id, r, false, ct)));
        e.MapGet("/excerpts/{id:guid}/history", (Guid workspaceId, Guid executiveId, Guid id, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ClearanceHistoryAsync(h.Actor(), workspaceId, executiveId, id, ct)));
        e.MapGet("/signals", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.SignalsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/signals", (Guid workspaceId, Guid executiveId, CreateSignalRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateSignalAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapPut("/signals/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, UpdateSignalRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.UpdateSignalAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapGet("/drafts", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.DraftsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/drafts", (Guid workspaceId, Guid executiveId, CreateDraftRequest r, HttpContext h, EditorialService s, GenerationRuntime runtime, CancellationToken ct) =>
        {
            if (!runtime.SynchronousAllowed)
                throw EditorialException.Conflict("asyncGenerationRequired", "Use durable generation jobs for the selected provider. No deterministic fallback is used.");
            return Reply(s.CreateDraftAsync(h.Actor(), workspaceId, executiveId, r, ct));
        });
        e.MapGet("/drafts/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.DraftAsync(h.Actor(), workspaceId, executiveId, id, ct)));
        e.MapPut("/drafts/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, EditDraftRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.EditDraftAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapGet("/drafts/{id:guid}/versions", (Guid workspaceId, Guid executiveId, Guid id, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.VersionsAsync(h.Actor(), workspaceId, executiveId, id, ct)));
        e.MapPost("/drafts/{id:guid}/claims/check", (Guid workspaceId, Guid executiveId, Guid id, ResolveClaimRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ResolveClaimAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/drafts/{id:guid}/submit", (Guid workspaceId, Guid executiveId, Guid id, DraftCommandRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.SubmitAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/drafts/{id:guid}/request-changes", (Guid workspaceId, Guid executiveId, Guid id, DraftCommandRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.RequestChangesAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/drafts/{id:guid}/approve", (Guid workspaceId, Guid executiveId, Guid id, DraftCommandRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.ApproveAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/drafts/{id:guid}/export", (Guid workspaceId, Guid executiveId, Guid id, ExportRequest r,
            [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, HttpContext h, EditorialService s, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
                throw EditorialException.Invalid("Idempotency-Key must be a UUID in canonical hyphenated form.");
            return Reply(s.ExportAsync(h.Actor(), workspaceId, executiveId, id, key, r, ct));
        });
    }

    private static async Task<Ok<ApiResponse<ProfileDictationDto>>> DictateProfileAsync(
        Guid workspaceId, HttpContext h, WorkspaceGate gate, CaptureRuntime runtime,
        ISpeechTranscriber speech, CancellationToken ct)
    {
        // The upload guard authorizes before form buffering. Recheck here and
        // after the external provider call so revoked access cannot return text.
        var actor = h.Actor();
        await gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Admin,
            _ => Task.FromResult(true), ct);
        runtime.Speech.Require("speech");
        if (!h.Request.HasFormContentType ||
            h.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            throw EditorialException.Invalid("Send one audio file with explicit consentToProcessing=true.");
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
        catch (InvalidDataException) { throw EditorialException.Invalid("The audio upload exceeds its file, field or header limits."); }
        if (form.Count != 2 || form.Files.Count != 1 || form.Files[0].Name != "file" ||
            form["consentToProcessing"].Count != 1 || form["consentToProcessing"][0] != "true" ||
            form["locale"].Count != 1)
            throw EditorialException.Invalid("Send one audio file, a locale and explicit consentToProcessing=true.");
        var locale = form["locale"][0];
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > 20 ||
            locale.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw EditorialException.Invalid("Choose a supported speech locale.");
        var file = form.Files[0];
        await using var source = file.OpenReadStream();
        await using var buffer = await AudioValidation.ReadAsync(source, ct);
        var mime = AudioValidation.Validate(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)), file.ContentType);
        try
        {
            var result = await speech.TranscribeAsync(buffer, mime, locale, ct);
            await gate.RunAsync(actor.AccountId, workspaceId, null, Capability.Admin,
                _ => Task.FromResult(true), ct);
            if (result.Status != "readyForCorrection" || string.IsNullOrWhiteSpace(result.Text))
                throw new EditorialException(503, "speechNoTranscript", "Speech returned no transcript. Record again or use the text fields.");
            if (result.Text.Length > 8000)
                throw new EditorialException(503, "speechTranscriptTooLong", "The transcript exceeds a profile field. Record a shorter answer.");
            return TypedResults.Ok(new ApiResponse<ProfileDictationDto>(new(result.Text)));
        }
        catch (Exception ex) when (ex is ProviderFailureException or ProviderOutputException)
        {
            throw new EditorialException(503, "speechProviderFailed", "Speech processing failed. The profile was not changed; record again or use text.");
        }
    }
}
