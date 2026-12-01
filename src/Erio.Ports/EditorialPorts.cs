using Erio.Contracts;

namespace Erio.Ports;

public sealed record PublicEvidence(
    Guid Id, string Kind, int Revision, string Text, string Attribution,
    string? SourceUrl, DateTimeOffset? SourceDate);
public sealed record PrivateEvidence(Guid Id, string Text, string Source, string Speaker);
public sealed record PublicDraftInput(
    ContentFormat Format, string Audience, string Tone, string Angle,
    IReadOnlyList<PublicEvidence> Evidence);
public sealed record InternalDraftInput(
    string Audience, string Tone, string Angle, IReadOnlyList<PrivateEvidence> Evidence);
public sealed record PublicRevisionInput(
    Guid BaseVersionId, string BaseText, string CorrectedInstruction,
    IReadOnlyList<GeneratedSegment> BaseSegments, PublicDraftInput Context);
public sealed record InternalRevisionInput(
    Guid BaseVersionId, string BaseText, string CorrectedInstruction,
    IReadOnlyList<GeneratedSegment> BaseSegments, InternalDraftInput Context);
public sealed record GeneratedSegment(
    string Text, ClaimKind Kind, IReadOnlyList<Guid> EvidenceIds);
public sealed record GeneratedDraft(
    IReadOnlyList<GeneratedSegment> Segments, string Provider, string Model,
    string PromptVersion, int InputTokens, int OutputTokens)
{
    public string Text => string.Join("\n\n", Segments.Select(segment => segment.Text));
}
public sealed record ProfileSuggestion(
    string Audience, string Positioning, string SensitiveTopics,
    string Examples, IReadOnlyList<string> SuggestedInsights);
public sealed record TranscriptionResult(
    string Status, string? Text, string Provider, double? DurationSeconds);

public interface IEditorialGenerator
{
    Task<GeneratedDraft> GeneratePublicAsync(PublicDraftInput input, CancellationToken cancellationToken);
    Task<GeneratedDraft> GenerateInternalAsync(InternalDraftInput input, CancellationToken cancellationToken);
    Task<GeneratedDraft> RevisePublicAsync(PublicRevisionInput input, CancellationToken cancellationToken);
    Task<GeneratedDraft> ReviseInternalAsync(InternalRevisionInput input, CancellationToken cancellationToken);
}

public interface IInterviewAssistant
{
    Task<string> FollowUpAsync(string question, string answer, CancellationToken cancellationToken);
    Task<ProfileSuggestion> ExtractAsync(string correctedTranscript, CancellationToken cancellationToken);
}

public interface ISpeechTranscriber
{
    Task<TranscriptionResult> TranscribeAsync(
        Stream audio, string contentType, string locale, CancellationToken cancellationToken);
}

public sealed class ProviderFailureException(
    string code, bool retryable = false, bool outcomeUncertain = false)
    : Exception($"Provider operation failed ({code}).")
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
    public bool OutcomeUncertain { get; } = outcomeUncertain;
}

public sealed class ProviderOutputException(string code)
    : Exception($"Provider output did not satisfy the required schema ({code}).")
{
    public string Code { get; } = code;
}
