using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;

namespace Erio.Providers;

public sealed class AzureSpeechTranscriber(
    HttpClient httpClient, Uri endpoint, TokenCredential credential) : ISpeechTranscriber
{
    private readonly Uri _endpoint = ValidateEndpoint(endpoint);

    public async Task<TranscriptionResult> TranscribeAsync(
        Stream audio, string contentType, string locale, CancellationToken cancellationToken)
    {
        var normalizedType = contentType.Split(';', 2)[0].Trim().ToLowerInvariant();
        var extension = normalizedType switch
        {
            "audio/wav" or "audio/x-wav" or "audio/wave" => "wav",
            "audio/mpeg" => "mp3",
            "audio/webm" or "video/webm" => "webm",
            "audio/ogg" or "application/ogg" => "ogg",
            "audio/mp4" or "video/mp4" => "mp4",
            "audio/flac" => "flac",
            _ => throw new ProviderOutputException("unsupportedAudioType")
        };
        if (audio.CanSeek && (audio.Length < 12 || audio.Length > 20 * 1024 * 1024))
            throw new ProviderOutputException("invalidAudioSize");
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > 20 ||
            locale.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            throw new ProviderOutputException("invalidSpeechLocale");
        try
        {
            var token = await credential.GetTokenAsync(
                new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            using var content = new MultipartFormDataContent();
            var audioContent = new StreamContent(audio);
            audioContent.Headers.ContentType = new MediaTypeHeaderValue(normalizedType);
            content.Add(audioContent, "audio", "recording." + extension);
            content.Add(new StringContent(
                JsonSerializer.Serialize(new { locales = new[] { locale } }),
                Encoding.UTF8, "application/json"), "definition");
            request.Content = content;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            using var response = await httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new ProviderFailureException(
                    "speechHttp" + (int)response.StatusCode,
                    response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500);
            using var json = await ProviderHttp.ReadJsonAsync(response, 1024 * 1024, timeout.Token);
            if (!json.RootElement.TryGetProperty("combinedPhrases", out var phrases) ||
                phrases.ValueKind != JsonValueKind.Array)
                throw new ProviderOutputException("invalidSpeechResponse");
            var texts = new List<string>();
            foreach (var phrase in phrases.EnumerateArray())
            {
                if (!phrase.TryGetProperty("text", out var property) ||
                    property.ValueKind != JsonValueKind.String)
                    throw new ProviderOutputException("invalidSpeechPhrase");
                var text = property.GetString();
                if (!string.IsNullOrWhiteSpace(text)) texts.Add(text);
            }
            var transcript = string.Join("\n", texts);
            if (transcript.Length > 60000)
                throw new ProviderOutputException("transcriptTooLarge");
            double? duration = null;
            if (json.RootElement.TryGetProperty("durationMilliseconds", out var milliseconds) &&
                milliseconds.TryGetDouble(out var value) && value >= 0)
                duration = value / 1000;
            return transcript.Length == 0
                ? new TranscriptionResult("manualTranscriptRequired", null, "azure-speech-fast-2025-10-15", duration)
                : new TranscriptionResult("readyForCorrection", transcript, "azure-speech-fast-2025-10-15", duration);
        }
        catch (AuthenticationFailedException)
        {
            throw new ProviderFailureException("speechAuthenticationFailed");
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailureException("speechTransportFailed", outcomeUncertain: true);
        }
        catch (IOException)
        {
            throw new ProviderFailureException("speechResponseReadFailed", outcomeUncertain: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailureException("speechTimedOut", outcomeUncertain: true);
        }
        catch (JsonException)
        {
            throw new ProviderOutputException("invalidSpeechJson");
        }
    }

    private static Uri ValidateEndpoint(Uri endpoint)
    {
        ProviderEndpoints.RequireAzureEndpoint(endpoint, ".cognitiveservices.azure.com");
        return new Uri(endpoint, "speechtotext/transcriptions:transcribe?api-version=2025-10-15");
    }
}

internal static class ProviderHttp
{
    public static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response, int maximumBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maximumBytes)
            throw new ProviderOutputException("providerResponseTooLarge");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var bytes = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(bytes, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maximumBytes)
                throw new ProviderOutputException("providerResponseTooLarge");
            await buffer.WriteAsync(bytes.AsMemory(0, read), cancellationToken);
        }
        buffer.Position = 0;
        return await JsonDocument.ParseAsync(
            buffer, new JsonDocumentOptions { MaxDepth = 32 }, cancellationToken);
    }
}
