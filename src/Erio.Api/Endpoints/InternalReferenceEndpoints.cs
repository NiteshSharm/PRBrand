using Erio.Api.Auth;
using Erio.Application;
using Erio.Contracts;

namespace Erio.Api.Endpoints;

internal static class InternalReferenceEndpoints
{
    public static void MapInternalReference(this WebApplication app)
    {
        var routes = app.MapGroup(
            "/api/workspaces/{workspaceId:guid}/executives/{executiveId:guid}/internal")
            .RequireAuthorization();
        routes.MapPost("/query", async (
            Guid workspaceId, Guid executiveId, InternalQueryRequest request,
            HttpContext http, EditorialService service, CancellationToken cancellationToken) =>
            TypedResults.Ok(new ApiResponse<InternalAnswerDto>(await service.QueryInternalAsync(
                http.Actor(), workspaceId, executiveId, request, cancellationToken))));
        routes.MapPost("/library-export", async (
            Guid workspaceId, Guid executiveId, HttpContext http,
            EditorialService service, CancellationToken cancellationToken) =>
            TypedResults.Ok(new ApiResponse<InsightDto[]>(await service.ExportInternalLibraryAsync(
                http.Actor(), workspaceId, executiveId, cancellationToken))));
    }
}
