using Erio.Api.Auth;
using Erio.Application;
using Erio.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Erio.Api.Endpoints;

internal static class AccessEndpoints
{
    private static async Task<Ok<ApiResponse<T>>> Reply<T>(Task<T> task) => TypedResults.Ok(new ApiResponse<T>(await task));

    public static void MapAccess(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/organizations", (HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.OrganizationsAsync(h.Actor(), ct)));
        api.MapPost("/organizations", (CreateOrganizationRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateOrganizationAsync(h.Actor(), r, ct)));
        api.MapPost("/workspaces", (CreateWorkspaceRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateWorkspaceAsync(h.Actor(), r, ct)));
        api.MapPost("/invitations/accept", (AcceptInvitationRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.AcceptInvitationAsync(h.Actor(), r, ct)));
        var w = api.MapGroup("/workspaces/{workspaceId:guid}");
        w.MapGet("/members", (Guid workspaceId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.MembersAsync(h.Actor(), workspaceId, ct)));
        w.MapPut("/members/{accountId:guid}", (Guid workspaceId, Guid accountId, UpdateMemberRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.UpdateMemberAsync(h.Actor(), workspaceId, accountId, r, ct)));
        w.MapGet("/invitations", (Guid workspaceId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.InvitationsAsync(h.Actor(), workspaceId, ct)));
        w.MapPost("/invitations", (Guid workspaceId, CreateInvitationRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.CreateInvitationAsync(h.Actor(), workspaceId, r, ct)));
        w.MapPost("/invitations/{id:guid}/revoke", (Guid workspaceId, Guid id, VersionRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.RevokeInvitationAsync(h.Actor(), workspaceId, id, r, ct)));
        var e = w.MapGroup("/executives/{executiveId:guid}");
        e.MapGet("/private-access", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.PrivateAccessAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapGet("/private-access/candidates", (Guid workspaceId, Guid executiveId, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.PrivateAccessCandidatesAsync(h.Actor(), workspaceId, executiveId, ct)));
        e.MapPut("/private-access", (Guid workspaceId, Guid executiveId, SetPrivateAccessRequest r, HttpContext h, EditorialService s, CancellationToken ct) =>
            Reply(s.SetPrivateAccessAsync(h.Actor(), workspaceId, executiveId, r, ct)));
    }
}
