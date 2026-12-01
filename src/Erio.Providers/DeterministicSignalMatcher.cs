using System.Text;
using System.Text.RegularExpressions;

namespace Erio.Providers;

public sealed partial class DeterministicSignalMatcher : ISignalMatcher
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "about", "after", "again", "also", "and", "are", "because", "been", "before",
        "being", "but", "can", "could", "does", "for", "from", "have", "into", "its",
        "more", "most", "not", "our", "over", "should", "than", "that", "the", "their",
        "them", "there", "these", "they", "this", "those", "through", "under", "very",
        "was", "were", "what", "when", "where", "which", "while", "will", "with",
        "would", "you", "your", "synthetic", "example", "source", "report", "executive"
    };

    public IReadOnlyList<OpportunityProposal> Match(
        Guid executiveId, IReadOnlyList<MatchingSignal> signals,
        IReadOnlyList<MatchingExcerpt> eligibleExcerpts, DateTimeOffset now)
    {
        if (executiveId == Guid.Empty || signals is null || eligibleExcerpts is null ||
            signals.Count > 200 || eligibleExcerpts.Count > 200 ||
            signals.Any(s => s.Id == Guid.Empty || s.ExecutiveId != executiveId ||
                s.Title is null || s.Title.Length > 300 || s.Summary is null || s.Summary.Length > 4000 ||
                s.SupportingPassage is null || s.SupportingPassage.Length > 8000 || s.Topic is null || s.Topic.Length > 100) ||
            eligibleExcerpts.Any(e => e.Id == Guid.Empty || e.ExecutiveId != executiveId ||
                e.Text is null || e.Text.Length > 8000 || e.Topic is null || e.Topic.Length > 100 ||
                e.PublicContext is null || e.PublicContext.Length > 1000) ||
            signals.Select(s => s.Id).Distinct().Count() != signals.Count ||
            eligibleExcerpts.Select(e => e.Id).Distinct().Count() != eligibleExcerpts.Count)
            throw new ProviderOutputException("invalidMatchingScope");
        var matches = new List<OpportunityProposal>();
        var excerpts = eligibleExcerpts.Select(excerpt => new
        {
            Excerpt = excerpt,
            Terms = Terms($"{excerpt.Text} {excerpt.Topic} {excerpt.PublicContext}"),
            Topic = NormalizeTopic(excerpt.Topic)
        }).ToArray();
        foreach (var signal in signals)
        {
            var signalTerms = Terms($"{signal.Title} {signal.Summary} {signal.SupportingPassage} {signal.Topic}");
            var signalTopic = NormalizeTopic(signal.Topic);
            foreach (var prepared in excerpts)
            {
                var excerpt = prepared.Excerpt;
                var shared = signalTerms.Intersect(prepared.Terms, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                var sameTopic = signalTopic.Length > 0 && signalTopic == prepared.Topic;
                if (!sameTopic && shared.Length < 2) continue;
                var questions = new List<string>
                {
                    "Does the actual source passage support the factual claim, rather than merely link to it?",
                    "Is this exact executive excerpt still cleared, current, and accurate in its public context?",
                    "Would the intended stakeholder find this connection useful, and what remains uncertain?"
                };
                if (signal.PublishedAt is null)
                    questions.Add("The publication date is unknown. Establish freshness before relying on this signal.");
                else if (signal.PublishedAt < now.AddDays(-30))
                    questions.Add("The signal is more than 30 days old. Review whether its factual context is still current.");
                else if (signal.PublishedAt > now.AddDays(1))
                    questions.Add("The source reports a future publication date. Verify the timestamp before use.");
                var connection = sameTopic
                    ? $"The signal and cleared excerpt share the topic \"{signal.Topic.Trim()}\"."
                    : $"The signal and cleared excerpt share these terms: {string.Join(", ", shared.Take(6))}.";
                var title = $"Executive perspective: {signal.Title}";
                matches.Add(new OpportunityProposal(
                    signal.Id, excerpt.Id, ProviderText.Limit(title, 300),
                    connection + " This is an editorial candidate, not verification of the source's claims.",
                    sameTopic ? $"B2B decision-makers considering {signal.Topic.Trim()}." : "B2B decision-makers evaluating this industry development.",
                    questions, Math.Min(100, (sameTopic ? 50 : 0) + shared.Length * 5)));
            }
        }
        return matches.OrderByDescending(match => match.Rank).ThenBy(match => match.SignalId)
            .ThenBy(match => match.ExcerptId).Take(100).ToArray();
    }

    private static HashSet<string> Terms(string value) =>
        WordPattern().Matches(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            .Select(match => match.Value).Where(term => term.Length >= 3 && !StopWords.Contains(term))
            .ToHashSet(StringComparer.Ordinal);

    private static string NormalizeTopic(string value) =>
        string.Join(" ", value.Normalize(NormalizationForm.FormKC).ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"[\p{L}\p{Nd}]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex WordPattern();
}
