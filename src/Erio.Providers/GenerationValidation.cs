using System.Text.Json;
using System.Text.Json.Serialization;
using Erio.Contracts;

namespace Erio.Providers;

public static class GenerationValidation
{
    public static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    public static GeneratedDraft ParsePublic(
        string json, PublicDraftInput input, string provider, string model,
        string promptVersion, int inputTokens = 0, int outputTokens = 0)
    {
        ValidatePublicInput(input);
        var parsed = ParseSegments(json);
        ValidateSegments(parsed, input.Evidence.Select(e => e.Id).ToHashSet(), input.Format);
        foreach (var segment in parsed)
        {
            var cited = input.Evidence.Where(e => segment.EvidenceIds.Contains(e.Id)).ToArray();
            if (segment.Kind == ClaimKind.ExternalFact && !cited.Any(e => e.Kind == "signal"))
                throw new ProviderOutputException("externalClaimWithoutSource");
            if (segment.Kind is ClaimKind.ExecutiveOpinion or ClaimKind.Anecdote &&
                !cited.Any(e => e.Kind == "excerpt"))
                throw new ProviderOutputException("executiveClaimWithoutExcerpt");
        }
        return new GeneratedDraft(parsed, provider, model, promptVersion, inputTokens, outputTokens);
    }

    public static GeneratedDraft ParseInternal(
        string json, InternalDraftInput input, string provider, string model,
        string promptVersion, int inputTokens = 0, int outputTokens = 0)
    {
        ValidateInternalInput(input);
        var parsed = ParseSegments(json);
        ValidateSegments(parsed, input.Evidence.Select(e => e.Id).ToHashSet(), ContentFormat.InternalMemo);
        return new GeneratedDraft(parsed, provider, model, promptVersion, inputTokens, outputTokens);
    }

    public static void ValidateInternalInput(InternalDraftInput input)
    {
        if (input.Evidence is null || input.Evidence.Count is < 1 or > 16 ||
            input.Evidence.Any(e => e.Id == Guid.Empty || string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 8000) ||
            input.Evidence.Select(e => e.Id).Distinct().Count() != input.Evidence.Count ||
            input.Evidence.Sum(e => e.Text.Length) > 40000 ||
            input.Audience is null || input.Audience.Length > 1000 ||
            input.Tone is null || input.Tone.Length > 300 || input.Angle is null || input.Angle.Length > 2000)
            throw new ProviderOutputException("invalidInternalContext");
    }

    public static void ValidatePublicInput(PublicDraftInput input)
    {
        if (input.Format == ContentFormat.InternalMemo ||
            !Enum.IsDefined(input.Format) ||
            input.Evidence is null || input.Evidence.Count is < 1 or > 16 ||
            input.Evidence.Select(e => e.Id).Distinct().Count() != input.Evidence.Count ||
            input.Evidence.Count(e => e.Kind == "signal") > 8 ||
            input.Evidence.Count(e => e.Kind == "excerpt") > 8 ||
            input.Evidence.Any(e => e.Id == Guid.Empty || e.Revision < 1 ||
                e.Kind is not ("signal" or "excerpt") || string.IsNullOrWhiteSpace(e.Text) || e.Text.Length > 8000))
            throw new ProviderOutputException("invalidPublicContext");
        if (input.Audience is null || input.Audience.Length > 1000 ||
            input.Tone is null || input.Tone.Length > 300 || input.Angle is null || input.Angle.Length > 2000 ||
            input.Evidence.Sum(e => e.Text.Length) > 40000)
            throw new ProviderOutputException("contextTooLarge");
    }

    public static void ValidateRevision(
        Guid baseVersionId, string baseText, string instruction, IReadOnlyList<GeneratedSegment> segments)
    {
        if (baseVersionId == Guid.Empty || string.IsNullOrWhiteSpace(baseText) || baseText.Length > 20000 ||
            string.IsNullOrWhiteSpace(instruction) || instruction.Length > 2000 ||
            segments is null || segments.Count is < 1 or > 64)
            throw new ProviderOutputException("invalidRevisionInput");
    }

    public static void ValidateProfile(ProfileSuggestion suggestion)
    {
        if (suggestion.Audience is null || suggestion.Audience.Length > 2000 ||
            suggestion.Positioning is null || suggestion.Positioning.Length > 4000 ||
            suggestion.SensitiveTopics is null || suggestion.SensitiveTopics.Length > 4000 ||
            suggestion.Examples is null || suggestion.Examples.Length > 8000 ||
            suggestion.SuggestedInsights is null || suggestion.SuggestedInsights.Count is < 1 or > 10 ||
            suggestion.SuggestedInsights.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 8000))
            throw new ProviderOutputException("invalidProfileSuggestion");
    }

    public static string ParseFollowUp(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 12000)
            throw new ProviderOutputException("invalidFollowUp");
        try
        {
            var result = JsonSerializer.Deserialize<StructuredFollowUp>(json, JsonOptions);
            if (string.IsNullOrWhiteSpace(result?.Question) || result.Question.Length > 2000)
                throw new ProviderOutputException("invalidFollowUp");
            return result.Question;
        }
        catch (JsonException)
        {
            throw new ProviderOutputException("invalidFollowUpJson");
        }
    }

    private static IReadOnlyList<GeneratedSegment> ParseSegments(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 80000)
            throw new ProviderOutputException("invalidGenerationSize");
        try
        {
            var output = JsonSerializer.Deserialize<StructuredDraft>(json, JsonOptions);
            return output?.Segments ?? throw new ProviderOutputException("missingSegments");
        }
        catch (JsonException)
        {
            throw new ProviderOutputException("invalidGenerationJson");
        }
    }

    private static void ValidateSegments(
        IReadOnlyList<GeneratedSegment> segments, HashSet<Guid> permittedIds, ContentFormat format)
    {
        if (segments.Count is < 1 or > 30)
            throw new ProviderOutputException("invalidSegmentCount");
        foreach (var segment in segments)
        {
            if (segment is null || string.IsNullOrWhiteSpace(segment.Text) || segment.Text.Length > 8000 ||
                !Enum.IsDefined(segment.Kind) || segment.EvidenceIds is null ||
                segment.EvidenceIds.Count is < 1 or > 12 ||
                segment.EvidenceIds.Any(id => !permittedIds.Contains(id)) ||
                segment.EvidenceIds.Distinct().Count() != segment.EvidenceIds.Count)
                throw new ProviderOutputException("invalidSegmentOrEvidence");
        }
        var text = string.Join("\n\n", segments.Select(segment => segment.Text));
        var limit = format switch { ContentFormat.X => 280, ContentFormat.LinkedIn => 3000, _ => 20000 };
        if (text.Length > limit)
            throw new ProviderOutputException("formatLimitExceeded");
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            MaxDepth = 16
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    private sealed record StructuredDraft(IReadOnlyList<GeneratedSegment> Segments);
    private sealed record StructuredFollowUp(string Question);
}
