using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Erio.Contracts;

namespace Erio.Providers;

public sealed class DeterministicEditorialGenerator : IEditorialGenerator
{
    public Task<GeneratedDraft> RevisePublicAsync(PublicRevisionInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GenerationValidation.ValidatePublicInput(input.Context);
        GenerationValidation.ValidateRevision(input.BaseVersionId, input.BaseText, input.CorrectedInstruction, input.BaseSegments);
        var segments = Revise(input.BaseSegments, input.CorrectedInstruction,
            input.Context.Evidence.Where(e => e.Kind == "excerpt").Select(e => e.Id).ToHashSet());
        var json = JsonSerializer.Serialize(new { segments }, GenerationValidation.JsonOptions);
        return Task.FromResult(GenerationValidation.ParsePublic(
            json, input.Context, "deterministic", "revision-rules-v1", "public-revision-v1"));
    }

    public Task<GeneratedDraft> ReviseInternalAsync(InternalRevisionInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GenerationValidation.ValidateInternalInput(input.Context);
        GenerationValidation.ValidateRevision(input.BaseVersionId, input.BaseText, input.CorrectedInstruction, input.BaseSegments);
        var segments = Revise(input.BaseSegments, input.CorrectedInstruction, input.Context.Evidence.Select(e => e.Id).ToHashSet());
        var json = JsonSerializer.Serialize(new { segments }, GenerationValidation.JsonOptions);
        return Task.FromResult(GenerationValidation.ParseInternal(
            json, input.Context, "deterministic", "revision-rules-v1", "internal-revision-v1"));
    }

    public Task<GeneratedDraft> GeneratePublicAsync(PublicDraftInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GenerationValidation.ValidatePublicInput(input);
        var budget = input.Format == ContentFormat.X ? 95 : 850;
        var selected = input.Evidence.Where(e => e.Kind == "signal").Take(1)
            .Concat(input.Evidence.Where(e => e.Kind == "excerpt").Take(1))
            .Concat(input.Evidence).DistinctBy(e => e.Id);
        var segments = selected.Take(input.Format == ContentFormat.X ? 2 : 3)
            .Select(e => new GeneratedSegment(
                Shorten(e.Text, budget),
                e.Kind == "signal" ? ClaimKind.ExternalFact : ClaimKind.ExecutiveOpinion,
                [e.Id])).ToArray();
        var json = JsonSerializer.Serialize(new { segments }, GenerationValidation.JsonOptions);
        return Task.FromResult(GenerationValidation.ParsePublic(
            json, input, "deterministic", "editorial-rules-v1", "public-editorial-v1"));
    }

    public Task<GeneratedDraft> GenerateInternalAsync(InternalDraftInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GenerationValidation.ValidateInternalInput(input);
        var segments = input.Evidence.Take(6)
            .Select(e => new GeneratedSegment(Shorten(e.Text, 2500), ClaimKind.Unclassified, [e.Id])).ToArray();
        var json = JsonSerializer.Serialize(new { segments }, GenerationValidation.JsonOptions);
        return Task.FromResult(GenerationValidation.ParseInternal(
            json, input, "deterministic", "internal-rules-v1", "internal-reference-v1"));
    }

    private static string Shorten(string text, int length)
    {
        var value = text.Trim();
        if (value.Length <= length) return value;
        var lastSpace = value.LastIndexOf(' ', length - 3, length - 3);
        return ProviderText.Limit(value, lastSpace > 0 ? lastSpace : length - 3) + "...";
    }

    private static IReadOnlyList<GeneratedSegment> Revise(
        IReadOnlyList<GeneratedSegment> segments, string instruction, HashSet<Guid> excerptIds)
    {
        var normalized = instruction.ToLowerInvariant();
        if (normalized.Contains("reverse", StringComparison.Ordinal) || normalized.Contains("reorder", StringComparison.Ordinal))
            return segments.Reverse().ToArray();
        if (normalized.Contains("executive first", StringComparison.Ordinal) || normalized.Contains("lead with executive", StringComparison.Ordinal))
            return segments.OrderByDescending(s => s.EvidenceIds.Any(excerptIds.Contains)).ToArray();
        if (normalized.Contains("source first", StringComparison.Ordinal) || normalized.Contains("lead with source", StringComparison.Ordinal))
            return segments.OrderBy(s => s.EvidenceIds.Any(excerptIds.Contains)).ToArray();
        if (normalized.Contains("short", StringComparison.Ordinal) || normalized.Contains("concise", StringComparison.Ordinal))
            return segments.Select(s => s with { Text = Shorten(s.Text, 95) }).ToArray();
        throw new ProviderOutputException("deterministicRevisionUnsupported");
    }
}

public sealed class DeterministicInterviewAssistant : IInterviewAssistant
{
    public Task<string> FollowUpAsync(string question, string answer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer) || answer.Length > 12000)
            throw new ProviderOutputException("invalidInterviewTurn");
        return Task.FromResult("What specific experience shaped that view, and what should remain private?");
    }

    public Task<ProfileSuggestion> ExtractAsync(string correctedTranscript, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(correctedTranscript) || correctedTranscript.Length > 60000)
            throw new ProviderOutputException("invalidTranscript");
        var suggestion = new ProfileSuggestion(
            "", "", "", "", [correctedTranscript[..Math.Min(correctedTranscript.Length, 8000)]]);
        GenerationValidation.ValidateProfile(suggestion);
        return Task.FromResult(suggestion);
    }
}

public sealed class DeterministicSpeechTranscriber : ISpeechTranscriber
{
    public async Task<TranscriptionResult> TranscribeAsync(
        Stream audio, string contentType, string locale, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await audio.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > 20 * 1024 * 1024)
                throw new ProviderOutputException("audioTooLarge");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)));
        var known = SHA256.HashData(SyntheticAudioFixture.CreateWave());
        return CryptographicOperations.FixedTimeEquals(hash, known)
            ? new TranscriptionResult("readyForCorrection", SyntheticAudioFixture.Transcript, "deterministic-fixture", 1)
            : new TranscriptionResult("manualTranscriptRequired", null, "deterministic-no-speech-recognition", null);
    }
}

public static class SyntheticAudioFixture
{
    public const string Transcript =
        "Synthetic fixture only: I believe operational progress begins with small measurable experiments.";

    public static byte[] CreateWave()
    {
        const int sampleRate = 16000;
        var bytes = new byte[44 + sampleRate * 2];
        "RIFF"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        "WAVEfmt "u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);
        "data"u8.CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), sampleRate * 2);
        for (var index = 0; index < sampleRate; index++)
        {
            var sample = (short)(Math.Sin(index * 2 * Math.PI * 440 / sampleRate) * 1000);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + index * 2), sample);
        }
        return bytes;
    }
}
