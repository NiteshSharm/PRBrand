using System.Security.Claims;
using Erio.Api.Infrastructure;
using Erio.Application;
using Erio.Application.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Erio.Api.Auth;

internal sealed record AuthenticationConfiguration(bool OidcConfigured);

internal static class AuthenticationSetup
{
    public const string Cookie = "erio-cookie";
    public const string Oidc = "erio-oidc";

    public static void AddEditorialAuthentication(this WebApplicationBuilder builder)
    {
        var authority = builder.Configuration["Oidc:Authority"];
        var clientId = builder.Configuration["Oidc:ClientId"];
        var configured = Uri.TryCreate(authority, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            !string.IsNullOrWhiteSpace(clientId);
        builder.Services.AddSingleton(new AuthenticationConfiguration(configured));
        var auth = builder.Services.AddAuthentication(Cookie).AddCookie(Cookie, o =>
        {
            o.Cookie.Name = "erio.session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromHours(8);
            o.SlidingExpiration = false;
            o.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = c => ApiProblems.WriteAsync(c.HttpContext, 401, "unauthenticated", "Sign in before using this API."),
                OnRedirectToAccessDenied = c => ApiProblems.WriteAsync(c.HttpContext, 403, "permissionDenied", "This action requires an explicit capability."),
                OnValidatePrincipal = async c =>
                {
                    if ((c.Principal?.HasClaim("erio:local-demo", "true") == true && !LocalDemoGate.AllowsRequest(c.HttpContext)) ||
                        !Guid.TryParse(c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
                        !await c.HttpContext.RequestServices.GetRequiredService<EditorialDbContext>()
                            .Accounts.AnyAsync(x => x.Id == id && x.Active, c.HttpContext.RequestAborted))
                    {
                        c.RejectPrincipal();
                        await c.HttpContext.SignOutAsync(Cookie);
                    }
                }
            };
        });
        if (configured)
            auth.AddOpenIdConnect(Oidc, o =>
            {
                o.Authority = authority;
                o.ClientId = clientId;
                o.ClientSecret = builder.Configuration["Oidc:ClientSecret"];
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.UsePkce = true;
                o.RequireHttpsMetadata = true;
                o.SaveTokens = false;
                o.MapInboundClaims = false;
                o.TokenValidationParameters.ValidateIssuer = true;
                o.TokenValidationParameters.ValidateAudience = true;
                o.SignInScheme = Cookie;
                o.CallbackPath = "/api/auth/callback";
                o.Scope.Clear();
                o.Scope.Add("openid"); o.Scope.Add("profile"); o.Scope.Add("email");
                o.Events.OnTokenValidated = async c =>
                {
                    // First login bootstraps an account ONLY. Configure a trusted
                    // issuer/client; tokens cannot bootstrap workspace authority.
                    try
                    {
                        if (c.Principal is null) { c.Fail("OIDC identity is unavailable."); return; }
                        var identity = OidcIdentityMapper.FromValidatedPrincipal(c.Principal, c.SecurityToken.Issuer);
                        var account = await c.HttpContext.RequestServices.GetRequiredService<OidcAccountService>()
                            .OnboardAsync(identity, c.HttpContext.RequestAborted);
                        c.Principal = Principal(account);
                    }
                    catch (EditorialException) { c.Fail("OIDC identity could not be onboarded."); }
                };
                o.Events.OnRemoteFailure = async c =>
                {
                    c.HandleResponse();
                    await ApiProblems.WriteAsync(c.HttpContext, 401, "oidcFailed", "OIDC sign-in or account onboarding failed.");
                };
            });
        builder.Services.AddAuthorization();
        builder.Services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = "erio.antiforgery";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });
    }

    public static ClaimsPrincipal Principal(Account account, bool localDemo = false)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Id.ToString("D")), new(ClaimTypes.Name, account.Name)
        };
        if (localDemo) claims.Add(new("erio:local-demo", "true"));
        return new(new ClaimsIdentity(claims, Cookie));
    }
}
