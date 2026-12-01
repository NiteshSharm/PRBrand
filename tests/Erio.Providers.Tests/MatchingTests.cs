using Erio.Providers;
using Xunit;

namespace Erio.Providers.Tests;

public sealed class MatchingTests
{
    private static readonly Guid Executive = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Matching_explains_shared_cleared_context_and_does_not_claim_verification()
    {
        var matches = new DeterministicSignalMatcher().Match(Executive,
            [Signal("Operational experiments", "Teams run small measurable experiments.", "Operations")],
            [Excerpt("I learned to start with small operational experiments.", " operations ")], Now);
        var result = Assert.Single(matches);
        Assert.Contains("share the topic", result.Connection, StringComparison.Ordinal);
        Assert.Contains("not verification", result.Connection, StringComparison.Ordinal);
        Assert.Contains("B2B decision-makers", result.Stakeholder, StringComparison.Ordinal);
        Assert.True(result.VerificationQuestions.Count >= 3);
    }

    [Fact]
    public void Foreign_executive_inputs_are_rejected_rather_than_ranked_or_silently_filtered()
    {
        var signal = Signal("Experiments", "Small operational experiments.", "Operations");
        var excerpt = Excerpt("I favor operational experiments.", "Operations") with { ExecutiveId = Guid.NewGuid() };
        Assert.Equal("invalidMatchingScope", Assert.Throws<ProviderOutputException>(() =>
            new DeterministicSignalMatcher().Match(Executive, [signal], [excerpt], Now)).Code);
    }

    [Fact]
    public void Generic_or_unrelated_material_does_not_create_spurious_opportunities()
    {
        var result = new DeterministicSignalMatcher().Match(Executive,
            [Signal("Synthetic report", "This source is an example of a synthetic report.", "")],
            [Excerpt("This executive is a synthetic example.", "")], Now);
        Assert.Empty(result);
    }

    [Fact]
    public void Unknown_and_stale_dates_remain_open_verification_questions()
    {
        var signal = Signal("Measured experiments", "Small operational experiments.", "Operations");
        var matcher = new DeterministicSignalMatcher();
        var excerpt = Excerpt("I favor operational experiments.", "Operations");
        var unknown = Assert.Single(matcher.Match(Executive, [signal with { PublishedAt = null }], [excerpt], Now));
        Assert.Contains(unknown.VerificationQuestions, question => question.Contains("unknown", StringComparison.Ordinal));
        var stale = Assert.Single(matcher.Match(Executive, [signal with { PublishedAt = Now.AddDays(-31) }], [excerpt], Now));
        Assert.Contains(stale.VerificationQuestions, question => question.Contains("30 days old", StringComparison.Ordinal));
    }

    [Fact]
    public void Bounded_opportunity_titles_do_not_split_a_surrogate_pair()
    {
        var signal = Signal(new string('t', 276) + "\U0001F4A1 end", "Operational experiments.", "Operations");
        var result = Assert.Single(new DeterministicSignalMatcher().Match(Executive,
            [signal], [Excerpt("I favor operational experiments.", "Operations")], Now));
        Assert.True(result.Title.Length <= 300);
        Assert.False(char.IsHighSurrogate(result.Title[^1]));
    }

    private static MatchingSignal Signal(string title, string passage, string topic) =>
        new(Guid.NewGuid(), Executive, title, passage, passage, topic, Now);
    private static MatchingExcerpt Excerpt(string text, string topic) =>
        new(Guid.NewGuid(), Executive, text, topic, "A firsthand reflection.");
}
