using System.Runtime.CompilerServices;
using System.Security.Claims;
using Erio.Application;

[assembly: InternalsVisibleTo("Erio.Api.Tests")]

namespace Erio.Api.Auth;

internal static class OidcIdentityMapper
{
    // Called only by OnTokenValidated. Issuer comes from the validated security
    // token, never a request, email domain, workspace claim, or name identifier.
    public static ValidatedOidcIdentity FromValidatedPrincipal(ClaimsPrincipal principal, string issuer)
    {
        static string? Single(ClaimsPrincipal p, string type)
        {
            var claims = p.FindAll(type).ToArray();
            return claims.Length == 1 ? claims[0].Value : null;
        }
        var subject = Single(principal, "sub");
        if (string.IsNullOrWhiteSpace(subject))
            throw EditorialException.Invalid("A unique validated OIDC subject is required.");
        var email = Single(principal, "email") ?? "";
        var name = Single(principal, "name");
        return new(issuer, subject, string.IsNullOrWhiteSpace(name) ? "New account" : name, email,
            Single(principal, "email_verified") == "true");
    }
}
