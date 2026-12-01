using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Erio.Providers;

public sealed class BufferTokens(
    string accessToken, string refreshToken, DateTimeOffset expiresAt)
{
    [JsonIgnore] public string AccessToken { get; } = accessToken;
    [JsonIgnore] public string RefreshToken { get; } = refreshToken;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public override string ToString() => "Buffer credentials [redacted]";
}

public sealed class BufferAuthorization(
    Uri authorizationUrl, string state, string verifier, DateTimeOffset expiresAt)
{
    public Uri AuthorizationUrl { get; } = authorizationUrl;
    [JsonIgnore] public string State { get; } = state;
    [JsonIgnore] public string Verifier { get; } = verifier;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public override string ToString() => "Buffer OAuth authorization [redacted]";
}

public sealed record BufferOrganization(string Id, string Name);
public sealed record BufferChannel(string Id, string Name, string Service);
public sealed record BufferDraftResult(string Id, string ChannelId, string Text, string Status);

public sealed class BufferOAuthClient
{
    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly Uri _redirectUri;

    public BufferOAuthClient(HttpClient http, string clientId, string clientSecret, Uri redirectUri)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret) ||
            !redirectUri.IsAbsoluteUri || !string.IsNullOrEmpty(redirectUri.Fragment) ||
            !string.IsNullOrEmpty(redirectUri.UserInfo) ||
            (redirectUri.Scheme != "https" && !(redirectUri.Scheme == "http" && redirectUri.IsLoopback)))
            throw new ProviderFailureException("bufferOAuthNotConfigured");
        _http = http;
        _clientId = clientId;
        _clientSecret = clientSecret;
        _redirectUri = redirectUri;
    }

    public BufferAuthorization BeginAuthorization()
    {
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["redirect_uri"] = _redirectUri.AbsoluteUri,
            ["response_type"] = "code",
            ["scope"] = "posts:write posts:read account:read offline_access",
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "consent"
        };
        var uri = new Uri("https://auth.buffer.com/auth?" +
            string.Join("&", query.Select(pair =>
                Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value))));
        return new BufferAuthorization(uri, state, verifier, DateTimeOffset.UtcNow.AddMinutes(10));
    }

    public Task<BufferTokens> ExchangeAsync(
        string code, string verifier, CancellationToken cancellationToken) =>
        TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = _redirectUri.AbsoluteUri
        }, cancellationToken);

    public Task<BufferTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        }, cancellationToken);

    private async Task<BufferTokens> TokenAsync(
        Dictionary<string, string> fields, CancellationToken cancellationToken)
    {
        if (fields.Values.Any(string.IsNullOrWhiteSpace))
            throw new ProviderFailureException("bufferOAuthInputMissing");
        fields["client_id"] = _clientId;
        fields["client_secret"] = _clientSecret;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://auth.buffer.com/token")
            {
                Content = new FormUrlEncodedContent(fields)
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new ProviderFailureException("bufferOAuthRejected");
            using var json = await ProviderHttp.ReadJsonAsync(response, 128 * 1024, timeout.Token);
            var root = json.RootElement;
            var access = BufferJson.RequiredString(root, "access_token", 16384);
            var refresh = BufferJson.RequiredString(root, "refresh_token", 16384);
            if (!root.TryGetProperty("expires_in", out var expires) ||
                !expires.TryGetInt32(out var seconds) || seconds is < 60 or > 2592000 ||
                !string.Equals(BufferJson.RequiredString(root, "token_type", 20), "Bearer", StringComparison.OrdinalIgnoreCase))
                throw new ProviderOutputException("invalidBufferTokenResponse");
            return new BufferTokens(access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds));
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailureException("bufferOAuthTransportUnknown", outcomeUncertain: true);
        }
        catch (IOException)
        {
            throw new ProviderFailureException("bufferOAuthResponseUnknown", outcomeUncertain: true);
        }
        catch (OperationCanceledException)
        {
            throw new ProviderFailureException("bufferOAuthTimeoutUnknown", outcomeUncertain: true);
        }
        catch (JsonException)
        {
            throw new ProviderFailureException("bufferOAuthResponseUnknown", outcomeUncertain: true);
        }
        catch (ProviderOutputException)
        {
            throw new ProviderFailureException("bufferOAuthResponseUnknown", outcomeUncertain: true);
        }
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class BufferDraftClient(HttpClient http)
{
    public async Task<IReadOnlyList<BufferOrganization>> GetOrganizationsAsync(
        string accessToken, CancellationToken cancellationToken)
    {
        using var json = await GraphAsync(accessToken,
            "query EditorialOrganizations { account { organizations { id name } } }",
            new { }, false, cancellationToken);
        var data = BufferJson.RequiredObject(json.RootElement, "data");
        var account = BufferJson.RequiredObject(data, "account");
        var organizations = BufferJson.RequiredArray(account, "organizations", 100);
        return organizations.Select(value => new BufferOrganization(
            BufferJson.RequiredString(value, "id", 200),
            BufferJson.RequiredString(value, "name", 300))).ToArray();
    }

    public async Task<IReadOnlyList<BufferChannel>> GetChannelsAsync(
        string accessToken, string organizationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(organizationId) || organizationId.Length > 200)
            throw new ProviderOutputException("invalidBufferOrganization");
        var organizations = await GetOrganizationsAsync(accessToken, cancellationToken);
        if (!organizations.Any(organization => organization.Id == organizationId))
            throw new ProviderFailureException("bufferOrganizationNotAuthorized");
        var literal = JsonSerializer.Serialize(organizationId);
        using var json = await GraphAsync(accessToken,
            "query EditorialChannels { channels(input: { organizationId: " + literal +
            " }) { id name service } }", new { }, false, cancellationToken);
        var data = BufferJson.RequiredObject(json.RootElement, "data");
        return BufferJson.RequiredArray(data, "channels", 1000).Select(value => new BufferChannel(
            BufferJson.RequiredString(value, "id", 200),
            BufferJson.RequiredString(value, "name", 300),
            BufferJson.RequiredString(value, "service", 100))).ToArray();
    }

    public async Task<BufferDraftResult> CreateDraftAsync(
        string accessToken, string channelId, string approvedText, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(channelId) || channelId.Length > 200 ||
            string.IsNullOrWhiteSpace(approvedText) || approvedText.Length > 20000)
            throw new ProviderOutputException("invalidBufferDraftInput");
        const string query = """
            mutation EditorialDraft($input: CreatePostInput!) {
              createPost(input: $input) {
                __typename
                ... on PostActionSuccess { post { id text channelId status } }
                ... on MutationError { rejectionType: __typename }
              }
            }
            """;
        try
        {
            using var json = await GraphAsync(accessToken, query, new
            {
                input = new
                {
                    text = approvedText,
                    channelId,
                    schedulingType = "automatic",
                    mode = "addToQueue",
                    saveToDraft = true
                }
            }, true, cancellationToken);
            var data = BufferJson.RequiredObject(json.RootElement, "data");
            var action = BufferJson.RequiredObject(data, "createPost");
            var resultType = BufferJson.RequiredString(action, "__typename", 100);
            if (resultType != "PostActionSuccess")
            {
                var documentedRejection = action.TryGetProperty("rejectionType", out var rejection) &&
                    rejection.ValueKind == JsonValueKind.String && rejection.GetString() == resultType;
                throw new ProviderFailureException(
                    documentedRejection ? "bufferDraftRejected" : "bufferDraftResultUnknown",
                    outcomeUncertain: !documentedRejection);
            }
            var post = BufferJson.RequiredObject(action, "post");
            var result = new BufferDraftResult(
                BufferJson.RequiredString(post, "id", 200),
                BufferJson.RequiredString(post, "channelId", 200),
                BufferJson.RequiredString(post, "text", 20000),
                BufferJson.RequiredString(post, "status", 100));
            if (result.ChannelId != channelId || result.Text != approvedText || result.Status != "draft")
                throw new ProviderFailureException("bufferUnexpectedCreatedState", outcomeUncertain: true);
            return result;
        }
        catch (ProviderOutputException)
        {
            throw new ProviderFailureException("bufferDraftResponseUnknown", outcomeUncertain: true);
        }
        catch (JsonException)
        {
            throw new ProviderFailureException("bufferDraftResponseUnknown", outcomeUncertain: true);
        }
    }

    private async Task<JsonDocument> GraphAsync(
        string accessToken, string query, object variables, bool mutation, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new ProviderFailureException("bufferNotConnected");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.buffer.com");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(
                JsonSerializer.Serialize(new { query, variables }), Encoding.UTF8, "application/json");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new ProviderFailureException(
                    "bufferHttp" + (int)response.StatusCode,
                    retryable: !mutation && (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500),
                    outcomeUncertain: mutation && (int)response.StatusCode >= 500);
            var json = await ProviderHttp.ReadJsonAsync(response, 1024 * 1024, timeout.Token);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                json.Dispose();
                throw new ProviderOutputException("invalidBufferResponse");
            }
            if (json.RootElement.TryGetProperty("errors", out _))
            {
                json.Dispose();
                throw new ProviderFailureException("bufferGraphError", outcomeUncertain: mutation);
            }
            return json;
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailureException("bufferTransportUnknown", outcomeUncertain: mutation);
        }
        catch (IOException)
        {
            throw new ProviderFailureException(
                "bufferResponseReadFailed", retryable: !mutation, outcomeUncertain: mutation);
        }
        catch (OperationCanceledException)
        {
            throw new ProviderFailureException("bufferTimeoutUnknown", outcomeUncertain: mutation);
        }
    }
}

internal static class BufferJson
{
    public static string RequiredString(JsonElement element, string property, int maximumLength)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.String)
            throw new ProviderOutputException("invalidBufferResponse");
        var text = value.GetString();
        return !string.IsNullOrWhiteSpace(text) && text.Length <= maximumLength
            ? text : throw new ProviderOutputException("invalidBufferResponse");
    }

    public static JsonElement RequiredObject(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.Object)
            throw new ProviderOutputException("invalidBufferResponse");
        return value;
    }

    public static JsonElement[] RequiredArray(JsonElement element, string property, int maximumCount)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Array ||
            value.GetArrayLength() > maximumCount)
            throw new ProviderOutputException("invalidBufferResponse");
        return value.EnumerateArray().ToArray();
    }
}
