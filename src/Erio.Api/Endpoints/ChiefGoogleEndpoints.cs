using Erio.Api.Auth;
using Erio.Application;
using Erio.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal static class ChiefGoogleEndpoints
{
    public static void MapChiefGoogle(this WebApplication app)
    {
        var google = app.MapGroup("/api/chief/google").RequireAuthorization();
        google.MapPost("/connect", async (ChiefGoogleConnectRequest request,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleConnectDto>(
                await service.StartAsync(h.Actor(), request.ConversationId, ct))));
        google.MapPost("/capabilities/{capability}/connect", async (string capability,
                ChiefGoogleConnectRequest request, HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
        {
            if (capability is not ("gmail" or "calendar"))
                throw EditorialException.Invalid("Choose Gmail or Calendar capability.");
            return TypedResults.Ok(new ApiResponse<ChiefGoogleConnectDto>(
                await service.StartAsync(h.Actor(), request.ConversationId, ct, capability)));
        });
        google.MapGet("/callback", async ([FromQuery] string state, [FromQuery] string? code,
            [FromQuery] string? error,
            HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
        {
            if (error is not null)
            {
                if (error != "access_denied") throw EditorialException.Invalid("Google returned an unsupported authorization error.");
                var deniedConversation = await service.DenyAsync(h.Actor(), state, ct);
                return Results.Redirect($"/?google=denied&conversationId={deniedConversation:D}");
            }
            var conversationId = await service.CompleteAsync(h.Actor(), state, code ?? "", ct);
            return Results.Redirect($"/?google=connected&conversationId={conversationId:D}");
        });
        google.MapGet("/connections", async (HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleCapabilityConnectionDto[]>(
                await service.ConnectionsAsync(h.Actor(), ct))));
        google.MapGet("/connection", async (HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleConnectionDto>(
                await service.ConnectionAsync(h.Actor(), ct))));
        google.MapDelete("/connection", async (HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleDisconnectDto>(
                await service.DisconnectAsync(h.Actor(), ct))));

        var drive = app.MapGroup("/api/chief/conversations/{conversationId:guid}/google/drive-selections")
            .RequireAuthorization();
        drive.MapPost("", async (Guid conversationId, ChiefGoogleDriveSelectRequest request,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleDriveSelectionDto>(
                await service.SelectDriveFileAsync(h.Actor(), conversationId, request.FileId, ct))));
        drive.MapGet("", async (Guid conversationId, HttpContext h,
                ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGoogleDriveSelectionDto[]>(
                await service.DriveSelectionsAsync(h.Actor(), conversationId, ct))));
        drive.MapDelete("/{fileId}", async (Guid conversationId, string fileId,
            HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
        {
            await service.RemoveDriveSelectionAsync(h.Actor(), conversationId, fileId, ct);
            return TypedResults.Ok(new ApiResponse<object>(new { removed = true }));
        });
        drive.MapPost("/{fileId}/import", async (Guid conversationId, string fileId,
                [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
                throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
            return TypedResults.Ok(new ApiResponse<ChiefSourceDto>(
                await service.ImportDriveFileAsync(h.Actor(), conversationId, fileId, key, ct)));
        });

        var gmail = app.MapGroup("/api/chief/conversations/{conversationId:guid}/google/gmail")
            .RequireAuthorization();
        gmail.MapPost("/search", async (Guid conversationId, ChiefGmailSearchRequest request,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGmailSearchDto>(
                await service.SearchGmailAsync(h.Actor(), conversationId, request, ct))));
        gmail.MapPost("/preview", async (Guid conversationId, ChiefGmailMessageRequest request,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefGmailPreviewDto>(
                await service.PreviewGmailAsync(h.Actor(), conversationId, request, ct))));
        gmail.MapPost("/import", async (Guid conversationId, ChiefGmailImportRequest request,
                [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
                throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
            return TypedResults.Ok(new ApiResponse<ChiefSourceDto>(
                await service.ImportGmailAsync(h.Actor(), conversationId, request, key, ct)));
        });
        app.MapPost("/api/chief/conversations/{conversationId:guid}/google/calendar/freebusy",
            async (Guid conversationId, ChiefCalendarFreeBusyRequest request,
                HttpContext h, ChiefGoogleService service, CancellationToken ct) =>
                TypedResults.Ok(new ApiResponse<ChiefCalendarFreeBusyDto>(
                    await service.CalendarFreeBusyAsync(h.Actor(), conversationId, request, ct))))
            .RequireAuthorization();
    }
}
