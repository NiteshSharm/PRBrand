namespace Erio.Ports;

// These inputs are server-selected snapshots, not permission to fetch their URLs.
public sealed record ProjectResearchSource(Guid Id, int Version, string Url, string Title,
    string Publisher, string Summary, string Sha256);
public sealed record ProjectResearchInput(string Question, ProjectResearchSource[] Sources);
public sealed record ProjectResearchCitation(string Claim, Guid SourceId, int SourceVersion, string Quote);
public sealed record ProjectResearchResult(string Answer, ProjectResearchCitation[] Citations,
    string[] Gaps, string Provider, string Model, string PromptVersion);

public interface IProjectResearcher
{
    Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken cancellationToken);
}

// Revalidate the provider result against the saved manifest immediately before
// persistence; a provider implementation is not a trusted security boundary.
public static class ResearchOutputValidation
{
    public static void Input(ProjectResearchInput input)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.Question) || input.Question.Length > 500 ||
            input.Sources is null || input.Sources.Length is < 1 or > 3 ||
            input.Sources.Any(x => x is null || x.Id == Guid.Empty || x.Version < 1 ||
                x.Summary is null || x.Summary.Length > 50000) ||
            input.Sources.Select(x => x.Id).Distinct().Count() != input.Sources.Length)
            throw new ProviderOutputException("researchInvalidInput");
    }

    public static void Result(ProjectResearchInput input, ProjectResearchResult result)
    {
        Input(input);
        if (result is null || string.IsNullOrWhiteSpace(result.Provider) || result.Provider.Length > 100 ||
            string.IsNullOrWhiteSpace(result.Model) || result.Model.Length > 200 ||
            string.IsNullOrWhiteSpace(result.PromptVersion) || result.PromptVersion.Length > 100 ||
            string.IsNullOrWhiteSpace(result.Answer) || result.Answer.Length > 2000 ||
            result.Citations is null || result.Citations.Length > 12 || result.Gaps is null ||
            result.Gaps.Length > 12 || result.Gaps.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 500) ||
            result.Citations.Any(c => c is null || string.IsNullOrWhiteSpace(c.Claim) || c.Claim.Length > 500 ||
                string.IsNullOrWhiteSpace(c.Quote) || c.Quote.Length > 500 ||
                !input.Sources.Any(s => s.Id == c.SourceId && s.Version == c.SourceVersion &&
                    s.Summary.Contains(c.Quote, StringComparison.Ordinal))))
            throw new ProviderOutputException("researchInvalidOutput");
    }
}
