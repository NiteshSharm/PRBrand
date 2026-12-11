using System.Diagnostics;
using System.Text.Json;
using Erio.Application;
using Microsoft.EntityFrameworkCore;

namespace Erio.Api.Infrastructure;

internal static class ApiProblems
{
    public static Task WriteAsync(HttpContext http, int status, string code, string detail) =>
        Results.Problem(statusCode: status,
            title: status switch
            {
                400 => "Invalid request",
                401 => "Authentication required",
                403 => "Permission denied",
                404 => "Not found",
                409 => "Conflict",
                503 => "Service unavailable",
                _ => "Request failed"
            },
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = Activity.Current?.Id ?? http.TraceIdentifier
            }).ExecuteAsync(http);

    public static async Task HandleAsync(HttpContext context, RequestDelegate next, ILogger logger)
    {
        try { await next(context); }
        catch (EditorialException e) when (!context.Response.HasStarted)
        {
            await WriteAsync(context, e.Status, e.Code, e.Message);
        }
        catch (DbUpdateConcurrencyException) when (!context.Response.HasStarted)
        {
            await WriteAsync(context, 409, "staleVersion", "Refresh the current version before trying again.");
        }
        catch (Exception e) when (e is BadHttpRequestException or JsonException && !context.Response.HasStarted)
        {
            await WriteAsync(context, 400, "invalidRequest", "The request does not match the typed API contract.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // A disconnected caller receives no response; no private exception is logged.
        }
        catch (Exception e) when (!context.Response.HasStarted)
        {
            logger.LogError("Request failed: {ExceptionType}; correlation {CorrelationId}", e.GetType().Name, context.TraceIdentifier);
            await WriteAsync(context, 500, "requestFailed", "The operation could not be completed. Retry after refreshing, or contact the operator with the trace ID.");
        }
    }
}
