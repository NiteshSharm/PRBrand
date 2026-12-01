namespace Erio.Ports;

public sealed record MatchingSignal(
    Guid Id, Guid ExecutiveId, string Title, string Summary,
    string SupportingPassage, string Topic, DateTimeOffset? PublishedAt);
public sealed record MatchingExcerpt(
    Guid Id, Guid ExecutiveId, string Text, string Topic, string PublicContext);
public sealed record OpportunityProposal(
    Guid SignalId, Guid ExcerptId, string Title, string Connection,
    string Stakeholder, IReadOnlyList<string> VerificationQuestions, int Rank);

public interface ISignalMatcher
{
    IReadOnlyList<OpportunityProposal> Match(
        Guid executiveId, IReadOnlyList<MatchingSignal> signals,
        IReadOnlyList<MatchingExcerpt> eligibleExcerpts, DateTimeOffset now);
}
