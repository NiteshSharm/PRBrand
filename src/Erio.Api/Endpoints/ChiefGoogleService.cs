using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Erio.Api.Endpoints;

internal sealed partial class ChiefGoogleService(EditorialDbContext db, ChiefService chief,
    ChiefSourceService sources, ChiefPlanningSelectionService selections, IDataProtectionProvider protection,
    IHttpClientFactory clients, IConfiguration configuration, IHostEnvironment environment, TimeProvider clock)
{
    private const string DriveScope = "https://www.googleapis.com/auth/drive.readonly";
    private const string GmailScope = "https://www.googleapis.com/auth/gmail.readonly";
    private const string CalendarScope = "https://www.googleapis.com/auth/calendar.events.freebusy";
    private const string AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
    private DateTimeOffset Now => clock.GetUtcNow();
    private HttpClient Client => clients.CreateClient("chief-google");

    public async Task<ChiefGoogleConnectDto> StartAsync(EditorialActor actor, Guid conversationId,
        CancellationToken ct, string capability = "drive")
    {
        var scope = ScopeFor(capability);
        await chief.GetAsync(actor, conversationId, ct);
        var settings = Settings();
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        await db.ChiefGoogleAuthorizations.Where(x => x.AccountId == actor.AccountId && x.ExpiresAt <= Now)
            .ExecuteDeleteAsync(ct);
        if (await db.ChiefGoogleAuthorizations.CountAsync(x => x.AccountId == actor.AccountId &&
            x.ConsumedAt == null, ct) >= 5)
            throw EditorialException.Conflict("googleConnectionLimit", "Finish or wait for an existing Google connection attempt.");
        db.ChiefGoogleAuthorizations.Add(new ChiefGoogleAuthorization
        {
            StateHash = Hash(state),
            AccountId = actor.AccountId,
            ConversationId = conversationId,
            Capability = capability,
            ProtectedCodeVerifier = Protector(actor.AccountId).Protect(verifier),
            ExpiresAt = Now.AddMinutes(10)
        });
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, conversationId, "chief.google.connect.started"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var url = AuthorizationEndpoint + "?response_type=code&access_type=offline&prompt=consent" +
            "&include_granted_scopes=false" +
            "&client_id=" + Uri.EscapeDataString(settings.ClientId) +
            "&redirect_uri=" + Uri.EscapeDataString(settings.RedirectUri) +
            "&scope=" + Uri.EscapeDataString(scope) +
            "&state=" + Uri.EscapeDataString(state) +
            "&code_challenge=" + Uri.EscapeDataString(challenge) +
            "&code_challenge_method=S256";
        return new(url);
    }

    public async Task<Guid> CompleteAsync(EditorialActor actor, string state, string code, CancellationToken ct)
    {
        var settings = Settings();
        if (state.Length is < 30 or > 200 || string.IsNullOrWhiteSpace(code) || code.Length > 4096)
            throw EditorialException.Invalid("The Google authorization response is invalid. Start the connection again.");
        ChiefGoogleAuthorization attempt;
        string verifier;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockAccountAsync(actor.AccountId, ct);
            var stateHash = Hash(state);
            attempt = await db.ChiefGoogleAuthorizations.FromSqlInterpolated(
                $"SELECT * FROM [ChiefGoogleAuthorizations] WITH (UPDLOCK,HOLDLOCK) WHERE [StateHash] = {stateHash} AND [AccountId] = {actor.AccountId}")
                .SingleOrDefaultAsync(ct) ?? throw EditorialException.Conflict("googleStateInvalid", "Start a new Google connection.");
            if (attempt.ConsumedAt is not null || attempt.ExpiresAt <= Now)
                throw EditorialException.Conflict("googleStateInvalid", "Start a new Google connection.");
            _ = await db.ChiefConversations.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == attempt.ConversationId && x.OwnerAccountId == actor.AccountId, ct)
                ?? throw EditorialException.Missing();
            verifier = Protector(actor.AccountId).Unprotect(attempt.ProtectedCodeVerifier);
            attempt.ConsumedAt = Now;
            attempt.ProtectedCodeVerifier = string.Empty;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        var token = await ExchangeAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret,
            ["redirect_uri"] = settings.RedirectUri,
            ["code_verifier"] = verifier
        }, ct);
        if (string.IsNullOrWhiteSpace(token.RefreshToken) || !HasOnlyScope(token.Scope, ScopeFor(attempt.Capability)))
            throw new EditorialException(503, "googleReconnectRequired",
                "Google did not grant durable access to the requested read-only capability. Start a new connection.");
        db.ChangeTracker.Clear();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockAccountAsync(actor.AccountId, ct);
            var currentAttempt = await db.ChiefGoogleAuthorizations.AsNoTracking().SingleOrDefaultAsync(x =>
                x.StateHash == attempt.StateHash && x.AccountId == actor.AccountId, ct);
            if (currentAttempt?.ConsumedAt is null || currentAttempt.ExpiresAt <= Now)
                throw EditorialException.Conflict("googleStateInvalid", "Start a new Google connection.");
            var tokenProtector = attempt.Capability == "drive" ? Protector(actor.AccountId) :
                CapabilityProtector(actor.AccountId, attempt.Capability);
            var encryptedAccess = tokenProtector.Protect(token.AccessToken);
            var encryptedRefresh = tokenProtector.Protect(token.RefreshToken);
            if (attempt.Capability == "drive")
            {
                var existing = await db.ChiefGoogleConnections.SingleOrDefaultAsync(x => x.AccountId == actor.AccountId, ct);
                if (existing is null)
                {
                    db.ChiefGoogleConnections.Add(new ChiefGoogleConnection
                    {
                        AccountId = actor.AccountId,
                        ProtectedAccessToken = encryptedAccess,
                        ProtectedRefreshToken = encryptedRefresh,
                        GrantedScopes = token.Scope!,
                        AccessExpiresAt = Now.AddSeconds(token.ExpiresIn),
                        ConnectedAt = Now
                    });
                }
                else
                {
                    existing.ProtectedAccessToken = encryptedAccess;
                    existing.ProtectedRefreshToken = encryptedRefresh;
                    existing.GrantedScopes = token.Scope!;
                    existing.AccessExpiresAt = Now.AddSeconds(token.ExpiresIn);
                    existing.ConnectedAt = Now;
                    existing.Version++;
                    db.ChiefGoogleDriveSelections.RemoveRange(await db.ChiefGoogleDriveSelections
                        .Where(x => x.AccountId == actor.AccountId).ToArrayAsync(ct));
                }
            }
            else
            {
                var existing = await db.ChiefGoogleCapabilityGrants.SingleOrDefaultAsync(x =>
                    x.AccountId == actor.AccountId && x.Capability == attempt.Capability, ct);
                if (existing is null)
                    db.ChiefGoogleCapabilityGrants.Add(new ChiefGoogleCapabilityGrant
                    {
                        AccountId = actor.AccountId,
                        Capability = attempt.Capability,
                        ProtectedAccessToken = encryptedAccess,
                        ProtectedRefreshToken = encryptedRefresh,
                        GrantedScope = token.Scope!,
                        AccessExpiresAt = Now.AddSeconds(token.ExpiresIn),
                        ConnectedAt = Now
                    });
                else
                {
                    existing.ProtectedAccessToken = encryptedAccess;
                    existing.ProtectedRefreshToken = encryptedRefresh;
                    existing.GrantedScope = token.Scope!;
                    existing.AccessExpiresAt = Now.AddSeconds(token.ExpiresIn);
                    existing.ConnectedAt = Now;
                    existing.Version++;
                }
            }
            db.ChiefAccountAudits.Add(Audit(actor.AccountId, attempt.ConversationId,
                "chief.google." + attempt.Capability + ".connected"));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return attempt.ConversationId;
    }

    public async Task<ChiefGoogleConnectionDto> ConnectionAsync(EditorialActor actor, CancellationToken ct)
    {
        await ActiveAccountAsync(actor.AccountId, ct);
        var connection = await db.ChiefGoogleConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AccountId == actor.AccountId, ct);
        return connection is null ? new(false, [], null) :
            new(true, connection.GrantedScopes.Split(' ', StringSplitOptions.RemoveEmptyEntries), connection.ConnectedAt);
    }

    public async Task<ChiefGoogleDisconnectDto> DisconnectAsync(EditorialActor actor, CancellationToken ct)
    {
        var refreshTokens = new List<string>();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockAccountAsync(actor.AccountId, ct);
            var attempts = await db.ChiefGoogleAuthorizations.Where(x => x.AccountId == actor.AccountId &&
                x.ExpiresAt > Now).ToArrayAsync(ct);
            foreach (var attempt in attempts)
            {
                attempt.ExpiresAt = Now;
                attempt.ProtectedCodeVerifier = string.Empty;
            }
            var connection = await db.ChiefGoogleConnections.SingleOrDefaultAsync(x => x.AccountId == actor.AccountId, ct);
            if (connection is not null)
            {
                try { refreshTokens.Add(Protector(actor.AccountId).Unprotect(connection.ProtectedRefreshToken)); }
                catch (CryptographicException) { /* Local deletion remains mandatory when a key is unavailable. */ }
                db.ChiefGoogleDriveSelections.RemoveRange(await db.ChiefGoogleDriveSelections
                    .Where(x => x.AccountId == actor.AccountId).ToArrayAsync(ct));
                db.ChiefGoogleConnections.Remove(connection);
            }
            var capabilityGrants = await db.ChiefGoogleCapabilityGrants.Where(x =>
                x.AccountId == actor.AccountId).ToArrayAsync(ct);
            foreach (var grant in capabilityGrants)
            {
                try { refreshTokens.Add(CapabilityProtector(actor.AccountId, grant.Capability).Unprotect(grant.ProtectedRefreshToken)); }
                catch (CryptographicException) { /* Local deletion remains mandatory when a key is unavailable. */ }
            }
            var calendarSelections = await db.ChiefAvailabilitySelections.Where(x =>
                x.OwnerAccountId == actor.AccountId && x.Kind == "calendar" && x.RevokedAt == null)
                .ToArrayAsync(ct);
            foreach (var conversationId in calendarSelections.Select(x => x.ConversationId).Distinct().Order())
            {
                var conversation = await db.ChiefConversations.FromSqlInterpolated(
                    $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
                    .SingleAsync(ct);
                conversation.Version++;
                conversation.UpdatedAt = Now;
                if (conversation.Status is "proposed" or "planning" or "committed")
                {
                    conversation.Status = conversation.Status == "committed" ? "sourceRevoked" : "plannerFailed";
                    conversation.Question = null;
                }
                var ids = calendarSelections.Where(x => x.ConversationId == conversationId)
                    .Select(x => x.Id).ToArray();
                await ChiefPlanningSelectionService.BlockDependentAvailabilityProjectsAsync(
                    db, actor, ids, Now, ct);
                await ChiefPlanningSelectionService.RedactAvailabilityOutputAsync(
                    db, conversationId, ids, ct);
            }
            foreach (var selection in calendarSelections) selection.RevokedAt = Now;
            var calendarChecks = await db.ChiefCalendarChecks.Where(x =>
                x.OwnerAccountId == actor.AccountId).ToArrayAsync(ct);
            foreach (var check in calendarChecks)
            {
                check.ExpiresAt = Now;
                check.BusyJson = "[]";
            }
            db.ChiefGoogleCapabilityGrants.RemoveRange(capabilityGrants);
            db.ChiefAccountAudits.Add(Audit(actor.AccountId, null, "chief.google.disconnected"));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (refreshTokens.Count == 0) return new(true, false);
        var revoked = true;
        foreach (var refresh in refreshTokens.Distinct(StringComparer.Ordinal))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, RevokeEndpoint)
                { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refresh }) };
                using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                revoked &= response.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { revoked = false; }
        }
        return new(true, revoked);
    }

    public async Task<ChiefGoogleDriveSelectionDto> SelectDriveFileAsync(EditorialActor actor,
        Guid conversationId, string fileId, CancellationToken ct)
    {
        ValidateFileId(fileId);
        await chief.GetAsync(actor, conversationId, ct);
        var access = await AccessTokenAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        if (!await db.ChiefGoogleConnections.AnyAsync(x => x.AccountId == actor.AccountId, ct))
            throw EditorialException.Conflict("googleDisconnected", "Connect Google Drive before selecting a file.");
        var metadata = await WithGoogleDeadlineAsync(token => MetadataAsync(fileId, access, token), ct);
        var selection = await db.ChiefGoogleDriveSelections.SingleOrDefaultAsync(x =>
            x.AccountId == actor.AccountId && x.ConversationId == conversationId && x.FileId == fileId, ct);
        if (selection is null)
        {
            if (await db.ChiefGoogleDriveSelections.CountAsync(x => x.AccountId == actor.AccountId &&
                x.ConversationId == conversationId, ct) >= 20)
                throw EditorialException.Conflict("googleSelectionLimit", "Select at most 20 Drive files per conversation.");
            selection = new ChiefGoogleDriveSelection
            {
                AccountId = actor.AccountId,
                ConversationId = conversationId,
                FileId = fileId,
                SelectedAt = Now
            };
            db.ChiefGoogleDriveSelections.Add(selection);
        }
        selection.Name = metadata.Name;
        selection.MediaType = metadata.MediaType;
        selection.CanDownload = metadata.CanDownload;
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, conversationId, "chief.google.drive.selected"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Selection(selection);
    }

    public async Task<ChiefGoogleDriveSelectionDto[]> DriveSelectionsAsync(EditorialActor actor,
        Guid conversationId, CancellationToken ct)
    {
        await chief.GetAsync(actor, conversationId, ct);
        if (!await db.ChiefGoogleConnections.AsNoTracking().AnyAsync(x => x.AccountId == actor.AccountId, ct))
            return [];
        var selected = await db.ChiefGoogleDriveSelections.AsNoTracking().Where(x =>
            x.AccountId == actor.AccountId && x.ConversationId == conversationId)
            .OrderBy(x => x.SelectedAt).Take(20).ToArrayAsync(ct);
        return selected.Select(Selection).ToArray();
    }

    public async Task RemoveDriveSelectionAsync(EditorialActor actor, Guid conversationId,
        string fileId, CancellationToken ct)
    {
        ValidateFileId(fileId);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        _ = await db.ChiefConversations.FromSqlInterpolated(
            $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
        var selected = await db.ChiefGoogleDriveSelections.SingleOrDefaultAsync(x =>
            x.AccountId == actor.AccountId && x.ConversationId == conversationId && x.FileId == fileId, ct)
            ?? throw EditorialException.Missing();
        db.ChiefGoogleDriveSelections.Remove(selected);
        db.ChiefAccountAudits.Add(Audit(actor.AccountId, conversationId, "chief.google.drive.unselected"));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<ChiefSourceDto> ImportDriveFileAsync(EditorialActor actor,
        Guid conversationId, string fileId, Guid key, CancellationToken ct)
    {
        if (key == Guid.Empty) throw EditorialException.Invalid("Idempotency-Key must be a nonempty UUID.");
        ValidateFileId(fileId);
        await chief.GetAsync(actor, conversationId, ct);
        var access = await AccessTokenAsync(actor, ct);
        string name;
        string mime;
        byte[] bytes;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            await LockAccountAsync(actor.AccountId, ct);
            _ = await db.ChiefConversations.FromSqlInterpolated(
                $"SELECT * FROM [ChiefConversations] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {conversationId} AND [OwnerAccountId] = {actor.AccountId}")
                .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
            if (!await db.ChiefGoogleConnections.AnyAsync(x => x.AccountId == actor.AccountId, ct))
                throw EditorialException.Conflict("googleDisconnected", "The Google connection was removed.");
            if (!await db.ChiefGoogleDriveSelections.AnyAsync(x =>
                x.AccountId == actor.AccountId && x.ConversationId == conversationId && x.FileId == fileId, ct))
                throw EditorialException.Missing();
            using var providerDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            providerDeadline.CancelAfter(TimeSpan.FromSeconds(10));
            DriveMetadata metadata;
            try { metadata = await MetadataAsync(fileId, access, providerDeadline.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new EditorialException(503, "googleUnavailable", "Google Drive did not complete the read-only request.");
            }
            if (!metadata.CanDownload)
                throw new EditorialException(422, "extractionUnavailable", "Google does not permit downloading this selected file.");
            Uri url;
            if (metadata.MediaType == "application/vnd.google-apps.document")
            {
                name = metadata.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                    ? metadata.Name : metadata.Name + ".txt";
                mime = "text/plain";
                url = new($"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}/export?mimeType=text%2Fplain");
            }
            else
            {
                name = metadata.Name;
                mime = metadata.MediaType;
                url = new($"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}?alt=media&supportsAllDrives=true");
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            try
            {
                using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, providerDeadline.Token);
                RequireGoogleSuccess(response);
                bytes = await ReadBoundedAsync(response.Content, ChiefDocumentExtractor.MaximumBytes, providerDeadline.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new EditorialException(503, "googleUnavailable", "Google Drive did not complete the read-only request.");
            }
            await tx.CommitAsync(ct);
        }
        return await sources.ImportAsync(actor, conversationId, key, name, mime,
            bytes, ct, origin: "googleDrive", providerResourceId: fileId);
    }

    private async Task<string> AccessTokenAsync(EditorialActor actor, CancellationToken ct)
    {
        var settings = Settings();
        await ActiveAccountAsync(actor.AccountId, ct);
        var connection = await db.ChiefGoogleConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AccountId == actor.AccountId, ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "Connect Google Drive before using it.");
        if (!HasOnlyDriveScope(connection.GrantedScopes))
            throw EditorialException.Conflict("googleReconnectRequired", "Reconnect Google Drive with read-only access.");
        if (connection.AccessExpiresAt > Now.AddMinutes(1))
            return Protector(actor.AccountId).Unprotect(connection.ProtectedAccessToken);
        var refresh = Protector(actor.AccountId).Unprotect(connection.ProtectedRefreshToken);
        var token = await ExchangeAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret
        }, ct);
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAccountAsync(actor.AccountId, ct);
        var current = await db.ChiefGoogleConnections.SingleOrDefaultAsync(x => x.AccountId == actor.AccountId, ct)
            ?? throw EditorialException.Conflict("googleDisconnected", "The Google connection was removed.");
        if (current.Version != connection.Version)
        {
            await tx.CommitAsync(ct);
            return Protector(actor.AccountId).Unprotect(current.ProtectedAccessToken);
        }
        current.ProtectedAccessToken = Protector(actor.AccountId).Protect(token.AccessToken);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken))
            current.ProtectedRefreshToken = Protector(actor.AccountId).Protect(token.RefreshToken);
        current.AccessExpiresAt = Now.AddSeconds(token.ExpiresIn);
        current.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return token.AccessToken;
    }

    private sealed record DriveMetadata(string Name, string MediaType, bool CanDownload);

    private static async Task<T> WithGoogleDeadlineAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await operation(deadline.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new EditorialException(503, "googleUnavailable", "Google Drive did not complete the read-only request.");
        }
    }

    private async Task<DriveMetadata> MetadataAsync(string fileId, string access, CancellationToken ct)
    {
        var url = $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}" +
            "?fields=id,name,mimeType,capabilities(canDownload),trashed&supportsAllDrives=true";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        RequireGoogleSuccess(response);
        var body = await ReadBoundedAsync(response.Content, 8 * 1024, ct);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.GetProperty("id").GetString() != fileId ||
                root.TryGetProperty("trashed", out var trashed) && trashed.GetBoolean())
                throw EditorialException.Missing();
            var name = root.GetProperty("name").GetString();
            var mime = root.GetProperty("mimeType").GetString();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 195 || name.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(mime) || mime.Length > 120)
                throw new JsonException();
            var canDownload = root.TryGetProperty("capabilities", out var capabilities) &&
                capabilities.TryGetProperty("canDownload", out var allowed) && allowed.GetBoolean();
            return new(name, mime, canDownload);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new EditorialException(503, "googleMetadataInvalid", "Google returned invalid file metadata.");
        }
    }

    private static ChiefGoogleDriveSelectionDto Selection(ChiefGoogleDriveSelection item) =>
        new(item.FileId, item.Name, item.MediaType, item.CanDownload, item.SelectedAt);

    private static void ValidateFileId(string fileId)
    {
        if (fileId.Length is < 3 or > 200 || fileId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw EditorialException.Invalid("Choose a valid Google Drive file ID, not a URL.");
    }

    private static void RequireGoogleSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            throw EditorialException.Missing();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw EditorialException.Conflict("googleReconnectRequired", "Reconnect Google Drive before importing this file.");
        throw new EditorialException(503, "googleUnavailable", "Google Drive did not complete the read-only request.");
    }

    private async Task ActiveAccountAsync(Guid accountId, CancellationToken ct)
    {
        if (!await db.Accounts.AsNoTracking().AnyAsync(x => x.Id == accountId && x.Active, ct))
            throw EditorialException.Missing();
    }

    private async Task LockAccountAsync(Guid accountId, CancellationToken ct)
    {
        _ = await db.Accounts.FromSqlInterpolated(
            $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {accountId} AND [Active] = 1")
            .SingleOrDefaultAsync(ct) ?? throw EditorialException.Missing();
    }

    private IDataProtector Protector(Guid accountId) =>
        protection.CreateProtector("Erio.Chief.Google.v1", accountId.ToString("D"));

    private (string ClientId, string ClientSecret, string RedirectUri) Settings()
    {
        var id = configuration["Google:ClientId"];
        var secret = configuration["Google:ClientSecret"];
        var redirect = configuration["Google:RedirectUri"];
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ||
            !Uri.TryCreate(redirect, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath != "/api/chief/google/callback" ||
            (uri.Scheme != Uri.UriSchemeHttps &&
             !(environment.IsDevelopment() && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new EditorialException(503, "googleNotConfigured", "Google Drive connection is not configured for this environment.");
        return (id, secret, redirect!);
    }

    private ChiefAccountAudit Audit(Guid accountId, Guid? conversationId, string action) =>
        new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ConversationId = conversationId,
            Action = action,
            At = Now
        };
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string ScopeFor(string capability) => capability switch
    {
        "drive" => DriveScope,
        "gmail" => GmailScope,
        "calendar" => CalendarScope,
        _ => throw EditorialException.Invalid("Choose drive, gmail or calendar capability.")
    };

    private static bool HasOnlyScope(string? scopes, string expected)
    {
        var values = scopes?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return values is { Length: 1 } && values[0] == expected;
    }

    private static bool HasOnlyDriveScope(string? scopes) => HasOnlyScope(scopes, DriveScope);

    private sealed record GoogleToken(string AccessToken, string? RefreshToken, string? Scope, int ExpiresIn);

    private async Task<GoogleToken> ExchangeAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        { Content = new FormUrlEncodedContent(form) };
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new EditorialException(503, "googleAuthorizationFailed", "Google authorization failed. Start a new connection.");
        var body = await ReadBoundedAsync(response.Content, 16 * 1024, ct);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var access = root.GetProperty("access_token").GetString();
            var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
            var scope = root.TryGetProperty("scope", out var s) ? s.GetString() : null;
            var expires = root.GetProperty("expires_in").GetInt32();
            if (string.IsNullOrWhiteSpace(access) || expires is < 30 or > 86400)
                throw new JsonException();
            return new(access, refresh, scope, expires);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new EditorialException(503, "googleAuthorizationFailed", "Google returned an invalid authorization response.");
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int maximum, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > 0 && content.Headers.ContentLength > maximum)
            throw new EditorialException(422, "googleFileTooLarge", "The selected Google file exceeds the 2 MiB import limit.");
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maximum)
                throw new EditorialException(422, "googleFileTooLarge", "The selected Google file exceeds the import limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
        return buffer.ToArray();
    }
}
