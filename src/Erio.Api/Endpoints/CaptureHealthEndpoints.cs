using Erio.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erio.Api.Endpoints;

internal static class CaptureHealthEndpoints
{
    public static void MapCaptureHealth(this WebApplication app)
    {
        app.MapGet("/health/live", () => TypedResults.Ok(new { status = "live" })).AllowAnonymous();
        app.MapGet("/health/readiness", async (EditorialDbContext db, CancellationToken ct) =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                // This executes SQL and checks the actual ledger schema. It does
                // NOT apply migrations, create databases or contact cloud providers.
                _ = await db.BackgroundJobs.AsNoTracking().Select(x => x.Id).Take(1).ToArrayAsync(timeout.Token);
                return Results.Ok(new { status = "ready", sql = "ready" });
            }
            catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
            {
                return Results.Problem(statusCode: 503, title: "Not ready",
                    detail: "The SQL ledger is unavailable or explicit migrations are pending.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "sqlNotReady",
                        ["traceId"] = System.Diagnostics.Activity.Current?.Id ?? Guid.NewGuid().ToString("N")
                    });
            }
        }).AllowAnonymous();
    }
}
