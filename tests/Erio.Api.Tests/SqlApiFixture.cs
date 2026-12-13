using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: WebApplicationFactoryContentRoot("Erio.Api, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", "../../../../../src/Erio.Api", "Erio.Api.csproj", "0")]

namespace Erio.Api.Tests;

public sealed class SqlApiFixture : IAsyncDisposable
{
    public const string Scope = "/api/workspaces/20000000-0000-0000-0000-000000000001/executives/30000000-0000-0000-0000-000000000001";
    public string ConnectionString { get; }
    public GateBarrier Barrier { get; } = new();
    public TestTimeProvider Clock { get; } = new();
    public CaptureTestOptions Capture { get; }
    public SqlApiFactory Factory { get; private set; }

    private SqlApiFixture(Action<CaptureTestOptions>? configureCapture)
    {
        ConnectionString = TestConnection(Environment.GetEnvironmentVariable("ERIO_TEST_SQL_CONNECTION"));
        Capture = new();
        configureCapture?.Invoke(Capture);
        Factory = new(ConnectionString, Barrier, Clock, Capture);
    }

    internal static string TestConnection(string? configured)
    {
        SqlConnectionStringBuilder connection;
        try { connection = new(string.IsNullOrWhiteSpace(configured) ? DesignTimeDbContextFactory.DevelopmentConnection : configured); }
        catch (ArgumentException) { throw new InvalidOperationException("ERIO_TEST_SQL_CONNECTION is not a valid test SQL connection."); }
        const string prefix = "(localdb)\\ERIOS-";
        var source = connection.DataSource;
        if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || source.Length == prefix.Length ||
            source[prefix.Length..].Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ||
            !connection.IntegratedSecurity || connection.UserID.Length != 0 || connection.Password.Length != 0 ||
            connection.AttachDBFilename.Length != 0 || connection.FailoverPartner.Length != 0)
            throw new InvalidOperationException("Tests require integrated authentication to a project-owned (localdb)\\ERIOS-* instance.");
        // Never connect to the configured catalog, even when a caller names a
        // demo/real database. CI may choose ERIOS-CI-<runid>-<attempt>.
        connection.InitialCatalog = "Erio_Test_" + Guid.NewGuid().ToString("N");
        connection.Pooling = false;
        return connection.ConnectionString;
    }

    public static async Task<SqlApiFixture> CreateAsync(bool seedDemo = true, Action<CaptureTestOptions>? configureCapture = null)
    {
        var fixture = new SqlApiFixture(configureCapture);
        try
        {
            await fixture.CreateTestDatabaseAsync();
            await using var db = fixture.Db();
            await db.Database.MigrateAsync();
            if (seedDemo) await DemoSeeder.SeedAsync(db);
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    public EditorialDbContext Db() => new(new DbContextOptionsBuilder<EditorialDbContext>().UseSqlServer(ConnectionString).Options);

    private static bool IsTestCatalog(string catalog) =>
        catalog.StartsWith("Erio_Test_", StringComparison.Ordinal) &&
        Guid.TryParseExact(catalog["Erio_Test_".Length..], "N", out _);

    private async Task CreateTestDatabaseAsync()
    {
        var sql = new SqlConnectionStringBuilder(ConnectionString);
        var catalog = sql.InitialCatalog;
        if (!IsTestCatalog(catalog)) throw new InvalidOperationException("Refusing to create a non-test database.");
        sql.InitialCatalog = "master";
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // The identifier is a locally generated GUID, never configuration/input.
        // Explicit CI collation makes exact OIDC-binding tests meaningful on SQL.
        // Windows CI LocalDB can take longer than SqlCommand's 30-second default
        // to create a database. Keep setup bounded without failing a valid test.
        command.CommandTimeout = 120;
        command.CommandText = $"CREATE DATABASE [{catalog}] COLLATE Latin1_General_100_CI_AS;";
        await command.ExecuteNonQueryAsync();
    }

    public ApiClient Anonymous()
    {
        Factory.StartServer();
        var address = Factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(address),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        return new(client);
    }

    public async Task<ApiClient> LoginAsync(Guid persona)
    {
        var client = Anonymous();
        await client.RefreshAsync();
        var session = await client.GetAsync<SessionDto>("/api/session");
        Assert.True(session.DemoEnabled, "Real loopback Kestrel demo gate must pass for these local synthetic tests.");
        await client.PostAsync<AccountDto>("/api/auth/demo", new DemoLoginRequest(persona));
        await client.RefreshAsync();
        return client;
    }

    // Test-only simulation of an ALREADY VALIDATED token followed by an encrypted
    // application cookie. No fake production auth endpoint or identity header.
    // These checks do not verify a live external OIDC provider.
    public async Task<ApiClient> LoginOidcAsync(
        string subject, string email, string? emailVerified = "true",
        string issuer = "https://identity.example.invalid", IEnumerable<Claim>? extraClaims = null)
    {
        var client = Anonymous();
        var claims = new List<Claim> { new("sub", subject), new("name", "Synthetic OIDC account"), new("email", email) };
        if (emailVerified is not null) claims.Add(new("email_verified", emailVerified));
        if (extraClaims is not null) claims.AddRange(extraClaims);
        var identity = OidcIdentityMapper.FromValidatedPrincipal(new(new ClaimsIdentity(claims, "validated-test-token")), issuer);
        await using var scope = Factory.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<OidcAccountService>().OnboardAsync(identity);
        var options = Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSetup.Cookie);
        var ticket = new AuthenticationTicket(AuthenticationSetup.Principal(account), new AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1)
        }, AuthenticationSetup.Cookie);
        client.Http.DefaultRequestHeaders.Add("Cookie", "erio.session=" + options.TicketDataFormat.Protect(ticket));
        await client.RefreshAsync();
        return client;
    }

    public async Task RestartAsync()
    {
        await Factory.DisposeAsync();
        Factory = new(ConnectionString, Barrier, Clock, Capture);
    }

    public async Task WaitForSqlLockBlockAsync(int holder, int waiter)
    {
        await using var observer = new SqlConnection(ConnectionString);
        await observer.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            await using var command = observer.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @waiter AND blocking_session_id = @holder AND wait_type LIKE 'LCK%';";
            command.Parameters.AddWithValue("@waiter", waiter);
            command.Parameters.AddWithValue("@holder", holder);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 1) return;
            await Task.Yield();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Barrier.Release();
        await Factory.DisposeAsync();
        await using var db = Db();
        if (!IsTestCatalog(new SqlConnectionStringBuilder(ConnectionString).InitialCatalog))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        if (Directory.Exists(Capture.AudioRoot)) Directory.Delete(Capture.AudioRoot, recursive: true);
    }
}

