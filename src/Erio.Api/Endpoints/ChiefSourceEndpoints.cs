using Erio.Api.Auth;
using Erio.Application;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal sealed record ChiefSourceUploadForm(IFormFile File);

internal static class ChiefSourceEndpoints
{
    public static void MapChiefSources(this WebApplication app)
    {
        var group = app.MapGroup("/api/chief/conversations/{conversationId:guid}/sources")
            .RequireAuthorization();
        group.MapPost("", UploadAsync)
            .WithMetadata(new ChiefSourceUploadMetadata(),
                new RequestSizeLimitAttribute(ChiefDocumentExtractor.MaximumRequestBytes))
            .Accepts<ChiefSourceUploadForm>("multipart/form-data")
            .Produces<ApiResponse<ChiefSourceDto>>();
        group.MapGet("", async (Guid conversationId, HttpContext h, ChiefSourceService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefSourceSummaryDto[]>(
                await service.ListAsync(h.Actor(), conversationId, ct))));
        group.MapGet("/{sourceId:guid}", async (Guid conversationId, Guid sourceId,
                HttpContext h, ChiefSourceService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ChiefSourceDto>(
                await service.GetAsync(h.Actor(), conversationId, sourceId, ct))));
        group.MapDelete("/{sourceId:guid}", async (Guid conversationId, Guid sourceId,
            HttpContext h, ChiefSourceService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(h.Actor(), conversationId, sourceId, ct);
            return TypedResults.Ok(new ApiResponse<object>(new { deleted = true }));
        });
    }

    private static async Task<Ok<ApiResponse<ChiefSourceDto>>> UploadAsync(Guid conversationId,
        [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
        HttpContext h, ChiefSourceService service, CancellationToken ct)
    {
        if (!Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
        if (!h.Request.HasFormContentType ||
            h.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            throw EditorialException.Invalid("Upload exactly one multipart document file.");
        IFormCollection form;
        try
        {
            form = await h.Request.ReadFormAsync(new FormOptions
            {
                MultipartBodyLengthLimit = ChiefDocumentExtractor.MaximumBytes,
                ValueLengthLimit = 1024,
                ValueCountLimit = 1,
                MultipartHeadersLengthLimit = 4096,
                MultipartBoundaryLengthLimit = 128
            }, ct);
        }
        catch (InvalidDataException)
        {
            throw EditorialException.Invalid("The document exceeds its file, field or header limits.");
        }
        if (form.Count != 0 || form.Files.Count != 1 || form.Files[0].Name != "file")
            throw EditorialException.Invalid("Upload exactly one document file.");
        var file = form.Files[0];
        if (file.Length is < 1 or > ChiefDocumentExtractor.MaximumBytes)
            throw EditorialException.Invalid("Choose one document no larger than 2 MiB.");
        await using var source = file.OpenReadStream();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await source.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > ChiefDocumentExtractor.MaximumBytes)
                throw EditorialException.Invalid("Choose one document no larger than 2 MiB.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
        var result = await service.ImportAsync(h.Actor(), conversationId, key,
            file.FileName, file.ContentType, buffer.ToArray(), ct);
        return TypedResults.Ok(new ApiResponse<ChiefSourceDto>(result));
    }
}
