namespace Erio.Ports;

// Search hits are unverified pointers. They are never project evidence by themselves.
public sealed record PublicDiscoveryCandidate(string Url, string Title, string? ResearchNote = null);

public interface IPublicDiscovery
{
    Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
        CancellationToken cancellationToken);
}

public interface ISelectedWebsiteReader
{
    Task<FeedResult> ReadAsync(Uri url, CancellationToken cancellationToken);
}
