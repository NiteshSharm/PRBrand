using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal static class IntelligenceEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) => TypedResults.Ok(new ApiResponse<T>(await task));

    public static void MapIntelligence(this WebApplication app)
    {
        var e = app.MapGroup("/api/workspaces/{workspaceId:guid}/executives/{executiveId:guid}").RequireAuthorization();
        e.MapGet("/sources", (Guid workspaceId, Guid executiveId, HttpContext h, SourceService s, CancellationToken ct) =>
            Reply(s.ListAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/sources", (Guid workspaceId, Guid executiveId, CreateSourceRequest r, HttpContext h, SourceService s, CancellationToken ct) =>
            Reply(s.CreateAsync(h.Actor(), workspaceId, executiveId, r, ct)));
        e.MapPut("/sources/{id:guid}", (Guid workspaceId, Guid executiveId, Guid id, UpdateSourceRequest r, HttpContext h, SourceService s, CancellationToken ct) =>
            Reply(s.UpdateAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/sources/{id:guid}/run", async (Guid workspaceId, Guid executiveId, Guid id, VersionRequest r,
            [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, HttpContext h, SourceService s, CancellationToken ct) =>
        {
            var job = await s.RunAsync(h.Actor(), workspaceId, executiveId, id, r, Key(idempotencyKey), ct);
            return TypedResults.Accepted($"/api/workspaces/{workspaceId:D}/executives/{executiveId:D}/jobs/{job.Id:D}", new ApiResponse<JobDto>(job));
        });
        e.MapGet("/opportunities", (Guid workspaceId, Guid executiveId, HttpContext h, OpportunityService s, CancellationToken ct) =>
            Reply(s.ListAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/opportunities/match", (Guid workspaceId, Guid executiveId, HttpContext h, OpportunityService s, CancellationToken ct) =>
            Reply(s.MatchAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/opportunities/{id:guid}/action", (Guid workspaceId, Guid executiveId, Guid id, OpportunityActionRequest r, HttpContext h, OpportunityService s, CancellationToken ct) =>
            Reply(s.ActionAsync(h.Actor(), workspaceId, executiveId, id, r, ct)));
        e.MapPost("/opportunities/{id:guid}/generation-jobs", async (Guid workspaceId, Guid executiveId, Guid id, OpportunityDraftRequest r,
            [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, HttpContext h, OpportunityService s, CancellationToken ct) =>
        {
            var job = await s.GenerateAsync(h.Actor(), workspaceId, executiveId, id, r, Key(idempotencyKey), ct);
            return TypedResults.Accepted($"/api/workspaces/{workspaceId:D}/executives/{executiveId:D}/jobs/{job.Id:D}", new ApiResponse<JobDto>(job));
        });
    }

    private static Guid Key(string value) =>
        Guid.TryParseExact(value, "D", out var key) && key != Guid.Empty
            ? key : throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID in canonical hyphenated form.");
}
