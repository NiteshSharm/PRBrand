using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Erio.Application;

internal static partial class Validation
{
    public static string Text(string? value, string name, int maximum, bool required = true)
    {
        if (value is null || value.Length > maximum || (required && string.IsNullOrWhiteSpace(value)) ||
            value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t') ||
            !ValidUtf16(value))
            throw EditorialException.Invalid($"{name} must be valid text, {(required ? "nonempty, " : "")}at most {maximum} UTF-16 characters.");
        return value;
    }

    public static void Version(int expected, int actual)
    {
        if (expected < 1) throw EditorialException.Invalid("expectedVersion must be positive.");
        if (expected != actual) throw EditorialException.Stale();
    }

    public static void Id(Guid id, string name)
    {
        if (id == Guid.Empty) throw EditorialException.Invalid($"{name} must be a nonempty UUID.");
    }

    public static void Date(DateTimeOffset date)
    {
        if (date.Year < 1900 || date > DateTimeOffset.UtcNow.AddDays(1))
            throw EditorialException.Invalid("Source date must be between 1900 and tomorrow.");
    }

    public static string Url(string? value)
    {
        Text(value, "sourceUrl", 2048);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.IsLoopback || string.IsNullOrWhiteSpace(uri.Host) ||
            !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IsPrivate(ip)))
            throw EditorialException.Invalid("sourceUrl must be an absolute public HTTP(S) URL without credentials. URLs are never fetched.");
        return value!;
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.Equals(IPAddress.IPv6Any))
            return true;
        var b = ip.GetAddressBytes();
        if (b.Length == 16) return (b[0] & 0xfe) == 0xfc;
        return b[0] is 0 or 10 or 127 || (b[0] == 169 && b[1] == 254) ||
            (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) ||
            b[0] >= 224 || (b[0] == 100 && b[1] is >= 64 and <= 127);
    }

    public static bool ValidUtf16(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                if (++i >= s.Length || !char.IsLowSurrogate(s[i])) return false;
            }
            else if (char.IsLowSurrogate(s[i])) return false;
        }
        return true;
    }

    public static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    public static string Normalize(string s) => Whitespace().Replace(s.Trim(), " ").ToUpperInvariant();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
