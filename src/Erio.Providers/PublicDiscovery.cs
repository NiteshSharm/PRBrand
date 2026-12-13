using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Erio.Ports;

namespace Erio.Providers;

public sealed class DeterministicPublicDiscovery : IPublicDiscovery
{
    public Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new[]
        {
            new PublicDiscoveryCandidate("https://fixtures.example.test/founder-site",
                "Synthetic project website for review")
        }.Take(maximum).ToArray());
    }
}

// The selected DNS host is the entire per-request allowlist. SourceNetworkPolicy
// validates every redirect and resolved address before opening a socket.
public sealed class SelectedWebsiteReader : ISelectedWebsiteReader
{
    public async Task<FeedResult> ReadAsync(Uri url, CancellationToken cancellationToken)
    {
        using var reader = new CuratedFeedReader([url.IdnHost]);
        return await reader.ReadAsync(url, url.Host, cancellationToken);
    }
}

public sealed class AzureFoundryPublicDiscovery : IPublicDiscovery
{
    private static readonly HttpClient Client = ProviderHttpClients.Create();
    private readonly Uri endpoint;
    private readonly string deployment;
    private readonly TokenCredential credential;

    public AzureFoundryPublicDiscovery(Uri baseEndpoint, string deployment, TokenCredential credential)
    {
        ProviderEndpoints.RequireAzureEndpoint(baseEndpoint, ".openai.azure.com");
        if (string.IsNullOrWhiteSpace(deployment)) throw new ProviderFailureException("discoveryNotConfigured");
        endpoint = new Uri(baseEndpoint, "openai/v1/responses");
        this.deployment = deployment;
        this.credential = credential;
    }

    public async Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        try
        {
            var token = await credential.GetTokenAsync(
                new TokenRequestContext(["https://ai.azure.com/.default"]), timeout.Token);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            request.Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = deployment,
                store = false,
                tools = new[] { new { type = "web_search" } },
                include = new[] { "web_search_call.action.sources" },
                input = $"Search the public web for this research request. Return concise findings with source citations. Request: {query}"
            }), Encoding.UTF8, "application/json");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new ProviderFailureException((int)response.StatusCode switch
                {
                    400 or 404 => "discoveryWebSearchUnavailable",
                    401 or 403 => "discoveryAuthenticationFailed",
                    429 => "discoveryRateLimited",
                    _ => "discoveryProviderFailed"
                }, (int)response.StatusCode is 429 or >= 500);
            await response.Content.LoadIntoBufferAsync(512 * 1024, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream,
                new JsonDocumentOptions { MaxDepth = 32 }, timeout.Token);
            if (!document.RootElement.TryGetProperty("output", out var output) ||
                output.ValueKind != JsonValueKind.Array)
                throw new ProviderOutputException("discoveryInvalidOutput");
            var hits = new List<PublicDiscoveryCandidate>();
            var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var kind)) continue;
                if (kind.GetString() != "message" ||
                    !item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                foreach (var part in content.EnumerateArray())
                {
                    if (!part.TryGetProperty("annotations", out var annotations) || annotations.ValueKind != JsonValueKind.Array) continue;
                    foreach (var annotation in annotations.EnumerateArray())
                    {
                        if (!annotation.TryGetProperty("type", out var annotationType) || annotationType.GetString() != "url_citation" ||
                            !annotation.TryGetProperty("url", out var url) || url.GetString() is not { } link ||
                            !annotation.TryGetProperty("title", out var title) || title.GetString() is not { } name) continue;
                        titles[link] = name;
                    }
                }
            }
            var searched = false;
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var kind) || kind.GetString() != "web_search_call") continue;
                searched = true;
                if (!item.TryGetProperty("action", out var action) ||
                    !action.TryGetProperty("sources", out var sources) || sources.ValueKind != JsonValueKind.Array) continue;
                foreach (var source in sources.EnumerateArray())
                {
                    if (!source.TryGetProperty("url", out var url) || url.GetString() is not { } link) continue;
                    hits.Add(new PublicDiscoveryCandidate(link, titles.GetValueOrDefault(link, "Public website")));
                    if (hits.Count >= maximum) break;
                }
                if (hits.Count >= maximum) break;
            }
            if (!searched) throw new ProviderOutputException("discoverySearchNotPerformed");
            return hits.ToArray();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new ProviderFailureException("discoveryTimedOut", outcomeUncertain: true); }
        catch (HttpRequestException)
        { throw new ProviderFailureException("discoveryProviderFailed", retryable: true); }
        catch (JsonException)
        { throw new ProviderOutputException("discoveryInvalidOutput"); }
    }
}
