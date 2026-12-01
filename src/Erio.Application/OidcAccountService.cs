using System.Buffers.Binary;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Erio.Application.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

// Constructed only after protocol/token validation, not from an HTTP account DTO.
public sealed record ValidatedOidcIdentity(
    string Issuer, string Subject, string Name, string Email, bool EmailVerified);

public sealed class OidcAccountService(EditorialDbContext db)
{
    public async Task<Account> OnboardAsync(ValidatedOidcIdentity identity, CancellationToken ct = default)
    {
        Validation.Text(identity.Issuer, "issuer", 400);
        Validation.Text(identity.Subject, "subject", 200);
        Validation.Text(identity.Name, "name", 200);
        if (!Uri.TryCreate(identity.Issuer, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != "https" || !string.IsNullOrEmpty(issuer.UserInfo) ||
            !string.IsNullOrEmpty(issuer.Fragment) || !string.IsNullOrEmpty(issuer.Query))
            throw EditorialException.Invalid("A validated HTTPS OIDC issuer is required.");
        var email = string.IsNullOrWhiteSpace(identity.Email) ? "" : AccessValidation.Email(identity.Email);
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // A per-identity database lock and the unique persisted binary key
        // make simultaneous first logins create one account, never an email merge.
        var identityKey = IdentityKey(identity.Issuer, identity.Subject);
        var key = "Erio.Oidc." + Convert.ToHexStringLower(identityKey);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = {key}, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51000, 'Identity onboarding is busy.', 1;
            """, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.OidcIdentityKey == identityKey, ct);
        // Defense in depth against corrupt data, unexpected SQL encoding, or a
        // hash collision. Never issue a principal without exact ordinal binding.
        if (account is not null &&
            (!string.Equals(account.OidcIssuer, identity.Issuer, StringComparison.Ordinal) ||
             !string.Equals(account.OidcSubject, identity.Subject, StringComparison.Ordinal)))
            throw EditorialException.Denied();
        if (account is { Active: false }) throw EditorialException.Denied();
        if (account is null)
        {
            account = new Account
            {
                Id = Guid.NewGuid(),
                OidcIssuer = identity.Issuer,
                OidcSubject = identity.Subject
            };
            db.Accounts.Add(account);
        }
        account.Name = identity.Name;
        account.Email = email;
        account.EmailVerified = email.Length > 0 && identity.EmailVerified;
        // No organization, membership, role, or grant is inferred from claims.
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return account;
    }

    private static byte[] IdentityKey(string issuer, string subject)
    {
        var issuerBytes = Encoding.Unicode.GetBytes(issuer);
        var subjectBytes = Encoding.Unicode.GetBytes(subject);
        var tuple = new byte[8 + issuerBytes.Length + subjectBytes.Length];
        // SQL CONVERT(binary(4), DATALENGTH(nvarchar)) is big-endian; nvarchar
        // itself is UTF-16LE. Lengths count bytes and include trailing spaces.
        BinaryPrimitives.WriteInt32BigEndian(tuple, issuerBytes.Length);
        issuerBytes.CopyTo(tuple.AsSpan(4));
        BinaryPrimitives.WriteInt32BigEndian(tuple.AsSpan(4 + issuerBytes.Length), subjectBytes.Length);
        subjectBytes.CopyTo(tuple.AsSpan(8 + issuerBytes.Length));
        return SHA256.HashData(tuple);
    }
}

internal static class AccessValidation
{
    public static string Email(string? value)
    {
        Validation.Text(value, "email", 320);
        var email = value!.Trim();
        if (!MailAddress.TryCreate(email, out var parsed) ||
            !string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase) ||
            email.Any(char.IsWhiteSpace))
            throw EditorialException.Invalid("email must be a single email address without a display name.");
        return email;
    }

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();
}
