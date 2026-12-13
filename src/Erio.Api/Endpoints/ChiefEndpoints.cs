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
        c.MapPost("/{id:guid}/websites", (Guid id, ChiefConversationWebsiteRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefConversationWebsiteService s, CancellationToken ct) =>
            Reply(s.FetchAsync(h.Actor(), id, r, Key(key), ct)));
        c.MapGet("/{id:guid}/websites", (Guid id, HttpContext h,
                ChiefConversationWebsiteService s, CancellationToken ct) =>
            Reply(s.ListAsync(h.Actor(), id, ct)));
        c.MapPost("/{id:guid}/websites/{websiteId:guid}/review",
            (Guid id, Guid websiteId, ChiefConversationWebsiteReviewRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefConversationWebsiteService s, CancellationToken ct) =>
                Reply(s.ReviewAsync(h.Actor(), id, websiteId, r, Key(key), ct)));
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
                s.ValidateAvailabilityRequest(r);
                var prior = await s.ReplayAvailabilityAsync(h.Actor(), id, r, parsedKey, ct);
                if (prior is not null) return TypedResults.Ok(new ApiResponse<ChiefAvailabilitySelectionDto>(prior));
                Guid? freshCheckId = null;
                if (r.Kind == "calendar")
                {
                    var fresh = await google.CalendarFreeBusyAsync(h.Actor(), id,
                        new ChiefCalendarFreeBusyRequest(r.StartUtc, r.EndUtc, r.CalendarReadConsent), ct);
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
        p.MapPost("/{projectId:guid}/websites",
            (Guid workspaceId, Guid projectId, ChiefProjectWebsiteRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefWebsiteService s, CancellationToken ct) =>
                Reply(s.FetchAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/websites",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefWebsiteService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapDelete("/{projectId:guid}/websites/{websiteId:guid}", async
            (Guid workspaceId, Guid projectId, Guid websiteId, int expectedVersion,
                HttpContext h, ChiefWebsiteService s, CancellationToken ct) =>
            {
                await s.RemoveAsync(h.Actor(), workspaceId, projectId, websiteId, expectedVersion, ct);
                return TypedResults.NoContent();
            });
        p.MapPost("/{projectId:guid}/websites/{websiteId:guid}/review",
            (Guid workspaceId, Guid projectId, Guid websiteId, ChiefProjectWebsiteReviewRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefWebsiteService s, CancellationToken ct) =>
                Reply(s.ReviewAsync(h.Actor(), workspaceId, projectId, websiteId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/research-runs",
            (Guid workspaceId, Guid projectId, ChiefResearchRunRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.StartAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/discovery-runs",
            (Guid workspaceId, Guid projectId, ChiefDiscoveryRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.StartAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/discovery-runs",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/funding-readiness",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.FundingReadinessAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/discovery-runs/{runId:guid}",
            (Guid workspaceId, Guid projectId, Guid runId, HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.GetAsync(h.Actor(), workspaceId, projectId, runId, ct)));
        p.MapDelete("/{projectId:guid}/discovery-runs/{runId:guid}", async
            (Guid workspaceId, Guid projectId, Guid runId, int expectedVersion,
                HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
            {
                await s.DeleteAsync(h.Actor(), workspaceId, projectId, runId, expectedVersion, ct);
                return TypedResults.NoContent();
            });
        p.MapPost("/{projectId:guid}/discovery-runs/{runId:guid}/cancel",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefDiscoveryVersionRequest r,
                HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.CancelAsync(h.Actor(), workspaceId, projectId, runId, r, ct)));
        p.MapPost("/{projectId:guid}/discovery-runs/{runId:guid}/retry",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefDiscoveryVersionRequest r,
                HttpContext h, ChiefDiscoveryService s, CancellationToken ct) =>
                Reply(s.RetryAsync(h.Actor(), workspaceId, projectId, runId, r, ct)));
        p.MapPost("/{projectId:guid}/scout-runs",
            (Guid workspaceId, Guid projectId, ChiefScoutStartRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.StartAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/scout-runs",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/scout-runs/{runId:guid}",
            (Guid workspaceId, Guid projectId, Guid runId, HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.GetAsync(h.Actor(), workspaceId, projectId, runId, ct)));
        p.MapPost("/{projectId:guid}/scout-runs/{runId:guid}/pages/{pageId:guid}/review",
            (Guid workspaceId, Guid projectId, Guid runId, Guid pageId, ChiefScoutPageReviewRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.ReviewPageAsync(h.Actor(), workspaceId, projectId, runId, pageId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/scout-runs/{runId:guid}/cancel",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefScoutVersionRequest r,
                HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.CancelAsync(h.Actor(), workspaceId, projectId, runId, r, ct)));
        p.MapPost("/{projectId:guid}/scout-runs/{runId:guid}/retry",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefScoutVersionRequest r,
                HttpContext h, ChiefScoutService s, CancellationToken ct) =>
                Reply(s.RetryAsync(h.Actor(), workspaceId, projectId, runId, r, ct)));
        p.MapDelete("/{projectId:guid}/scout-runs/{runId:guid}", async
            (Guid workspaceId, Guid projectId, Guid runId, int expectedVersion,
                HttpContext h, ChiefScoutService s, CancellationToken ct) =>
            {
                await s.DeleteAsync(h.Actor(), workspaceId, projectId, runId, expectedVersion, ct);
                return TypedResults.NoContent();
            });
        p.MapGet("/{projectId:guid}/research-runs",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/research-runs/{runId:guid}",
            (Guid workspaceId, Guid projectId, Guid runId, HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.GetAsync(h.Actor(), workspaceId, projectId, runId, ct)));
        p.MapDelete("/{projectId:guid}/research-runs/{runId:guid}", async
            (Guid workspaceId, Guid projectId, Guid runId, int expectedVersion,
                HttpContext h, ChiefResearchService s, CancellationToken ct) =>
            {
                await s.DeleteAsync(h.Actor(), workspaceId, projectId, runId, expectedVersion, ct);
                return TypedResults.NoContent();
            });
        p.MapPost("/{projectId:guid}/research-runs/{runId:guid}/review",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefResearchReviewRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.ReviewAsync(h.Actor(), workspaceId, projectId, runId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/research-runs/{runId:guid}/cancel",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefResearchCancelRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.CancelAsync(h.Actor(), workspaceId, projectId, runId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/research-runs/{runId:guid}/retry",
            (Guid workspaceId, Guid projectId, Guid runId, ChiefResearchRetryRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefResearchService s, CancellationToken ct) =>
                Reply(s.RetryAsync(h.Actor(), workspaceId, projectId, runId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/website-watches",
            (Guid workspaceId, Guid projectId, ChiefWebsiteWatchCreateRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.CreateAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/website-watches",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.ListAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/website-watches/{watchId:guid}",
            (Guid workspaceId, Guid projectId, Guid watchId, HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.GetAsync(h.Actor(), workspaceId, projectId, watchId, ct)));
        p.MapDelete("/{projectId:guid}/website-watches/{watchId:guid}", async
            (Guid workspaceId, Guid projectId, Guid watchId, int expectedVersion,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
            {
                await s.DeleteAsync(h.Actor(), workspaceId, projectId, watchId, expectedVersion, ct);
                return TypedResults.NoContent();
            });
        p.MapPost("/{projectId:guid}/website-watches/{watchId:guid}/pause",
            (Guid workspaceId, Guid projectId, Guid watchId, ChiefWebsiteWatchVersionRequest r,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.PauseAsync(h.Actor(), workspaceId, projectId, watchId, r, ct)));
        p.MapPost("/{projectId:guid}/website-watches/{watchId:guid}/resume",
            (Guid workspaceId, Guid projectId, Guid watchId, ChiefWebsiteWatchResumeRequest r,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.ResumeAsync(h.Actor(), workspaceId, projectId, watchId, r, ct)));
        p.MapPost("/{projectId:guid}/website-watches/{watchId:guid}/stop",
            (Guid workspaceId, Guid projectId, Guid watchId, ChiefWebsiteWatchVersionRequest r,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.StopAsync(h.Actor(), workspaceId, projectId, watchId, r, ct)));
        p.MapGet("/{projectId:guid}/website-watches/{watchId:guid}/checks",
            (Guid workspaceId, Guid projectId, Guid watchId, HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.ChecksAsync(h.Actor(), workspaceId, projectId, watchId, ct)));
        p.MapPost("/{projectId:guid}/website-watches/{watchId:guid}/checks/{checkId:guid}/review",
            (Guid workspaceId, Guid projectId, Guid watchId, Guid checkId,
                ChiefWebsiteWatchCheckReviewRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefWatchService s, CancellationToken ct) =>
                Reply(s.ReviewAsync(h.Actor(), workspaceId, projectId, watchId, checkId,
                    r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/claim",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ClaimAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, Key(key), ct)));
        p.MapGet("/{projectId:guid}/delegation-candidates",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.DelegationCandidatesAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapGet("/{projectId:guid}/grants",
            (Guid workspaceId, Guid projectId, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ProjectGrantsAsync(h.Actor(), workspaceId, projectId, ct)));
        p.MapPost("/{projectId:guid}/grants/{accountId:guid}/revoke",
            (Guid workspaceId, Guid projectId, Guid accountId, VersionRequest r,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.RevokeProjectGrantAsync(h.Actor(), workspaceId, projectId, accountId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments",
            (Guid workspaceId, Guid projectId, ChiefDelegationRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.DelegateAssignmentAsync(h.Actor(), workspaceId, projectId, r, Key(key), ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/accept",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.AcceptAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/decline",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.DeclineAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/start",
            (Guid workspaceId, Guid projectId, Guid assignmentId, VersionRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.StartAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/complete",
            (Guid workspaceId, Guid projectId, Guid assignmentId, ChiefAssignmentCompleteRequest r, HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.CompleteAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/submit",
            (Guid workspaceId, Guid projectId, Guid assignmentId, ChiefAssignmentCompleteRequest r,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.SubmitAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/assignments/{assignmentId:guid}/review",
            (Guid workspaceId, Guid projectId, Guid assignmentId, ChiefAssignmentReviewRequest r,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ReviewAssignmentAsync(h.Actor(), workspaceId, projectId, assignmentId, r, ct)));
        p.MapPost("/{projectId:guid}/decisions/{decisionId:guid}/resolve",
            (Guid workspaceId, Guid projectId, Guid decisionId, ChiefDecisionResolveRequest r,
                [FromHeader(Name = "Idempotency-Key")] string key,
                HttpContext h, ChiefService s, CancellationToken ct) =>
                Reply(s.ResolveDecisionAsync(h.Actor(), workspaceId, projectId, decisionId, r, Key(key), ct)));
        api.MapGet("/today", (HttpContext h, ChiefService s, CancellationToken ct) =>
            Reply(s.TodayAsync(h.Actor(), ct)));
    }
}
