using System.Net;
using System.Text;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefGoogleTests
{
    [Fact]
    public async Task Drive_connection_uses_one_use_account_state_encrypted_tokens_selected_file_and_explicit_disconnect()
    {
        var google = new FakeGoogle();
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await fixture.LoginOidcAsync("google-founder", "google-founder@example.invalid");
        using var other = await fixture.LoginOidcAsync("google-other", "google-other@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic private source goal", false), Guid.NewGuid());
        var start = await founder.PostAsync<ChiefGoogleConnectDto>("/api/chief/google/connect",
            new ChiefGoogleConnectRequest(conversation.Id));
        var authorize = new Uri(start.AuthorizationUrl);
        Assert.Equal("accounts.google.com", authorize.Host);
        Assert.Contains("drive.readonly", Uri.UnescapeDataString(authorize.Query));
        Assert.DoesNotContain("gmail", Uri.UnescapeDataString(authorize.Query), StringComparison.OrdinalIgnoreCase);
        var state = Query(authorize, "state");
        Assert.NotEmpty(Query(authorize, "code_challenge"));
        Assert.Equal("S256", Query(authorize, "code_challenge_method"));
        var callback = $"/api/chief/google/callback?state={Uri.EscapeDataString(state)}&code=synthetic-code";
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get, callback),
            HttpStatusCode.Conflict, "googleStateInvalid");
        using (var result = await founder.SendAsync(HttpMethod.Get, callback))
        {
            // The Kestrel test client follows the redirect to '/', whose static
            // frontend is absent in this API-only fixture.
            Assert.Equal("/", result.RequestMessage?.RequestUri?.AbsolutePath);
            Assert.Contains("google=connected", result.RequestMessage?.RequestUri?.Query);
        }
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, callback),
            HttpStatusCode.Conflict, "googleStateInvalid");
        Assert.Equal(1, google.AuthorizationCalls);
        var connected = await founder.GetAsync<ChiefGoogleConnectionDto>("/api/chief/google/connection");
        Assert.True(connected.Connected);
        Assert.Single(connected.GrantedScopes);
        await using (var db = fixture.Db())
        {
            var stored = await db.ChiefGoogleConnections.SingleAsync();
            Assert.DoesNotContain("synthetic-access", stored.ProtectedAccessToken);
            Assert.DoesNotContain("synthetic-refresh", stored.ProtectedRefreshToken);
            var attempt = await db.ChiefGoogleAuthorizations.SingleAsync();
            Assert.NotEqual(state, attempt.StateHash);
            Assert.NotNull(attempt.ConsumedAt);
        }

        fixture.Clock.Advance(TimeSpan.FromHours(2));
        var selectionPath = $"/api/chief/conversations/{conversation.Id}/google/drive-selections";
        var selected = await founder.PostAsync<ChiefGoogleDriveSelectionDto>(selectionPath,
            new ChiefGoogleDriveSelectRequest("File_123"));
        Assert.Equal("File_123", selected.FileId);
        Assert.True(selected.CanDownload);
        Assert.Equal(1, google.RefreshCalls);
        Assert.Single(await founder.GetAsync<ChiefGoogleDriveSelectionDto[]>(selectionPath));
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get, selectionPath), HttpStatusCode.NotFound);
        var importPath = $"{selectionPath}/File_123/import";
        var key = Guid.NewGuid();
        var imported = await ApiClient.ReadAsync<ChiefSourceDto>(
            await founder.SendAsync(HttpMethod.Post, importPath, key: key));
        Assert.Equal("Synthetic selected Drive context", imported.ExtractedText);
        Assert.Equal("googleDrive", imported.Origin);
        Assert.Equal("File_123", imported.ProviderResourceId);
        var replay = await ApiClient.ReadAsync<ChiefSourceDto>(
            await founder.SendAsync(HttpMethod.Post, importPath, key: key));
        Assert.Equal(imported.Id, replay.Id);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Post, importPath, key: Guid.NewGuid()),
            HttpStatusCode.NotFound);

        var disconnected = await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(
            await founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection"));
        Assert.True(disconnected.Disconnected);
        Assert.True(disconnected.ProviderRevocationConfirmed);
        Assert.Equal(1, google.RevokeCalls);
        Assert.False((await founder.GetAsync<ChiefGoogleConnectionDto>("/api/chief/google/connection")).Connected);
        Assert.Empty(await founder.GetAsync<ChiefGoogleDriveSelectionDto[]>(selectionPath));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, importPath, key: key),
            HttpStatusCode.Conflict, "googleDisconnected");
        Assert.Equal("Synthetic selected Drive context",
            (await founder.GetAsync<ChiefSourceDto>($"/api/chief/conversations/{conversation.Id}/sources/{imported.Id}")).ExtractedText);
        await using (var db = fixture.Db())
        {
            Assert.Empty(await db.ChiefGoogleConnections.ToArrayAsync());
            Assert.Empty(await db.ChiefGoogleDriveSelections.ToArrayAsync());
            Assert.Single(await db.ChiefSources.Where(x => x.Origin == "googleDrive").ToArrayAsync());
        }
    }

    [Fact]
    public async Task Unconfigured_google_connection_fails_without_creating_state()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var founder = await fixture.LoginOidcAsync("google-disabled", "google-disabled@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic", false), Guid.NewGuid());
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            "/api/chief/google/connect", new ChiefGoogleConnectRequest(conversation.Id)),
            HttpStatusCode.ServiceUnavailable, "googleNotConfigured");
        await using var db = fixture.Db();
        Assert.Empty(await db.ChiefGoogleAuthorizations.ToArrayAsync());
    }

    [Fact]
    public async Task Disconnect_invalidates_a_callback_waiting_for_Google_token_exchange()
    {
        var google = new FakeGoogle { BlockAuthorization = true };
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
            ConfigureGoogle(o, google));
        using var founder = await fixture.LoginOidcAsync("google-callback-race", "race@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic", false), Guid.NewGuid());
        var connect = await founder.PostAsync<ChiefGoogleConnectDto>("/api/chief/google/connect",
            new ChiefGoogleConnectRequest(conversation.Id));
        var state = Query(new Uri(connect.AuthorizationUrl), "state");
        var callback = founder.SendAsync(HttpMethod.Get,
            $"/api/chief/google/callback?state={Uri.EscapeDataString(state)}&code=synthetic-code");
        await google.AuthorizationEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var disconnected = await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(
                await founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection"));
            Assert.True(disconnected.Disconnected);
        }
        finally { google.ReleaseAuthorization.TrySetResult(); }
        await ApiClient.ProblemAsync(await callback, HttpStatusCode.Conflict, "googleStateInvalid");
        Assert.False((await founder.GetAsync<ChiefGoogleConnectionDto>("/api/chief/google/connection")).Connected);
        await using var db = fixture.Db();
        Assert.All(await db.ChiefGoogleAuthorizations.ToArrayAsync(),
            x => Assert.Equal(string.Empty, x.ProtectedCodeVerifier));
    }

    [Fact]
    public async Task Disconnect_waits_for_an_authorized_Drive_read_and_blocks_later_imports()
    {
        var google = new FakeGoogle { BlockDownload = true };
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
            ConfigureGoogle(o, google));
        using var founder = await fixture.LoginOidcAsync("google-download-race", "download@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic", false), Guid.NewGuid());
        var connect = await founder.PostAsync<ChiefGoogleConnectDto>("/api/chief/google/connect",
            new ChiefGoogleConnectRequest(conversation.Id));
        var state = Query(new Uri(connect.AuthorizationUrl), "state");
        using (var result = await founder.SendAsync(HttpMethod.Get,
            $"/api/chief/google/callback?state={Uri.EscapeDataString(state)}&code=synthetic-code"))
            Assert.Equal("/", result.RequestMessage?.RequestUri?.AbsolutePath);
        var selectionPath = $"/api/chief/conversations/{conversation.Id}/google/drive-selections";
        await founder.PostAsync<ChiefGoogleDriveSelectionDto>(selectionPath,
            new ChiefGoogleDriveSelectRequest("File_123"));
        var importPath = $"{selectionPath}/File_123/import";
        var import = founder.SendAsync(HttpMethod.Post, importPath, key: Guid.NewGuid());
        await google.DownloadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disconnect = founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection");
        try
        {
            Assert.NotSame(disconnect, await Task.WhenAny(disconnect, Task.Delay(250)));
        }
        finally { google.ReleaseDownload.TrySetResult(); }
        using var imported = await import;
        Assert.True(imported.IsSuccessStatusCode || imported.StatusCode == HttpStatusCode.NotFound);
        var disconnected = await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(await disconnect);
        Assert.True(disconnected.Disconnected);
        var downloads = google.DownloadCalls;
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, importPath, key: Guid.NewGuid()),
            HttpStatusCode.Conflict, "googleDisconnected");
        Assert.Equal(downloads, google.DownloadCalls);
    }

    private static void ConfigureGoogle(CaptureTestOptions options, FakeGoogle google)
    {
        options.GoogleHandler = google;
        options.Configuration["Google:ClientId"] = "synthetic-client";
        options.Configuration["Google:ClientSecret"] = "synthetic-secret";
        options.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
    }

    private static string Query(Uri uri, string name)
    {
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = pair.Split('=', 2);
            if (Uri.UnescapeDataString(pieces[0]) == name)
                return Uri.UnescapeDataString(pieces.ElementAtOrDefault(1) ?? "");
        }
        throw new InvalidOperationException($"Missing expected synthetic OAuth query field: {name}");
    }

    private sealed class FakeGoogle : HttpMessageHandler
    {
        public bool BlockAuthorization { get; init; }
        public bool BlockDownload { get; init; }
        public TaskCompletionSource AuthorizationEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseAuthorization { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DownloadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseDownload { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int AuthorizationCalls { get; private set; }
        public int RefreshCalls { get; private set; }
        public int RevokeCalls { get; private set; }
        public int DownloadCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.Host == "oauth2.googleapis.com" && request.RequestUri.AbsolutePath == "/token")
            {
                var form = await request.Content!.ReadAsStringAsync(ct);
                if (form.Contains("grant_type=authorization_code", StringComparison.Ordinal))
                {
                    AuthorizationCalls++;
                    if (BlockAuthorization)
                    {
                        AuthorizationEntered.TrySetResult();
                        await ReleaseAuthorization.Task.WaitAsync(ct);
                    }
                    return Json("{\"access_token\":\"synthetic-access-1\",\"refresh_token\":\"synthetic-refresh\",\"scope\":\"https://www.googleapis.com/auth/drive.readonly\",\"expires_in\":3600}");
                }
                if (form.Contains("grant_type=refresh_token", StringComparison.Ordinal))
                {
                    RefreshCalls++;
                    return Json("{\"access_token\":\"synthetic-access-2\",\"expires_in\":3600}");
                }
            }
            if (request.RequestUri?.Host == "oauth2.googleapis.com" && request.RequestUri.AbsolutePath == "/revoke")
            {
                RevokeCalls++;
                return new(HttpStatusCode.OK);
            }
            if (request.RequestUri?.Host == "www.googleapis.com" &&
                request.RequestUri.AbsolutePath == "/drive/v3/files/File_123")
            {
                if (request.RequestUri.Query.Contains("fields=", StringComparison.Ordinal))
                    return Json("{\"id\":\"File_123\",\"name\":\"brief.txt\",\"mimeType\":\"text/plain\",\"capabilities\":{\"canDownload\":true},\"trashed\":false}");
                if (request.RequestUri.Query.Contains("alt=media", StringComparison.Ordinal))
                {
                    DownloadCalls++;
                    Assert.StartsWith("synthetic-access", request.Headers.Authorization?.Parameter);
                    if (BlockDownload)
                    {
                        DownloadEntered.TrySetResult();
                        await ReleaseDownload.Task.WaitAsync(ct);
                    }
                    return new(HttpStatusCode.OK)
                    { Content = new StringContent("Synthetic selected Drive context", Encoding.UTF8, "text/plain") };
                }
            }
            return new(HttpStatusCode.BadGateway);
        }

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
