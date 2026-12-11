using Erio.Contracts;

namespace Erio.Ports;

public sealed record ChiefPlannerTurn(int Number, string Text);
public sealed record ChiefPlannerPassage(Guid Id, Guid SourceId, string Text, string SourceSha256,
    string Provenance, DateTimeOffset SelectedAt);
public sealed record ChiefPlannerAvailability(Guid Id, string Kind, DateTimeOffset StartUtc,
    DateTimeOffset EndUtc, DateTimeOffset? CheckedAt, string Provenance);
public sealed record ChiefPlannerInput(ChiefPlannerTurn[] Turns,
    ChiefPlannerPassage[]? Passages = null, ChiefPlannerAvailability[]? Availability = null,
    string? ValidationFeedback = null);
public sealed record ChiefPlannerResult(string? Question, ChiefProposalDto? Proposal, string Provider, string PromptVersion);

public interface IChiefPlanner
{
    Task<ChiefPlannerResult> PlanAsync(ChiefPlannerInput input, CancellationToken cancellationToken);
}
