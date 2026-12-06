using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Capture;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal static class ChiefDictationEndpoints
{
    public static void MapChiefDictation(this WebApplication app)
    {
        var chief = app.MapGroup("/api/chief").RequireAuthorization();
        chief.MapPost("/dictation", (HttpContext http, ChiefService service,
                CaptureRuntime runtime, ISpeechTranscriber speech, CancellationToken ct) =>
                DictateAsync(null, http, service, runtime, speech, ct))
            .WithMetadata(new ChiefDictationUploadMetadata(),
                new RequestSizeLimitAttribute(AudioValidation.MaximumRequestBytes))
            .Accepts<RecordingUploadForm>("multipart/form-data")
            .Produces<ApiResponse<ChiefDictationDto>>();
        chief.MapPost("/conversations/{conversationId:guid}/dictation", (Guid conversationId,
                HttpContext http, ChiefService service, CaptureRuntime runtime,
                ISpeechTranscriber speech, CancellationToken ct) =>
                DictateAsync(conversationId, http, service, runtime, speech, ct))
            .WithMetadata(new ChiefDictationUploadMetadata(),
                new RequestSizeLimitAttribute(AudioValidation.MaximumRequestBytes))
            .Accepts<RecordingUploadForm>("multipart/form-data")
            .Produces<ApiResponse<ChiefDictationDto>>();
    }

    private static async Task<Ok<ApiResponse<ChiefDictationDto>>> DictateAsync(Guid? conversationId,
        HttpContext http, ChiefService service, CaptureRuntime runtime,
        ISpeechTranscriber speech, CancellationToken ct)
    {
        var actor = http.Actor();
        await service.AuthorizeDictationAsync(actor, conversationId, ct);
        runtime.Speech.Require("speech");
        if (!http.Request.HasFormContentType ||
            http.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            throw EditorialException.Invalid("Send one audio file, a locale and explicit consentToProcessing=true.");
        IFormCollection form;
        try
        {
            form = await http.Request.ReadFormAsync(new FormOptions
            {
                MultipartBodyLengthLimit = AudioValidation.MaximumBytes,
                ValueLengthLimit = 1024,
                ValueCountLimit = 4,
                MultipartHeadersLengthLimit = 4096,
                MultipartBoundaryLengthLimit = 128
            }, ct);
        }
        catch (InvalidDataException)
        {
            throw EditorialException.Invalid("The audio upload exceeds its file, field or header limits.");
        }
        if (form.Count != 2 || form.Files.Count != 1 || form.Files[0].Name != "file" ||
            form["consentToProcessing"].Count != 1 || form["consentToProcessing"][0] != "true" ||
            form["locale"].Count != 1)
            throw EditorialException.Invalid("Send one audio file, a locale and explicit consentToProcessing=true.");
        var locale = form["locale"][0];
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > 20 ||
            locale.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw EditorialException.Invalid("Choose a supported speech locale.");
        await using var source = form.Files[0].OpenReadStream();
        await using var buffer = await AudioValidation.ReadAsync(source, ct);
        var mime = AudioValidation.Validate(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)),
            form.Files[0].ContentType);
        await service.AuditDictationAsync(actor, conversationId, "chief.speech.dispatched", ct);
        try
        {
            var result = await speech.TranscribeAsync(buffer, mime, locale, ct);
            await service.AuthorizeDictationAsync(actor, conversationId, ct);
            if (result.Status != "readyForCorrection" || string.IsNullOrWhiteSpace(result.Text))
                throw new EditorialException(503, "speechNoTranscript",
                    "Speech returned no transcript. Record again or use text.");
            if (result.Text.Length > 4000)
                throw new EditorialException(503, "speechTranscriptTooLong",
                    "The transcript exceeds an intake turn. Record a shorter answer.");
            await service.AuditDictationAsync(actor, conversationId, "chief.speech.succeeded", ct);
            return TypedResults.Ok(new ApiResponse<ChiefDictationDto>(new(result.Text)));
        }
        catch (EditorialException ex) when (ex.Status == 503)
        {
            await service.AuditDictationAsync(actor, conversationId, "chief.speech.failed", ct);
            throw;
        }
        catch (Exception ex) when (ex is ProviderFailureException or ProviderOutputException)
        {
            await service.AuditDictationAsync(actor, conversationId, "chief.speech.failed", ct);
            throw new EditorialException(503, "speechProviderFailed",
                "Speech processing failed. No intake text was saved; record again or use text.");
        }
    }
}
