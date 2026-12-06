using System.Net;
using System.Text;
using System.Text.Json;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefGoogleCapabilityTests
{
    [Fact]
    public async Task Calendar_selection_rechecks_exact_window_and_disconnect_invalidates_it()
    {
        var google = new CapabilityGoogle();
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await f.LoginOidcAsync("calendar-selection-founder", "calendar-selection@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic scheduling goal", false), Guid.NewGuid());
        await ConnectAsync(founder, conversation.Id, "calendar", "calendar-code");
        var basePath = $"/api/chief/conversations/{conversation.Id}";
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var end = start.AddHours(1);
        var busy = await founder.PostAsync<ChiefCalendarFreeBusyDto>(basePath + "/google/calendar/freebusy",
            new ChiefCalendarFreeBusyRequest(start, end, true));
        Assert.NotNull(busy.CheckId);
        var selectedRequest = new ChiefAvailabilitySelectionRequest(conversation.Version, "calendar",
            start, end, busy.CheckId, true, true);
        var callsBeforeInvalid = google.FreeBusyCalls;
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", selectedRequest with { CalendarReadConsent = false },
            Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", selectedRequest with { UseInPlanConsent = false },
            Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", selectedRequest with { EndUtc = start.AddDays(8) },
            Guid.NewGuid()), HttpStatusCode.BadRequest);
        Assert.Equal(callsBeforeInvalid, google.FreeBusyCalls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", selectedRequest, Guid.NewGuid()),
            HttpStatusCode.Conflict, "availabilityBusy");
        google.CalendarEmpty = true;
        var free = await founder.PostAsync<ChiefCalendarFreeBusyDto>(basePath + "/google/calendar/freebusy",
            new ChiefCalendarFreeBusyRequest(start, end, true));
        f.Clock.Advance(TimeSpan.FromMinutes(6));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", selectedRequest with { CalendarCheckId = free.CheckId },
            Guid.NewGuid()), HttpStatusCode.Conflict, "availabilityStale");
        var fresh = await founder.PostAsync<ChiefCalendarFreeBusyDto>(basePath + "/google/calendar/freebusy",
            new ChiefCalendarFreeBusyRequest(start, end, true));
        var key = Guid.NewGuid();
        var request = selectedRequest with { CalendarCheckId = fresh.CheckId };
        var selection = await founder.PostAsync<ChiefAvailabilitySelectionDto>(
            basePath + "/availability-selections", request, key);
        Assert.Equal("calendar", selection.Kind);
        Assert.NotNull(selection.CheckedAt);
        var calls = google.FreeBusyCalls;
        Assert.Equal(selection.Id, (await founder.PostAsync<ChiefAvailabilitySelectionDto>(
            basePath + "/availability-selections", request, key)).Id);
        Assert.Equal(calls, google.FreeBusyCalls);
        await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(await founder.SendAsync(HttpMethod.Delete,
            "/api/chief/google/connection"));
        await using (var db = f.Db())
            Assert.All(await db.ChiefCalendarChecks.ToArrayAsync(), x => Assert.Equal("[]", x.BusyJson));
        Assert.Empty(await founder.GetAsync<ChiefAvailabilitySelectionDto[]>(basePath + "/availability-selections"));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            basePath + "/availability-selections", request, key), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Disconnect_waits_through_calendar_read_and_check_recording()
    {
        var google = new CapabilityGoogle { BlockFreeBusy = true, CalendarEmpty = true };
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await f.LoginOidcAsync("calendar-fence-founder", "calendar-fence@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Private synthetic schedule", false), Guid.NewGuid());
        await ConnectAsync(founder, conversation.Id, "calendar", "calendar-code");
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var read = founder.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{conversation.Id}/google/calendar/freebusy",
            new ChiefCalendarFreeBusyRequest(start, start.AddHours(1), true));
        await google.FreeBusyEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disconnect = founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection");
        try { Assert.NotSame(disconnect, await Task.WhenAny(disconnect, Task.Delay(250))); }
        finally { google.ReleaseFreeBusy.TrySetResult(); }
        var checkedWindow = await ApiClient.ReadAsync<ChiefCalendarFreeBusyDto>(await read);
        Assert.NotNull(checkedWindow.CheckId);
        Assert.True((await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(await disconnect)).Disconnected);
        await using var db = f.Db();
        var saved = await db.ChiefCalendarChecks.SingleAsync(x => x.Id == checkedWindow.CheckId);
        Assert.Equal("[]", saved.BusyJson);
        Assert.True(saved.ExpiresAt <= f.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Gmail_import_ignores_unnamed_plain_text_attachment_and_chooses_one_inline_alternative()
    {
        var google = new CapabilityGoogle();
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await f.LoginOidcAsync("gmail-mime-founder", "gmail-mime@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Private synthetic goal", false), Guid.NewGuid());
        await ConnectAsync(founder, conversation.Id, "gmail", "gmail-code");
        var path = $"/api/chief/conversations/{conversation.Id}/google/gmail";
        Assert.Equal(["Message_Mime"], (await founder.PostAsync<ChiefGmailSearchDto>(path + "/search",
            new ChiefGmailSearchRequest("mime"))).MessageIds);
        Assert.Equal(0, google.FullCalls);
        var imported = await founder.PostAsync<ChiefSourceDto>(path + "/import",
            new ChiefGmailImportRequest("Message_Mime", true), Guid.NewGuid());
        Assert.Equal("Inline selected body", imported.ExtractedText);
        Assert.DoesNotContain("Attachment hidden", imported.ExtractedText);
        Assert.DoesNotContain("Second alternative", imported.ExtractedText);
        Assert.Equal(1, google.FullCalls);
        await using var db = f.Db();
        Assert.Equal("Inline selected body", (await db.ChiefSources.SingleAsync()).ExtractedText);
    }

    [Fact]
    public async Task Disconnect_waits_for_selected_Gmail_read_and_blocks_later_fetches()
    {
        var google = new CapabilityGoogle { BlockSearch = true };
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await f.LoginOidcAsync("gmail-fence-founder", "gmail-fence@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Private synthetic goal", false), Guid.NewGuid());
        await ConnectAsync(founder, conversation.Id, "gmail", "gmail-code");
        var path = $"/api/chief/conversations/{conversation.Id}/google/gmail/search";
        var search = founder.SendAsync(HttpMethod.Post, path, new ChiefGmailSearchRequest("from:synthetic"));
        await google.SearchEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disconnect = founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection");
        try { Assert.NotSame(disconnect, await Task.WhenAny(disconnect, Task.Delay(250))); }
        finally { google.ReleaseSearch.TrySetResult(); }
        Assert.Equal(["Message_123"], (await ApiClient.ReadAsync<ChiefGmailSearchDto>(await search)).MessageIds);
        Assert.True((await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(await disconnect)).Disconnected);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            new ChiefGmailSearchRequest("from:synthetic")), HttpStatusCode.Conflict, "googleDisconnected");
        Assert.Equal(1, google.SearchCalls);
    }

    [Fact]
    public async Task Capability_grants_preserve_Drive_and_gate_explicit_Gmail_and_Calendar_reads()
    {
        var google = new CapabilityGoogle();
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false, configureCapture: o =>
        {
            o.GoogleHandler = google;
            o.Configuration["Google:ClientId"] = "synthetic-client";
            o.Configuration["Google:ClientSecret"] = "synthetic-secret";
            o.Configuration["Google:RedirectUri"] = "http://localhost/api/chief/google/callback";
        });
        using var founder = await f.LoginOidcAsync("capability-founder", "capability@example.invalid");
        using var other = await f.LoginOidcAsync("capability-other", "other@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Private synthetic goal", false), Guid.NewGuid());
        await ConnectAsync(founder, conversation.Id, "drive", "drive-code");
        var drive = await founder.GetAsync<ChiefGoogleConnectionDto>("/api/chief/google/connection");
        Assert.True(drive.Connected);

        var denied = await founder.PostAsync<ChiefGoogleConnectDto>(
            "/api/chief/google/capabilities/gmail/connect", new ChiefGoogleConnectRequest(conversation.Id));
        var deniedState = Query(new Uri(denied.AuthorizationUrl), "state");
        using (var response = await founder.SendAsync(HttpMethod.Get,
            $"/api/chief/google/callback?state={Uri.EscapeDataString(deniedState)}&error=access_denied"))
            Assert.Contains("google=denied", response.RequestMessage?.RequestUri?.Query);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"/api/chief/google/callback?state={Uri.EscapeDataString(deniedState)}&code=gmail-code"),
            HttpStatusCode.Conflict, "googleStateInvalid");
        Assert.True((await founder.GetAsync<ChiefGoogleConnectionDto>("/api/chief/google/connection")).Connected);

        await ConnectAsync(founder, conversation.Id, "gmail", "extra-code", expectFailure: true);
        Assert.DoesNotContain(await founder.GetAsync<ChiefGoogleCapabilityConnectionDto[]>("/api/chief/google/connections"),
            x => x.Capability == "gmail" && x.Connected);
        await ConnectAsync(founder, conversation.Id, "gmail", "gmail-code");
        await ConnectAsync(founder, conversation.Id, "calendar", "calendar-code");
        var connections = await founder.GetAsync<ChiefGoogleCapabilityConnectionDto[]>("/api/chief/google/connections");
        Assert.Equal(3, connections.Length);
        Assert.All(connections, x => Assert.True(x.Connected));
        await using (var db = f.Db())
        {
            var grants = await db.ChiefGoogleCapabilityGrants.ToArrayAsync();
            Assert.Equal(2, grants.Length);
            Assert.All(grants, x =>
            {
                Assert.DoesNotContain("synthetic-access", x.ProtectedAccessToken);
                Assert.DoesNotContain("synthetic-refresh", x.ProtectedRefreshToken);
            });
            Assert.Single(await db.ChiefGoogleConnections.ToArrayAsync());
        }

        var gmail = $"/api/chief/conversations/{conversation.Id}/google/gmail";
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Post, gmail + "/search",
            new ChiefGmailSearchRequest("from:synthetic")), HttpStatusCode.NotFound);
        var search = await founder.PostAsync<ChiefGmailSearchDto>(gmail + "/search",
            new ChiefGmailSearchRequest("from:synthetic"));
        Assert.Equal(["Message_123"], search.MessageIds);
        Assert.Equal(0, google.FullCalls);
        var preview = await founder.PostAsync<ChiefGmailPreviewDto>(gmail + "/preview",
            new ChiefGmailMessageRequest("Message_123"));
        Assert.Equal("Synthetic sender", preview.From);
        Assert.Equal("Synthetic subject", preview.Subject);
        Assert.Equal(0, google.FullCalls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, gmail + "/import",
            new ChiefGmailImportRequest("Message_123", false), Guid.NewGuid()), HttpStatusCode.BadRequest);
        var key = Guid.NewGuid();
        var imported = await founder.PostAsync<ChiefSourceDto>(gmail + "/import",
            new ChiefGmailImportRequest("Message_123", true), key);
        Assert.Equal("Plain message content", imported.ExtractedText);
        Assert.Equal("googleGmail", imported.Origin);
        Assert.Equal("Message_123", imported.ProviderResourceId);
        Assert.Equal(1, google.FullCalls);
        Assert.Equal(imported.Id, (await founder.PostAsync<ChiefSourceDto>(gmail + "/import",
            new ChiefGmailImportRequest("Message_123", true), key)).Id);
        Assert.Equal(1, google.FullCalls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, gmail + "/import",
            new ChiefGmailImportRequest("Another_123", true), key), HttpStatusCode.Conflict, "idempotencyConflict");
        await using (var db = f.Db())
        {
            Assert.Single(await db.ChiefSources.Where(x => x.Origin == "googleGmail").ToArrayAsync());
            Assert.Empty(await db.ChiefProjects.ToArrayAsync());
        }

        var calendar = $"/api/chief/conversations/{conversation.Id}/google/calendar/freebusy";
        var min = DateTimeOffset.UtcNow.AddHours(1);
        var request = new ChiefCalendarFreeBusyRequest(min, min.AddHours(2), true);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, calendar,
            request with { ReadConsent = false }), HttpStatusCode.BadRequest);
        var busy = await founder.PostAsync<ChiefCalendarFreeBusyDto>(calendar, request);
        Assert.Single(busy.Busy);
        Assert.Equal(min, busy.Busy[0].Start);
        Assert.Equal(min.AddMinutes(30), busy.Busy[0].End);
        Assert.Equal(1, google.FreeBusyCalls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, calendar,
            request with { TimeMax = min.AddDays(8) }), HttpStatusCode.BadRequest);

        var disconnected = await ApiClient.ReadAsync<ChiefGoogleDisconnectDto>(
            await founder.SendAsync(HttpMethod.Delete, "/api/chief/google/connection"));
        Assert.True(disconnected.Disconnected);
        Assert.True(disconnected.ProviderRevocationConfirmed);
        Assert.All(await founder.GetAsync<ChiefGoogleCapabilityConnectionDto[]>("/api/chief/google/connections"),
            x => Assert.False(x.Connected));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, gmail + "/search",
            new ChiefGmailSearchRequest("from:synthetic")), HttpStatusCode.Conflict, "googleDisconnected");
        Assert.Equal(1, google.SearchCalls);
        Assert.Equal("Plain message content", (await founder.GetAsync<ChiefSourceDto>(
            $"/api/chief/conversations/{conversation.Id}/sources/{imported.Id}")).ExtractedText);
    }

    private static async Task ConnectAsync(ApiClient client, Guid conversationId,
        string capability, string code, bool expectFailure = false)
    {
        var path = capability == "drive" ? "/api/chief/google/connect" :
            $"/api/chief/google/capabilities/{capability}/connect";
        var start = await client.PostAsync<ChiefGoogleConnectDto>(path, new ChiefGoogleConnectRequest(conversationId));
        var authorize = new Uri(start.AuthorizationUrl);
        var scope = Query(authorize, "scope");
        Assert.Contains(capability == "calendar" ? "calendar.events.freebusy" :
            capability == "gmail" ? "gmail.readonly" : "drive.readonly", scope);
        Assert.DoesNotContain(" ", scope);
        Assert.Equal("S256", Query(authorize, "code_challenge_method"));
        var state = Query(authorize, "state");
        var callback = $"/api/chief/google/callback?state={Uri.EscapeDataString(state)}&code={code}";
        if (expectFailure)
            await ApiClient.ProblemAsync(await client.SendAsync(HttpMethod.Get, callback),
                HttpStatusCode.ServiceUnavailable, "googleReconnectRequired");
        else
        {
            using var response = await client.SendAsync(HttpMethod.Get, callback);
            Assert.Contains("google=connected", response.RequestMessage?.RequestUri?.Query);
        }
    }

    private static string Query(Uri uri, string name)
    {
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = pair.Split('=', 2);
            if (Uri.UnescapeDataString(pieces[0]) == name)
                return Uri.UnescapeDataString(pieces.ElementAtOrDefault(1) ?? "");
        }
        throw new InvalidOperationException($"Missing synthetic OAuth field {name}.");
    }

    private sealed class CapabilityGoogle : HttpMessageHandler
    {
        public bool CalendarEmpty { get; set; }
        public bool BlockFreeBusy { get; init; }
        public TaskCompletionSource FreeBusyEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFreeBusy { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool BlockSearch { get; init; }
        public TaskCompletionSource SearchEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSearch { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SearchCalls { get; private set; }
        public int FullCalls { get; private set; }
        public int FreeBusyCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "oauth2.googleapis.com" && uri.AbsolutePath == "/token")
            {
                var form = await request.Content!.ReadAsStringAsync(ct);
                var scope = form.Contains("calendar-code", StringComparison.Ordinal) ?
                    "https://www.googleapis.com/auth/calendar.events.freebusy" :
                    form.Contains("gmail-code", StringComparison.Ordinal) ?
                    "https://www.googleapis.com/auth/gmail.readonly" :
                    form.Contains("extra-code", StringComparison.Ordinal) ?
                    "https://www.googleapis.com/auth/gmail.readonly https://www.googleapis.com/auth/drive.readonly" :
                    "https://www.googleapis.com/auth/drive.readonly";
                return Json($"{{\"access_token\":\"synthetic-access-{scope.Split('/').Last()}\",\"refresh_token\":\"synthetic-refresh-{scope.Split('/').Last()}\",\"scope\":\"{scope}\",\"expires_in\":3600}}");
            }
            if (uri.Host == "oauth2.googleapis.com" && uri.AbsolutePath == "/revoke")
                return new(HttpStatusCode.OK);
            if (uri.Host == "gmail.googleapis.com" && uri.AbsolutePath == "/gmail/v1/users/me/messages")
            {
                SearchCalls++;
                Assert.Contains("maxResults=10", uri.Query);
                if (BlockSearch)
                {
                    SearchEntered.TrySetResult();
                    await ReleaseSearch.Task.WaitAsync(ct);
                }
                return uri.Query.Contains("q=mime", StringComparison.Ordinal) ?
                    Json("{\"messages\":[{\"id\":\"Message_Mime\"}]}") :
                    Json("{\"messages\":[{\"id\":\"Message_123\",\"threadId\":\"Thread_123\"}],\"nextPageToken\":\"ignored\"}");
            }
            if (uri.Host == "gmail.googleapis.com" &&
                uri.AbsolutePath.EndsWith("/Message_Mime", StringComparison.Ordinal) &&
                uri.Query.Contains("format=full", StringComparison.Ordinal))
            {
                FullCalls++;
                static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                return Json(JsonSerializer.Serialize(new
                {
                    id = "Message_Mime",
                    payload = new
                    {
                        mimeType = "multipart/mixed",
                        parts = new object[]
                        {
                            new { mimeType = "text/plain", filename = "", headers = new[]
                                { new { name = "Content-Disposition", value = "attachment" } },
                                body = new { data = Encode("Attachment hidden") } },
                            new { mimeType = "multipart/alternative", parts = new object[]
                                {
                                    new { mimeType = "text/html", body = new { data = Encode("<b>HTML</b>") } },
                                    new { mimeType = "text/plain", headers = new[]
                                        { new { name = "Content-Disposition", value = "inline" } },
                                        body = new { data = Encode("Inline selected body") } },
                                    new { mimeType = "text/plain", body = new { data = Encode("Second alternative") } }
                                } }
                        }
                    }
                }));
            }
            if (uri.Host == "gmail.googleapis.com" && uri.AbsolutePath.EndsWith("/Message_123", StringComparison.Ordinal))
            {
                if (uri.Query.Contains("format=metadata", StringComparison.Ordinal))
                    return Json("{\"id\":\"Message_123\",\"payload\":{\"headers\":[{\"name\":\"From\",\"value\":\"Synthetic sender\"},{\"name\":\"Date\",\"value\":\"Synthetic date\"},{\"name\":\"Subject\",\"value\":\"Synthetic subject\"}],\"body\":{\"data\":\"SHIDDEN\"}}}");
                if (uri.Query.Contains("format=full", StringComparison.Ordinal))
                {
                    FullCalls++;
                    var plain = Convert.ToBase64String(Encoding.UTF8.GetBytes("Plain message content"))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    var html = Convert.ToBase64String(Encoding.UTF8.GetBytes("<b>HTML private content</b>"))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    return Json($"{{\"id\":\"Message_123\",\"payload\":{{\"mimeType\":\"multipart/alternative\",\"parts\":[{{\"mimeType\":\"text/html\",\"body\":{{\"data\":\"{html}\"}}}},{{\"mimeType\":\"text/plain\",\"body\":{{\"data\":\"{plain}\"}}}}]}}}}");
                }
            }
            if (uri.Host == "www.googleapis.com" && uri.AbsolutePath == "/calendar/v3/freeBusy")
            {
                FreeBusyCalls++;
                if (BlockFreeBusy)
                {
                    FreeBusyEntered.TrySetResult();
                    await ReleaseFreeBusy.Task.WaitAsync(ct);
                }
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal("primary", body.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
                var min = DateTimeOffset.Parse(body.RootElement.GetProperty("timeMin").GetString()!);
                if (CalendarEmpty)
                    return Json("{\"calendars\":{\"primary\":{\"busy\":[]}}}");
                return Json(JsonSerializer.Serialize(new
                {
                    calendars = new { primary = new { busy = new[] { new { start = min, end = min.AddMinutes(30) } } } },
                    hiddenEventTitle = "Never return this"
                }));
            }
            return new(HttpStatusCode.BadGateway);
        }

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