public sealed class SqlApiFactory : WebApplicationFactory<Program>
{
    private readonly string connection;
    private readonly GateBarrier barrier;
    private readonly TestTimeProvider clock;
    private readonly CaptureTestOptions capture;

    public SqlApiFactory(string connection, GateBarrier barrier, TestTimeProvider clock, CaptureTestOptions capture)
    {
        this.connection = connection;
        this.barrier = barrier;
        this.clock = clock;
        this.capture = capture;
        UseKestrel(0);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(capture.EnvironmentName);
        builder.ConfigureAppConfiguration((_, c) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Editorial"] = connection,
                ["LocalDemo:Enabled"] = "true",
                ["Capture:InterviewProvider"] = "deterministic",
                ["Capture:SpeechProvider"] = "deterministic",
                ["Capture:AudioStore"] = "local",
                ["Capture:Audio:LocalRoot"] = capture.AudioRoot,
                ["Capture:WorkQueue"] = "sql"
            };
            foreach (var setting in capture.Configuration) settings[setting.Key] = setting.Value;
            c.AddInMemoryCollection(settings);
        });
        builder.ConfigureLogging(l => l.ClearProviders());
        builder.ConfigureTestServices(services =>
        {
            services.AddDbContext<EditorialDbContext>(o => o.AddInterceptors(barrier));
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new CaptureBodyProbeFilter(capture.BodyProbe));
            if (capture.Speech is { } speech)
            {
                services.RemoveAll<ISpeechTranscriber>();
                services.AddSingleton(speech);
            }
            if (capture.Interview is { } interview)
            {
                services.RemoveAll<IInterviewAssistant>();
                services.AddSingleton(interview);
            }
            if (capture.ChiefPlanner is { } chiefPlanner)
            {
                services.RemoveAll<IChiefPlanner>();
                services.AddSingleton(chiefPlanner);
            }
            if (capture.FeedReader is { } feedReader)
            {
                services.RemoveAll<ICuratedFeedReader>();
                services.AddSingleton(feedReader);
            }
            if (capture.SelectedWebsiteReader is { } selectedWebsiteReader)
            {
                services.RemoveAll<ISelectedWebsiteReader>();
                services.AddSingleton(selectedWebsiteReader);
            }
            if (capture.GoogleHandler is { } googleHandler)
                services.AddHttpClient("chief-google").ConfigurePrimaryHttpMessageHandler(() => googleHandler);
            // Invitation-expiry time travel must not expire authentication.
            services.PostConfigure<CookieAuthenticationOptions>(AuthenticationSetup.Cookie,
                o => o.TimeProvider = TimeProvider.System);
        });
    }
}

public sealed class TestTimeProvider : TimeProvider
{
    private long offsetTicks;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref offsetTicks));
    public void Advance(TimeSpan by) => Interlocked.Add(ref offsetTicks, by.Ticks);
}

public sealed class ApiClient(HttpClient http) : IDisposable
{
    public static JsonSerializerOptions Json { get; } = Options();
    public string Csrf { get; private set; } = "";
    public HttpClient Http => http;

