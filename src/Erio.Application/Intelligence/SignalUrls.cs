using System.Security.Cryptography;
using System.Text;

namespace Erio.Application.Intelligence;

public static class SignalUrls
{
    public static string Canonical(string value)
    {
        Validation.Url(value);
        var uri = new Uri(value, UriKind.Absolute);
        var builder = new UriBuilder(uri) { Fragment = "" };
        builder.Query = string.Join("&", builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(item =>
            {
                var name = item.Split('=', 2)[0];
                return !name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("fbclid", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("gclid", StringComparison.OrdinalIgnoreCase);
            }).Order(StringComparer.Ordinal));
        return builder.Uri.AbsoluteUri;
    }

    public static string Hash(string url) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.Unicode.GetBytes(Canonical(url))));
}
