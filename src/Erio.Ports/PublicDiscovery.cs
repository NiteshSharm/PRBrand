namespace Erio.Ports;

// Search hits are unverified pointers. They are never project evidence by themselves.
public sealed record PublicDiscoveryCandidate(string Url, string Title, string? ResearchNote = null);
public sealed record FundingResearchInput(string OptionName, string OptionUrl, string PublicProjectFacts);
public sealed record FundingResearchFinding(string Section, string Text, string SourceUrl, string SourceTitle);

public static class FundingResearchSections
{
    public const string Eligibility = "eligibility";
    public const string Application = "application";
    public const string Documents = "documents";
    public const string Debt = "debt";
    public const string Equity = "equity";
    public const string Compatibility = "compatibility";

    public static bool IsTargetEvidence(string section) =>
        section is Eligibility or Application or Documents or Compatibility;

    public static bool IsKnown(string section) => IsTargetEvidence(section) || section is Debt or Equity;
}

public interface IPublicDiscovery
{
    Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
        CancellationToken cancellationToken);

    Task<FundingResearchFinding[]> AssessFundingAsync(FundingResearchInput input,
        CancellationToken cancellationToken) =>
        throw new ProviderFailureException("discoveryNotConfigured");
}

public interface ISelectedWebsiteReader
{
    Task<FeedResult> ReadAsync(Uri url, CancellationToken cancellationToken);
}

public interface IPublicFundingPdfReader
{
    Task<byte[]> ReadAsync(Uri url, CancellationToken cancellationToken);
}