    private static JsonSerializerOptions Options()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false));
        return options;
    }

    public async Task RefreshAsync() => Csrf = (await GetAsync<SessionDto>("/api/session")).CsrfToken;
    public async Task<T> GetAsync<T>(string path) => await ReadAsync<T>(await http.GetAsync(path));
    public async Task<T> PostAsync<T>(string path, object body, Guid? key = null) =>
        await ReadAsync<T>(await SendAsync(HttpMethod.Post, path, body, key));
    public async Task<T> PutAsync<T>(string path, object body) => await ReadAsync<T>(await SendAsync(HttpMethod.Put, path, body));

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, Guid? key = null, string? csrf = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (method != HttpMethod.Get) request.Headers.Add("X-CSRF-TOKEN", csrf ?? Csrf);
        if (key is { } id) request.Headers.Add("Idempotency-Key", id.ToString("D"));
        return http.SendAsync(request);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
                var code = problem.TryGetProperty("code", out var c) ? c.GetString() : "missingCode";
                Assert.True(response.IsSuccessStatusCode, $"Expected success; got {(int)response.StatusCode} ({code}). Sensitive response body omitted.");
            }
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "");
            var value = await response.Content.ReadFromJsonAsync<ApiResponse<T>>(Json);
            return Assert.IsType<ApiResponse<T>>(value).Data;
        }
    }

    public static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
            Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
            Assert.False(string.IsNullOrEmpty(problem.GetProperty("title").GetString()));
            Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
            Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
            if (code is not null) Assert.Equal(code, problem.GetProperty("code").GetString());
        }
    }
    public void Dispose() => http.Dispose();
}

// Two actual application SQL connections contend on the workspace row. The first
// holds its acquired gate; the second executes SQL and blocks. Tests observe the
// SQL blocking relation before releasing the first operation. No timing sleeps.
public sealed class GateBarrier : DbCommandInterceptor
{
    private int armed;
    private int arrivals;
    private Guid firstCommand;
    private int idempotencyArmed;
    private int idempotencyArrivals;
    private Guid firstIdempotencyCommand;
    private TaskCompletionSource<int> firstHeld = NewSignal();
    private TaskCompletionSource<int> secondExecuting = NewSignal();
    private TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<int> firstIdempotencyHeld = NewSignal();
    private TaskCompletionSource<int> secondIdempotencyExecuting = NewSignal();
    private TaskCompletionSource idempotencyReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<int> FirstHeld => firstHeld.Task;
    public Task<int> SecondExecuting => secondExecuting.Task;
    public Task<int> FirstIdempotencyHeld => firstIdempotencyHeld.Task;
    public Task<int> SecondIdempotencyExecuting => secondIdempotencyExecuting.Task;

    private static TaskCompletionSource<int> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Arm()
    {
        arrivals = 0;
        firstCommand = Guid.Empty;
        firstHeld = NewSignal();
        secondExecuting = NewSignal();
        released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref idempotencyArmed, 0);
        Volatile.Write(ref armed, 1);
    }

    public void ArmIdempotencyLock()
    {
        idempotencyArrivals = 0;
        firstIdempotencyCommand = Guid.Empty;
        firstIdempotencyHeld = NewSignal();
        secondIdempotencyExecuting = NewSignal();
        idempotencyReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref armed, 0);
        Volatile.Write(ref idempotencyArmed, 1);
    }
    public void Release()
    {
        released.TrySetResult();
        idempotencyReleased.TrySetResult();
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref armed) == 1 && command.CommandText.Contains("UPDLOCK,HOLDLOCK", StringComparison.Ordinal))
        {
            var arrival = Interlocked.Increment(ref arrivals);
            if (arrival == 1) firstCommand = eventData.CommandId;
            if (arrival == 2) secondExecuting.TrySetResult(((SqlConnection)command.Connection!).ServerProcessId);
        }
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref idempotencyArmed) == 1 &&
            command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal))
        {
            var arrival = Interlocked.Increment(ref idempotencyArrivals);
            if (arrival == 1) firstIdempotencyCommand = eventData.CommandId;
            if (arrival == 2)
                secondIdempotencyExecuting.TrySetResult(((SqlConnection)command.Connection!).ServerProcessId);
        }
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref idempotencyArmed) == 1 &&
            eventData.CommandId == firstIdempotencyCommand)
        {
            firstIdempotencyHeld.TrySetResult(((SqlConnection)command.Connection!).ServerProcessId);
            await idempotencyReleased.Task.WaitAsync(cancellationToken);
        }
        return result;
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref armed) == 1 && eventData.CommandId == firstCommand)
        {
            firstHeld.TrySetResult(((SqlConnection)command.Connection!).ServerProcessId);
            await released.Task.WaitAsync(cancellationToken);
        }
        return result;
    }
}
