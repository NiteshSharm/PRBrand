namespace Erio.Providers;

public sealed class FixtureFeedReader : ICuratedFeedReader
{
    public const string SourceUrl = "https://fixtures.example.test/industry.xml";

    public Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.AbsoluteUri == "https://fixtures.example.test/founder-site")
            return Task.FromResult(new FeedResult(
                [new FeedArticle(source.AbsoluteUri, "Synthetic founder website",
                    "This synthetic website describes a venture building practical services for its customers.",
                    publisher, null)], ["syntheticFixtures", "publicationDateUnknown", "websitePageRequiresReview"]));
        if (source.AbsoluteUri != SourceUrl)
            throw new ProviderOutputException("fixtureSourceNotApproved");
        if (string.IsNullOrWhiteSpace(publisher) || publisher.Length > 300)
            throw new ProviderOutputException("invalidPublisher");
        IReadOnlyList<FeedArticle> articles =
        [
            new("https://fixtures.example.test/signals/operational-experiments",
                "Synthetic signal: small operational experiments",
                "In this synthetic industry exercise, teams test small measurable operational changes before expanding them.",
                publisher, new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero)),
            new("https://fixtures.example.test/signals/customer-trust",
                "Synthetic signal: credible customer communication",
                "This synthetic source describes leaders explaining decisions with clear evidence and acknowledging open questions.",
                publisher, new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero)),
            new("https://fixtures.example.test/signals/long-term-planning",
                "Synthetic signal: long-term planning",
                "For this synthetic editorial exercise, the source discusses measured investments and long-term planning.",
                publisher, null)
        ];
        return Task.FromResult(new FeedResult(articles, ["syntheticFixtures", "publicationDateUnknown"]));
    }
}
