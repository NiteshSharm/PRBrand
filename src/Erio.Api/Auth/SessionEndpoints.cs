using System.Security.Claims;
using Erio.Api.Infrastructure;
using Erio.Application;
using Erio.Application.Generation;
using Erio.Application.Persistence;
using Erio.Application.Capture;
using Erio.Contracts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Erio.Api.Auth;

internal static class SessionEndpoints
{
    public static void MapSession(this WebApplication app)
    {
        app.MapGet("/api/session", async (HttpContext http, IAntiforgery csrf, EditorialDbContext db,
            EditorialService service, AuthenticationConfiguration config, CaptureRuntime capture, GenerationRuntime generation) =>
        {
            var tokens = csrf.GetAndStoreTokens(http);
            var demo = LocalDemoGate.AllowsRequest(http);
            AccountDto? user = null;
            WorkspaceDto[] workspaces = [];
            if (http.User.Identity?.IsAuthenticated == true && Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            {
                var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Active, http.RequestAborted);
                if (account is not null)
                {
                    user = new(account.Id, account.Name, account.Email);
                    workspaces = await service.WorkspacesAsync(new(id, http.TraceIdentifier), http.RequestAborted);
                }
            }
            DemoPersonaDto[] personas = demo
                ? [new(DemoIds.Owner, "Owner — Avery Morgan"), new(DemoIds.Editor, "Editor — Sam Rivera"),
                    new(DemoIds.Approver, "Approver — Quinn Taylor"), new(DemoIds.Admin, "Admin — Alex Brooks"),
                    new(DemoIds.Outsider, "Outsider — Casey Chen")]
                : [];
            return TypedResults.Ok(new ApiResponse<SessionDto>(new(user is not null, demo, config.OidcConfigured,
                tokens.RequestToken!, user, personas, workspaces,
                new ProviderDto[] { new("drafting", generation.Mode, generation.Configured ? "ready" : "notConfigured",
                    generation.SynchronousAllowed ? "Deterministic local drafting; no live model verification." :
                        "Production drafting uses durable jobs. Provider connectivity is not checked here.") }
                    .Concat(capture.Status()).ToArray())));
        }).AllowAnonymous();

        app.MapGet("/api/auth/login", async (HttpContext http, AuthenticationConfiguration config) =>
        {
            if (!config.OidcConfigured)
                await ApiProblems.WriteAsync(http, 503, "notConfigured", "OIDC is not configured. No fallback identity is selected.");
            else
                await http.ChallengeAsync(AuthenticationSetup.Oidc, new AuthenticationProperties { RedirectUri = "/" });
        }).AllowAnonymous().ProducesProblem(503);

        app.MapPost("/api/auth/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(AuthenticationSetup.Cookie);
            return TypedResults.Ok(new ApiResponse<object>(new { signedOut = true }));
        }).RequireAuthorization();

#if DEBUG || ENABLE_LOCAL_DEMO
        app.MapPost("/api/auth/demo", async (DemoLoginRequest request, HttpContext http, EditorialDbContext db) =>
        {
            if (!LocalDemoGate.AllowsRequest(http)) throw EditorialException.Missing();
            Guid[] allowed = [DemoIds.Owner, DemoIds.Editor, DemoIds.Approver, DemoIds.Admin, DemoIds.Outsider];
            if (!allowed.Contains(request.PersonaId)) throw EditorialException.Invalid("Select a known synthetic persona.");
            var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.PersonaId && x.Active, http.RequestAborted)
                ?? throw new EditorialException(503, "demoNotSeeded", "Run the explicit local migration and demo-seed CLI first.");
            await http.SignInAsync(AuthenticationSetup.Cookie, AuthenticationSetup.Principal(account, localDemo: true),
                new AuthenticationProperties { IsPersistent = false });
            return TypedResults.Ok(new ApiResponse<AccountDto>(new(account.Id, account.Name, account.Email)));
        }).AllowAnonymous();
#endif
    }

    public static EditorialActor Actor(this HttpContext http)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            throw new EditorialException(401, "unauthenticated", "Sign in before using this API.");
        return new(id, http.TraceIdentifier);
    }
}
