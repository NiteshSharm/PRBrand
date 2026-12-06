using Erio.Api.Auth;
using Erio.Application;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Erio.Api.Endpoints;

internal static class ChiefEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) =>
        TypedResults.Ok(new ApiResponse<T>(await task));

    private static Guid Key(string raw)
    {
        if (!Guid.TryParseExact(raw, "D", out var key) || key == Guid.Empty)
            throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
        return key;
    }

    public static void MapChief(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        var c = api.MapGroup("/chief/conversations");
        c.MapPost("", (ChiefStartRequest r, [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.StartAsync(h.Actor(), r, Key(key), ct)));
        c.MapGet("", (HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.ListAsync(h.Actor(), ct)));
        c.MapGet("/{id:guid}", (Guid id, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.GetAsync(h.Actor(), id, ct)));
        c.MapPost("/{id:guid}/turns", (Guid id, ChiefTurnRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.AppendAsync(h.Actor(), id, r, Key(key), ct)));
        c.MapPost("/{id:guid}/plan", (Guid id, ChiefPlanRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.RetryAsync(h.Actor(), id, r, ct)));
        c.MapPut("/{id:guid}/proposal", (Guid id, ChiefProposalCorrectionRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.CorrectAsync(h.Actor(), id, r, ct)));
        c.MapPost("/{id:guid}/commit", (Guid id, ChiefCommitRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.CommitAsync(h.Actor(), id, r, Key(key), ct)));
        c.MapPost("/{id:guid}/planning-passages", (Guid id, ChiefPlanningPassageRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefPlanningSelectionService s, CancellationToken ct) =>
            Reply(s.SelectPassageAsync(h.Actor(), id, r, Key(key), ct)));
        c.MapGet("/{id:guid}/planning-passages", (Guid id, HttpContext h,
                ChiefPlanningSelectionService s, CancellationToken ct) =>
            Reply(s.ListPassagesAsync(h.Actor(), id, ct)));
        c.MapDelete("/{id:guid}/planning-passages/{passageId:guid}", async (Guid id, Guid passageId,
                int expectedVersion, [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefPlanningSelectionService s, CancellationToken ct) =>
            {
                await s.RevokePassageAsync(h.Actor(), id, passageId, expectedVersion, Key(key), ct);
                return TypedResults.NoContent();
            });
        c.MapPost("/{id:guid}/availability-selections", async (Guid id,
                ChiefAvailabilitySelectionRequest r, [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefPlanningSelectionService s, ChiefGoogleService google, CancellationToken ct) =>
            {
                var parsedKey = Key(key);
                var prior = await s.ReplayAvailabilityAsync(h.Actor(), id, r, parsedKey, ct);
                if (prior is not null) return TypedResults.Ok(new ApiResponse<ChiefAvailabilitySelectionDto>(prior));
                Guid? freshCheckId = null;
                if (r.Kind == "calendar")
                {
                    var fresh = await google.CalendarFreeBusyAsync(h.Actor(), id,
                        new ChiefCalendarFreeBusyRequest(r.StartUtc, r.EndUtc, true), ct);
                    freshCheckId = fresh.CheckId;
                }
                return TypedResults.Ok(new ApiResponse<ChiefAvailabilitySelectionDto>(
                    await s.SelectAvailabilityAsync(h.Actor(), id, r, parsedKey, freshCheckId, ct)));
            });
        c.MapGet("/{id:guid}/availability-selections", (Guid id, HttpContext h,
                ChiefPlanningSelectionService s, CancellationToken ct) =>
            Reply(s.ListAvailabilityAsync(h.Actor(), id, ct)));
        c.MapDelete("/{id:guid}/availability-selections/{selectionId:guid}", async (Guid id, Guid selectionId,
                int expectedVersion, [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefPlanningSelectionService s, CancellationToken ct) =>
            {
                await s.RevokeAvailabilityAsync(h.Actor(), id, selectionId, expectedVersion, Key(key), ct);
                return TypedResults.NoContent();
            });

        var p = api.MapGroup("/workspaces/{workspaceId:guid}/projects");
        p.MapGet("", (Guid workspaceId, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.ProjectsAsync(h.Actor(), workspaceId, ct)));
        p.MapGet("/{projectId:guid}", (Guid workspaceId, Guid projectId, HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.ProjectAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapPost("/{projectId:guid}/source-passages",
            (Guid workspaceId, Guid projectId, ChiefProjectSourcePassageRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefPassageService s, CancellationToken ct) =>
                Reply(s.TransferAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/source-passages",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefPassageService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/claim",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ClaimAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/start",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.StartAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/complete",
            (Guid workspaceId, Guid projectId, Guid assignmentId, ChiefAssignmentCompleteRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.CompleteAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/decisions/{decisionId:guid}/resolve",
            (Guid workspaceId, Guid projectId, Guid decisionId, ChiefDecisionResolveRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ResolveDecisionAsync(h.Actor(), workspaceId, projectId, decisionId, r, Key(key), ct)));
        api.MapGet("/today", (HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.TodayAsync(h.Actor(), ct)));
    }
}
