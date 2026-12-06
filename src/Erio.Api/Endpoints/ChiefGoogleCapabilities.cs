using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Erio.Api.Endpoints;

internal sealed partial class ChiefGoogleService
{
    private IDataProtector CapabilityProtector(Guid accountId, string capability) =>
        protection.CreateProtector("Erio.Chief.Google.Capability.v1", accountId.ToString("D"), capability);

    public async Task<Guid> DenyAsync(EditorialActor actor, string state, CancellationToken ct)
    {
        if (state.Length is < 30 or > 200)
            throw EditorialException.Invalid("The Google authorization response is invalid. Start again.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var stateHash = Hash(state);
        var attempt = await db.ChiefGoogleAuthorizations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefGoogleAuthorizations] WITH (UPDLOCK,HOLDLOCK) WHERE [StateHash] = {stateHash} AND [AccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Conflict("googleStateInvalid", "Start a new Google connection.");
        if (attempt.ConsumedAt is not null || attempt.ExpiresAt <= Now)
            throw EditorialException.Conflict("googleStateInvalid", "Start a new Google connection.");
        _ = await db.ChiefConversations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == attempt.ConversationId && x.OwnerAccountId == actor.AccountId, ct)
            ?? throw EditorialException.Missing();
        attempt.ConsumedAt = Now;
        attempt.ProtectedCodeVerifier = string.Empty;
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, attempt.ConversationId,
            "chief.google." + attempt.Capability + ".denied"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return attempt.ConversationId;
    }

    public async Task<ChiefGoogleCapabilityConnectionDto[]> ConnectionsAsync(EditorialActor actor, CancellationToken ct)
    {
        await ActiveAccountAsync(actor.AccountId, ct);
        var drive = await db.ChiefGoogleConnections.AsNoTracking().SingleOrDefaultAsync(x =>
            x.AccountId == actor.AccountId, ct);
        var grants = await db.ChiefGoogleCapabilityGrants.AsNoTracking().Where(x =>
            x.AccountId == actor.AccountId).ToArrayAsync(ct);
        return new[] { "drive", "gmail", "calendar" }.Select(capability =>
        {
            if (capability == "drive")
                return new ChiefGoogleCapabilityConnectionDto("drive", drive is not null,
                    drive?.GrantedScopes.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [], drive?.ConnectedAt);
            var grant = grants.SingleOrDefault(x => x.Capability == capability);
            return new ChiefGoogleCapabilityConnectionDto(capability, grant is not null,
                grant is null ? [] : [grant.GrantedScope], grant?.ConnectedAt);
        }).ToArray();
    }

