using Erio.Api.Auth;
using Erio.Application.Operations;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Erio.Api.Endpoints;

internal static class OperationsEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) => TypedResults.Ok(new ApiResponse<T>(await task));

    public static void MapOperations(this WebApplication app)
    {
        var e = app.MapGroup("/api/workspaces/{workspaceId:guid}/executives/{executiveId:guid}").RequireAuthorization();
        e.MapGet("/queue", (Guid workspaceId, Guid executiveId, HttpContext h, OperationsService s, CancellationToken ct) =>
            Reply(s.QueueAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapGet("/metrics", (Guid workspaceId, Guid executiveId, HttpContext h, OperationsService s, CancellationToken ct) =>
            Reply(s.MetricsAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPost("/active-time", async (Guid workspaceId, Guid executiveId, ActiveTimeRequest r, HttpContext h, OperationsService s, CancellationToken ct) =>
        {
            await s.ActiveTimeAsync(h.Actor(), workspaceId, executiveId, r, ct);
            return TypedResults.Ok(new ApiResponse<object>(new { recorded = true }));
        });
        e.MapGet("/scorecard", (Guid workspaceId, Guid executiveId, HttpContext h, OperationsService s, CancellationToken ct) =>
            Reply(s.ScorecardAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPut("/scorecard/{key}", (Guid workspaceId, Guid executiveId, string key, UpdatePilotMetricRequest r, HttpContext h, OperationsService s, CancellationToken ct) =>
            Reply(s.UpdateScorecardAsync(h.Actor(), workspaceId, executiveId, key, r, ct)));
    }
}
