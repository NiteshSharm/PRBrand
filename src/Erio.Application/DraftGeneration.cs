using Erio.Contracts;

namespace Erio.Application;

// This interface accepts public, selected evidence only. No private entity, profile,
// insight or URL-fetching facility is available to a generation provider.
public sealed record DraftGenerationInput(IReadOnlyList<EvidenceDto> Evidence);
public sealed record DraftGenerationResult(string Text, IReadOnlyList<ClaimDto> Claims, string Provider, string PromptVersion);

public interface IDraftGenerator
{
    DraftGenerationResult Generate(DraftGenerationInput input);
}

public sealed class DeterministicDraftGenerator : IDraftGenerator
{
    public DraftGenerationResult Generate(DraftGenerationInput input)
    {
        var claims = new List<ClaimDto>();
        var text = new System.Text.StringBuilder();
        foreach (var evidence in input.Evidence)
        {
            if (text.Length != 0) text.Append("\n\n");
            var start = text.Length;
            text.Append(evidence.Text);
            claims.Add(new(Guid.NewGuid(), evidence.Text, start, evidence.Text.Length,
                evidence.Kind == "signal" ? ClaimKind.ExternalFact : ClaimKind.Unclassified,
                [evidence.Id], EvidenceCheck.Unreviewed, "", true));
        }
        return new(text.ToString(), claims, "deterministic-local", "selected-passages-v1");
    }
}
