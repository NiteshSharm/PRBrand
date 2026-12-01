using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Generation;
using Erio.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal static class GenerationEndpoints
{
    public static void MapGeneration(this WebApplication app)
    {
        var routes = app.MapGroup("/api/workspaces/{workspaceId:guid}/executives/{executiveId:guid}")
            .RequireAuthorization();
        routes.MapPost("/generation-jobs", async (
            Guid workspaceId, Guid executiveId, CreateDraftRequest request,
            [FromHeader(Name = "Idempotency-Key")] string key,
            HttpContext http, GenerationService service, CancellationToken ct) =>
        {
            var job = await service.CreateAsync(http.Actor(), workspaceId, executiveId, request, Key(key), ct);
            return TypedResults.Accepted(Location(workspaceId, executiveId, job.Id), new ApiResponse<JobDto>(job));
        });
        routes.MapPost("/internal/generation-jobs", async (
            Guid workspaceId, Guid executiveId, CreateInternalDraftRequest request,
            [FromHeader(Name = "Idempotency-Key")] string key,
            HttpContext http, GenerationService service, CancellationToken ct) =>
        {
            var job = await service.CreateInternalAsync(http.Actor(), workspaceId, executiveId, request, Key(key), ct);
            return TypedResults.Accepted(Location(workspaceId, executiveId, job.Id), new ApiResponse<JobDto>(job));
        });
        routes.MapPost("/drafts/{id:guid}/revision-jobs", async (
            Guid workspaceId, Guid executiveId, Guid id, ReviseDraftRequest request,
            [FromHeader(Name = "Idempotency-Key")] string key,
            HttpContext http, GenerationService service, CancellationToken ct) =>
        {
            var job = await service.ReviseAsync(http.Actor(), workspaceId, executiveId, id, request, Key(key), ct);
            return TypedResults.Accepted(Location(workspaceId, executiveId, job.Id), new ApiResponse<JobDto>(job));
        });
        routes.MapPost("/internal/drafts/{id:guid}/export", async (
            Guid workspaceId, Guid executiveId, Guid id, ExportRequest request,
            [FromHeader(Name = "Idempotency-Key")] string key,
            HttpContext http, EditorialService service, CancellationToken ct) =>
            TypedResults.Ok(new ApiResponse<ExportDto>(await service.ExportInternalDraftAsync(
                http.Actor(), workspaceId, executiveId, id, Key(key), request, ct))));
    }

    private static string Location(Guid workspace, Guid executive, Guid job) =>
        $"/api/workspaces/{workspace:D}/executives/{executive:D}/jobs/{job:D}";
    private static Guid Key(string key) =>
        Guid.TryParseExact(key, "D", out var value) && value != Guid.Empty
            ? value : throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
}