    private async Task<(string Token, int Version)> CapabilityAccessAsync(EditorialActor actor,
        string capability, CancellationToken ct)
    {
        var settings = Settings();
        await ActiveAccountAsync(actor.AccountId, ct);
        var grant = await db.ChiefGoogleCapabilityGrants.AsNoTracking().SingleOrDefaultAsync(x =>
            x.AccountId == actor.AccountId && x.Capability == capability, ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "Connect this Google capability before using it.");
        if (!HasOnlyScope(grant.GrantedScope, ScopeFor(capability)))
            throw EditorialException.Conflict("googleReconnectRequired", "Reconnect with the required read-only capability.");
        var protector = CapabilityProtector(actor.AccountId, capability);
        if (grant.AccessExpiresAt > Now.AddMinutes(1))
            return (protector.Unprotect(grant.ProtectedAccessToken), grant.Version);
        var refresh = protector.Unprotect(grant.ProtectedRefreshToken);
        var token = await ExchangeAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret
        }, ct);
        if (token.Scope is not null && !HasOnlyScope(token.Scope, ScopeFor(capability)))
            throw EditorialException.Conflict("googleReconnectRequired", "Reconnect with the required read-only capability.");
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var current = await db.ChiefGoogleCapabilityGrants.SingleOrDefaultAsync(x =>
            x.AccountId == actor.AccountId && x.Capability == capability, ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "The Google connection was removed.");
        if (current.Version != grant.Version)
            throw EditorialException.Conflict("googleConnectionChanged", "Refresh the Google connection state and retry.");
        current.ProtectedAccessToken = protector.Protect(token.AccessToken);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken))
            current.ProtectedRefreshToken = protector.Protect(token.RefreshToken);
        current.AccessExpiresAt = Now.AddSeconds(token.ExpiresIn);
        current.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (token.AccessToken, current.Version);
    }

    private async Task<T> ReadCapabilityAsync<T>(EditorialActor actor, Guid conversationId,
        string capability, Func<string, CancellationToken, Task<T>> read, string auditAction,
        CancellationToken ct)
    {
        await chief.GetAsync(actor, conversationId, ct);
        var access = await CapabilityAccessAsync(actor, capability, ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        await RequireCurrentCapabilityAsync(actor.AccountId, capability, access.Version, ct);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        T value;
        try { value = await read(access.Token, deadline.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new EditorialException(503, "googleUnavailable", "Google did not complete the read-only request."); }
        catch (HttpRequestException)
        { throw new EditorialException(503, "googleUnavailable", "Google did not complete the read-only request."); }
        catch (IOException)
        { throw new EditorialException(503, "googleUnavailable", "Google did not complete the read-only request."); }
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, conversationId, auditAction));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return value;
    }

    private async Task RequireCurrentCapabilityAsync(Guid accountId, string capability,
        int version, CancellationToken ct)
    {
        var current = await db.ChiefGoogleCapabilityGrants.AsNoTracking().SingleOrDefaultAsync(x =>
            x.AccountId == accountId && x.Capability == capability, ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "The Google capability was disconnected.");
        if (current.Version != version || !HasOnlyScope(current.GrantedScope, ScopeFor(capability)))
            throw EditorialException.Conflict("googleConnectionChanged", "Refresh the Google connection and retry.");
    }

    private static void ValidateMessageId(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId) || messageId.Length > 200 ||
            messageId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw EditorialException.Invalid("Choose one valid Gmail message ID.");
    }

    public Task<ChiefGmailSearchDto> SearchGmailAsync(EditorialActor actor, Guid conversationId,
        ChiefGmailSearchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > 200 ||
            request.Query.Any(char.IsControl))
            throw EditorialException.Invalid("Enter a Gmail query of at most 200 characters.");
        try { _ = new UTF8Encoding(false, true).GetByteCount(request.Query); }
        catch (EncoderFallbackException)
        { throw EditorialException.Invalid("Enter valid Unicode in the Gmail query."); }
        return ReadCapabilityAsync(actor, conversationId, "gmail", async (access, token) =>
        {
            var url = "https://gmail.googleapis.com/gmail/v1/users/me/messages?maxResults=10&q=" +
                Uri.EscapeDataString(request.Query);
            using var providerRequest = new HttpRequestMessage(HttpMethod.Get, url);
            providerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await Client.SendAsync(providerRequest, HttpCompletionOption.ResponseHeadersRead, token);
            RequireCapabilityHttpSuccess(response);
            using var json = await ReadCapabilityJsonAsync(response, 16 * 1024, token);
            try
            {
                var root = json.RootElement;
                if (!root.TryGetProperty("messages", out var messages)) return new ChiefGmailSearchDto([]);
                if (messages.ValueKind != JsonValueKind.Array || messages.GetArrayLength() > 10)
                    throw new JsonException();
                var ids = messages.EnumerateArray().Select(x => x.GetProperty("id").GetString()).ToArray();
                foreach (var id in ids) ValidateMessageId(id);
                if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length) throw new JsonException();
                return new ChiefGmailSearchDto(ids!);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or EditorialException)
            { throw new EditorialException(503, "googleResponseInvalid", "Google returned invalid Gmail search results."); }
        }, "chief.google.gmail.search", ct);
    }

    public Task<ChiefGmailPreviewDto> PreviewGmailAsync(EditorialActor actor, Guid conversationId,
        ChiefGmailMessageRequest request, CancellationToken ct)
    {
        ValidateMessageId(request.MessageId);
        return ReadCapabilityAsync(actor, conversationId, "gmail", async (access, token) =>
        {
            using var providerRequest = new HttpRequestMessage(HttpMethod.Get,
                $"https://gmail.googleapis.com/gmail/v1/users/me/messages/{Uri.EscapeDataString(request.MessageId)}" +
                "?format=metadata&metadataHeaders=From&metadataHeaders=Date&metadataHeaders=Subject");
            providerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await Client.SendAsync(providerRequest, HttpCompletionOption.ResponseHeadersRead, token);
            RequireCapabilityHttpSuccess(response);
            using var json = await ReadCapabilityJsonAsync(response, 16 * 1024, token);
            try
            {
                var root = json.RootElement;
                if (root.GetProperty("id").GetString() != request.MessageId) throw new JsonException();
                var headers = root.GetProperty("payload").GetProperty("headers");
                if (headers.ValueKind != JsonValueKind.Array || headers.GetArrayLength() > 50)
                    throw new JsonException();
                var selected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var header in headers.EnumerateArray())
                {
                    var name = header.GetProperty("name").GetString();
                    if (name is null || !new[] { "From", "Date", "Subject" }.Contains(name, StringComparer.OrdinalIgnoreCase))
                        continue;
                    var value = header.GetProperty("value").GetString();
                    if (value is null || value.Length > 300 || value.Any(char.IsControl)) throw new JsonException();
                    selected.TryAdd(name, value);
                }
                return new ChiefGmailPreviewDto(request.MessageId,
                    selected.GetValueOrDefault("From") ?? "", selected.GetValueOrDefault("Date") ?? "",
                    selected.GetValueOrDefault("Subject") ?? "");
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw new EditorialException(503, "googleResponseInvalid", "Google returned invalid Gmail metadata."); }
        }, "chief.google.gmail.preview", ct);
    }

    public async Task<ChiefSourceDto> ImportGmailAsync(EditorialActor actor, Guid conversationId,
        ChiefGmailImportRequest request, Guid key, CancellationToken ct)
    {
        if (!request.ImportConsent) throw EditorialException.Invalid("Confirm import of this exact Gmail message.");
        ValidateMessageId(request.MessageId);
        if (key == Guid.Empty) throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
        await chief.GetAsync(actor, conversationId, ct);
        var access = await CapabilityAccessAsync(actor, "gmail", ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        await RequireCurrentCapabilityAsync(actor.AccountId, "gmail", access.Version, ct);
        var hash = Hash($"googleGmail\n{conversationId:D}\n{request.MessageId}");
        var prior = await db.ChiefSources.AsNoTracking().SingleOrDefaultAsync(x =>
            x.OwnerAccountId == actor.AccountId && x.IdempotencyKey == key, ct);
        if (prior is not null)
        {
            if (prior.DeletedAt is not null)
                throw EditorialException.Conflict("sourceDeleted", "A deleted source cannot be restored by retry.");
            if (prior.RequestHash != hash || prior.Origin != "googleGmail" ||
                prior.ConversationId != conversationId || prior.ProviderResourceId != request.MessageId)
                throw EditorialException.Conflict("idempotencyConflict", "The key was used for different content.");
            await tx.CommitAsync(ct);
            return GmailSource(prior);
        }
        if (await db.ChiefSources.CountAsync(x => x.ConversationId == conversationId &&
            x.OwnerAccountId == actor.AccountId && x.DeletedAt == null, ct) >= 50)
            throw EditorialException.Conflict("sourceLimit", "Delete a private source before importing another.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        string text;
        try { text = await FullGmailTextAsync(request.MessageId, access.Token, deadline.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new EditorialException(503, "googleUnavailable", "Gmail did not complete the selected message read."); }
        catch (HttpRequestException)
        { throw new EditorialException(503, "googleUnavailable", "Gmail did not complete the selected message read."); }
        catch (IOException)
        { throw new EditorialException(503, "googleUnavailable", "Gmail did not complete the selected message read."); }
        var extracted = ChiefDocumentExtractor.Extract(request.MessageId + ".txt", "text/plain",
            Encoding.UTF8.GetBytes(text));
        var now = Now;
        var source = new ChiefSource
        {
            Id = Guid.NewGuid(),
            OwnerAccountId = actor.AccountId,
            ConversationId = conversationId,
            IdempotencyKey = key,
            RequestHash = hash,
            FileName = extracted.FileName,
            MediaType = extracted.MediaType,
            ExtractedText = extracted.Text,
            Sha256 = Hash(text),
            Origin = "googleGmail",
            ProviderResourceId = request.MessageId,
            CreatedAt = now
        };
        db.ChiefSources.Add(source);
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, conversationId, "chief.google.gmail.imported.private"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return GmailSource(source);
    }

    private static ChiefSourceDto GmailSource(ChiefSource source) =>
        new(source.Id, source.ConversationId, source.FileName, source.MediaType,
            source.Sha256, source.ExtractedText, source.CreatedAt, source.Origin, source.ProviderResourceId);

    private async Task<string> FullGmailTextAsync(string messageId, string access, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://gmail.googleapis.com/gmail/v1/users/me/messages/{Uri.EscapeDataString(messageId)}?format=full");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        RequireCapabilityHttpSuccess(response);
        using var json = await ReadCapabilityJsonAsync(response, 256 * 1024, ct);
        try
        {
            var root = json.RootElement;
            if (root.GetProperty("id").GetString() != messageId) throw new JsonException();
            var parts = new List<string>();
            var seen = 0;
            CollectPlainText(root.GetProperty("payload"), parts, 0, ref seen);
            var text = string.Join("\n", parts);
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20000)
                throw new EditorialException(422, "extractionUnavailable", "The selected message has no bounded plain-text body.");
            return text;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or DecoderFallbackException)
        { throw new EditorialException(503, "googleResponseInvalid", "Gmail returned invalid message content."); }
    }

    private static void CollectPlainText(JsonElement part, List<string> text, int depth, ref int seen)
    {
        if (++seen > 20 || depth > 5) throw new JsonException();
        if (IsAttachment(part)) return;
        var type = part.TryGetProperty("mimeType", out var mime) ? mime.GetString() : "";
        if (type == "text/plain" &&
            part.TryGetProperty("body", out var body) && body.TryGetProperty("data", out var data))
        {
            var encoded = data.GetString();
            if (encoded is null || encoded.Length > 40000) throw new JsonException();
            var base64 = encoded.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            var bytes = Convert.FromBase64String(base64);
            if (bytes.Length > 30000) throw new JsonException();
            text.Add(new UTF8Encoding(false, true).GetString(bytes));
        }
        if (part.TryGetProperty("parts", out var nested))
        {
            if (nested.ValueKind != JsonValueKind.Array) throw new JsonException();
            if (type == "multipart/alternative")
            {
                // Alternatives represent one body. Prefer the first valid plain
                // text rendering and never combine duplicate alternatives.
                foreach (var child in nested.EnumerateArray())
                {
                    var candidate = new List<string>();
                    CollectPlainText(child, candidate, depth + 1, ref seen);
                    if (candidate.Count == 0) continue;
                    text.AddRange(candidate);
                    break;
                }
            }
            else
                foreach (var child in nested.EnumerateArray()) CollectPlainText(child, text, depth + 1, ref seen);
        }
    }

    private static bool IsAttachment(JsonElement part)
    {
        if (part.TryGetProperty("filename", out var file) && !string.IsNullOrEmpty(file.GetString()))
            return true;
        if (part.TryGetProperty("body", out var body) &&
            body.TryGetProperty("attachmentId", out var attachmentId) &&
            !string.IsNullOrEmpty(attachmentId.GetString()))
            return true;
        if (!part.TryGetProperty("headers", out var headers)) return false;
        if (headers.ValueKind != JsonValueKind.Array || headers.GetArrayLength() > 50)
            throw new JsonException();
        foreach (var header in headers.EnumerateArray())
        {
            if (!string.Equals(header.GetProperty("name").GetString(), "Content-Disposition",
                StringComparison.OrdinalIgnoreCase)) continue;
            var disposition = header.GetProperty("value").GetString()?.TrimStart();
            // Missing or unfamiliar dispositions are not authorized as body text.
            return disposition is null ||
                !disposition.StartsWith("inline", StringComparison.OrdinalIgnoreCase) ||
                disposition.Length > 6 && disposition[6] is not (';' or ' ' or '\t');
        }
        return false;
    }

    public async Task<ChiefCalendarFreeBusyDto> CalendarFreeBusyAsync(EditorialActor actor,
        Guid conversationId, ChiefCalendarFreeBusyRequest request, CancellationToken ct)
    {
        if (!request.ReadConsent)
            throw EditorialException.Invalid("Confirm this one-time primary-calendar availability check.");
        if (request.TimeMin >= request.TimeMax ||
            request.TimeMax - request.TimeMin > TimeSpan.FromDays(7) ||
            request.TimeMin < Now.AddDays(-30) || request.TimeMax > Now.AddDays(365))
            throw EditorialException.Invalid("Choose a primary-calendar interval of at most seven days within the supported range.");
        var result = await ReadCapabilityAsync(actor, conversationId, "calendar", async (access, token) =>
        {
            using var providerRequest = new HttpRequestMessage(HttpMethod.Post,
                "https://www.googleapis.com/calendar/v3/freeBusy");
            providerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            providerRequest.Content = new StringContent(JsonSerializer.Serialize(new
            {
                timeMin = request.TimeMin.ToUniversalTime().ToString("O"),
                timeMax = request.TimeMax.ToUniversalTime().ToString("O"),
                timeZone = "UTC",
                items = new[] { new { id = "primary" } }
            }), Encoding.UTF8, "application/json");
            using var response = await Client.SendAsync(providerRequest, HttpCompletionOption.ResponseHeadersRead, token);
            RequireCapabilityHttpSuccess(response);
            using var json = await ReadCapabilityJsonAsync(response, 32 * 1024, token);
            try
            {
                var calendar = json.RootElement.GetProperty("calendars").GetProperty("primary");
                if (calendar.TryGetProperty("errors", out var errors) &&
                    (errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() > 0))
                    throw new JsonException();
                var windows = calendar.GetProperty("busy");
                if (windows.ValueKind != JsonValueKind.Array || windows.GetArrayLength() > 100)
                    throw new JsonException();
                var result = new List<ChiefCalendarBusyDto>();
                foreach (var window in windows.EnumerateArray())
                {
                    if (!DateTimeOffset.TryParse(window.GetProperty("start").GetString(), out var start) ||
                        !DateTimeOffset.TryParse(window.GetProperty("end").GetString(), out var end) ||
                        start >= end || start < request.TimeMin || end > request.TimeMax)
                        throw new JsonException();
                    result.Add(new(start, end));
                }
                return new ChiefCalendarFreeBusyDto(Now, result.ToArray());
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw new EditorialException(503, "googleResponseInvalid", "Google returned invalid availability data."); }
        }, "chief.google.calendar.freebusy.checked", ct);
        return await selections.RecordCalendarCheckAsync(actor, conversationId,
            request.TimeMin, request.TimeMax, result, ct);
    }

    private static void RequireCapabilityHttpSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            throw EditorialException.Missing();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw EditorialException.Conflict("googleReconnectRequired", "Reconnect this Google capability.");
        throw new EditorialException(503, "googleUnavailable", "Google did not complete the read-only request.");
    }

    private static async Task<JsonDocument> ReadCapabilityJsonAsync(HttpResponseMessage response,
        int maximumBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is > 0 && response.Content.Headers.ContentLength > maximumBytes)
            throw new EditorialException(503, "googleResponseTooLarge", "Google returned more data than this read allows.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + count > maximumBytes)
                throw new EditorialException(503, "googleResponseTooLarge", "Google returned more data than this read allows.");
            await buffer.WriteAsync(chunk.AsMemory(0, count), ct);
        }
        try { return JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (JsonException)
        { throw new EditorialException(503, "googleResponseInvalid", "Google returned an invalid response."); }
    }
}
