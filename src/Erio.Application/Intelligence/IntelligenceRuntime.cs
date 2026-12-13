using System.Globalization;
using Erio.Ports;

namespace Erio.Application.Intelligence;

public sealed record IntelligenceRuntime(
    string Mode, bool Configured, bool Synthetic, IReadOnlyList<string> CuratedHosts)
{
    public const string FixtureUrl = "https://fixtures.example.test/industry.xml";
    public const string FixtureWebsiteUrl = "https://fixtures.example.test/founder-site";
    public string Provider => Mode == "deterministic" ? "fixture-feed" : "curated-http";

    public static IntelligenceRuntime Select(string? selected, IEnumerable<string> hosts, bool local)
    {
        var mode = (selected ?? "none").Trim().ToLowerInvariant();
        var configuredHosts = hosts.Select(x => x.Trim().TrimEnd('.').ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        var valid = configuredHosts.Length is > 0 and <= 100 && configuredHosts.All(host =>
            host.Length <= 253 && host.Contains('.') && Uri.CheckHostName(host) == UriHostNameType.Dns &&
            !host.EndsWith(".local", StringComparison.Ordinal) && !host.EndsWith(".internal", StringComparison.Ordinal) &&
            !host.EndsWith(".localhost", StringComparison.Ordinal));
        return new(mode, mode == "deterministic" ? local : mode == "http" && valid, local, valid ? configuredHosts : []);
    }

    public bool Approved(string url)
    {
        if (!Configured) return false;
        if (Mode == "deterministic") return string.Equals(url, FixtureUrl, StringComparison.Ordinal) ||
            string.Equals(url, FixtureWebsiteUrl, StringComparison.Ordinal);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        try
        {
            var host = new IdnMapping().GetAscii(uri.IdnHost.TrimEnd('.')).ToLowerInvariant();
            return CuratedHosts.Contains(host, StringComparer.Ordinal) && !HasCredentials(uri);
        }
        catch (ArgumentException) { return false; }
    }

    public bool ApprovedWebsite(string url)
    {
        if (Approved(url)) return true;
        if (!Configured || Mode != "http" || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || url.Length > 2000 || HasCredentials(uri)) return false;
        try
        {
            var host = new IdnMapping().GetAscii(uri.IdnHost.TrimEnd('.')).ToLowerInvariant();
            return host.Contains('.') && Uri.CheckHostName(host) == UriHostNameType.Dns &&
                !host.EndsWith(".local", StringComparison.Ordinal) &&
                !host.EndsWith(".internal", StringComparison.Ordinal) &&
                !host.EndsWith(".localhost", StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
    }

    public void Require()
    {
        if (!Configured) throw new EditorialException(503, "sourcesNotConfigured",
            "Select a configured curated HTTP reader or the explicit non-hosted Development fixture. No fallback is used.");
    }

    internal static bool HasCredentials(Uri uri) => uri.Query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries).Select(x => Uri.UnescapeDataString(x.Split('=', 2)[0]).ToLowerInvariant())
        .Any(x => x is "token" or "access_token" or "key" or "api_key" or "sig" or "password" or "secret");
}

internal sealed class UnavailableFeedReader : ICuratedFeedReader
{
    public Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken cancellationToken) =>
        throw new ProviderFailureException("sourcesNotConfigured");
}
