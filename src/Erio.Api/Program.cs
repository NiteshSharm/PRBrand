using System.Text.Json.Serialization;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.DataProtection;
using Erio.Api.Auth;
using Erio.Api.Endpoints;
using Erio.Api.Infrastructure;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Ports;
using Erio.Providers;
using Erio.Composition;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using OpenTelemetry.Metrics;
using Microsoft.Data.SqlClient;

var configurationArgs = args.Where(a => a is not ("--export-openapi" or "--migrate" or "--seed-demo" or "--migrate-hosted")).ToArray();
var builder = WebApplication.CreateBuilder(configurationArgs);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddFilter("System.Net.Http.HttpClient.chief-google", LogLevel.None);
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
    builder.Services.AddOpenTelemetry().UseAzureMonitor()
        .WithMetrics(metrics => metrics.AddMeter("Erio.CaptureJobs"));
var migrateHosted = args.Contains("--migrate-hosted", StringComparer.Ordinal);
var hosted = builder.Configuration["ErioHosted"] == "true";
if (hosted && !migrateHosted)
{
    var networkText = builder.Configuration["Proxy:TrustedNetwork"];
    if (!System.Net.IPNetwork.TryParse(networkText, out var proxyNetwork))
        throw new InvalidOperationException("Hosted Proxy:TrustedNetwork must be a trusted CIDR range.");
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Add(proxyNetwork);
        options.ForwardLimit = 1;
    });
    var blobUri = builder.Configuration["DataProtection:BlobUri"];
    var keyId = builder.Configuration["DataProtection:KeyVaultKeyId"];
    var appName = builder.Configuration["DataProtection:ApplicationName"];
    var clientId = builder.Configuration["Capture:ManagedIdentityClientId"];
    var unencryptedDevKeys = HostedDataProtectionPolicy.AllowUnencryptedKeys(builder.Configuration);
    if (!Uri.TryCreate(blobUri, UriKind.Absolute, out var blob) || blob.Scheme != Uri.UriSchemeHttps ||
        string.IsNullOrWhiteSpace(appName) || !Guid.TryParse(clientId, out _))
        throw new InvalidOperationException("Hosted Data Protection needs the private Blob URI, application name and API managed identity client ID.");
    var credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
    var dataProtection = builder.Services.AddDataProtection().SetApplicationName(appName)
        .PersistKeysToAzureBlobStorage(blob, credential);
    if (!unencryptedDevKeys)
    {
        if (!Uri.TryCreate(keyId, UriKind.Absolute, out var key) || key.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Hosted Data Protection needs a Key Vault key ID outside dev.");
        dataProtection.ProtectKeysWithAzureKeyVault(key, credential);
    }
}
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
    o.SerializerOptions.MaxDepth = 32;
});
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = 262144);
builder.Services.AddDbContext<EditorialDbContext>(o => o.UseSqlServer(
    builder.Configuration.GetConnectionString("Editorial") ?? "Server=unconfigured.invalid;Database=unconfigured;Integrated Security=true;Connect Timeout=1;Encrypt=true")
    .EnableSensitiveDataLogging(false).EnableDetailedErrors(false));
builder.Services.AddScoped<WorkspaceGate>();
builder.Services.AddScoped<EditorialService>();
builder.Services.AddScoped<ChiefService>();
builder.Services.AddScoped<ChiefSourceService>();
builder.Services.AddScoped<ChiefPlanningSelectionService>();
builder.Services.AddScoped<ChiefPassageService>();
builder.Services.AddScoped<ChiefWebsiteService>();
builder.Services.AddScoped<ChiefResearchService>();
builder.Services.AddScoped<ChiefDiscoveryService>();
builder.Services.AddScoped<ChiefScoutService>();
builder.Services.AddScoped<ChiefWatchService>();
builder.Services.AddScoped<ChiefConversationWebsiteService>();
builder.Services.AddScoped<ChiefGoogleService>();
builder.Services.AddHttpClient("chief-google")
    .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IChiefPlanner>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var local = CaptureComposition.IsLocal(sp.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>());
    var mode = (config["Chief:Provider"] ?? (local ? "deterministic" : "azurefoundry")).ToLowerInvariant();
    if (mode == "deterministic" && local) return new DeterministicChiefPlanner();
    if (mode != "azurefoundry") return new UnavailableChiefPlanner();
    var endpoint = config["Capture:Foundry:Endpoint"];
    var deployment = config["Capture:Foundry:Deployment"];
    if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(deployment))
        return new UnavailableChiefPlanner();
    try
    {
        return new AzureChiefPlanner(uri, deployment,
        ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]));
    }
    catch (ProviderFailureException) { return new UnavailableChiefPlanner(); }
});
builder.Services.AddScoped<OidcAccountService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IDraftGenerator, DeterministicDraftGenerator>();
builder.Services.AddCaptureProviders(builder.Configuration, builder.Environment);
builder.Services.AddProjectResearcher();
builder.Services.AddSingleton<ISelectedWebsiteReader, SelectedWebsiteReader>();
builder.Services.AddSingleton<IScoutPageReader>(sp =>
    CaptureComposition.IsLocal(sp.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>())
        ? new FixtureScoutPageReader() : new ScoutPageReader());
builder.Services.AddIntelligenceOperations(sp => CaptureComposition.IsLocal(sp.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>()), r => r.Mode == "deterministic" ? new Erio.Providers.FixtureFeedReader() : new Erio.Providers.CuratedFeedReader(r.CuratedHosts), new Erio.Providers.DeterministicSignalMatcher());
builder.Services.AddEditorialGeneration(builder.Configuration, builder.Environment);
builder.AddEditorialAuthentication();
builder.Services.AddOpenApi("v1", o =>
{
    o.AddSchemaTransformer((schema, context, _) =>
    {
        if (context.JsonTypeInfo.Type.IsEnum) schema.Type = JsonSchemaType.String;
        return Task.CompletedTask;
    });
    o.AddOperationTransformer((operation, context, _) =>
    {
        if (context.Description.HttpMethod is not ("GET" or "HEAD" or "OPTIONS"))
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "X-CSRF-TOKEN",
                In = ParameterLocation.Header,
                Required = true,
                Description = "Antiforgery request token from GET /api/session, paired with the same-origin cookie.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            });
        }
        return Task.CompletedTask;
    });
    o.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new() { Title = "Erio first-slice editorial API", Version = "v1" };
        document.Servers = [new() { Url = "http://localhost:5180" }];
        document.Components ??= new();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["cookieAuth"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = "erio.session"
        };
        var problem = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "status", "title", "detail", "code", "traceId" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["code"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String }
            }
        };
        foreach (var path in document.Paths)
            foreach (var operation in path.Value.Operations!.Values)
            {
                foreach (var code in new[] { "400", "401", "403", "404", "409", "500", "503" })
                    operation.Responses![code] = new OpenApiResponse
                    {
                        Description = "RFC ProblemDetails with code and traceId.",
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/problem+json"] = new() { Schema = problem }
                        }
                    };
                if (path.Key.StartsWith("/api/workspaces", StringComparison.Ordinal) ||
                    path.Key.StartsWith("/api/chief", StringComparison.Ordinal) || path.Key == "/api/today" ||
                    path.Key.StartsWith("/api/organizations", StringComparison.Ordinal) ||
                    path.Key == "/api/invitations/accept" || path.Key == "/api/auth/logout")
                    operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("cookieAuth", document)] = [] }];
            }
        return Task.CompletedTask;
    });
});

if (args.Contains("--export-openapi", StringComparer.Ordinal))
    builder.WebHost.UseServer(new OpenApiOnlyServer());
await using var app = builder.Build();
if (hosted) app.UseForwardedHeaders();
app.Use((http, next) => ApiProblems.HandleAsync(http, next, app.Logger));
app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";
    http.Response.Headers.XContentTypeOptions = "nosniff";
    await next(http);
});
app.UseAuthentication();
app.UseCaptureUploadGuard();
app.Use(async (http, next) =>
{
    if (http.Request.Path.StartsWithSegments("/api") &&
        http.Request.Method is not ("GET" or "HEAD" or "OPTIONS"))
    {
        if (http.User.Identity?.IsAuthenticated != true &&
            http.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null)
        {
            await ApiProblems.WriteAsync(http, 401, "unauthenticated", "Sign in before using this API.");
            return;
        }
        try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
        catch (AntiforgeryValidationException)
        {
            await ApiProblems.WriteAsync(http, 403, "invalidCsrf", "Refresh the session and send its antiforgery token in X-CSRF-TOKEN.");
            return;
        }
    }
    await next(http);
});
app.UseAuthorization();
var indexPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
if (File.Exists(indexPath))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallback("{*path:nonfile}", (HttpContext http) =>
        http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/health")
            ? (IResult)Results.NotFound()
            : Results.File(indexPath, "text/html"));
}

if (migrateHosted)
{
    var connection = builder.Configuration.GetConnectionString("Editorial");
    if (!hosted || !builder.Environment.IsProduction() ||
        !builder.Configuration.GetValue<bool>("Migration:Enabled") ||
        builder.Configuration.GetValue<bool>("LocalDemo:Enabled") ||
        !Guid.TryParse(builder.Configuration["Capture:ManagedIdentityClientId"], out var migrationClientId) ||
        string.IsNullOrWhiteSpace(connection))
        throw new InvalidOperationException("Hosted migrations require the explicit migration job, production settings and its managed identity.");
    var sqlConnection = new SqlConnectionStringBuilder(connection);
    if (sqlConnection.Authentication != SqlAuthenticationMethod.ActiveDirectoryManagedIdentity ||
        !sqlConnection.Encrypt || sqlConnection.TrustServerCertificate ||
        !string.Equals(sqlConnection.UserID, migrationClientId.ToString("D"), StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Hosted migrations require an encrypted Azure SQL managed identity connection for the migration identity.");
    await using var migrationScope = app.Services.CreateAsyncScope();
    await migrationScope.ServiceProvider.GetRequiredService<EditorialDbContext>().Database.MigrateAsync();
    Console.WriteLine("Explicit hosted migrations completed.");
    return;
}
app.UseStatusCodePages(async c =>
{
    var status = c.HttpContext.Response.StatusCode;
    await ApiProblems.WriteAsync(c.HttpContext, status,
        status == 401 ? "unauthenticated" : status == 403 ? "permissionDenied" : "notFound",
        "The requested operation is unavailable.");
});
app.MapSession();
app.MapEditorial();
app.MapAccess();
app.MapChief();
app.MapChiefDictation();
app.MapChiefSources();
app.MapChiefGoogle();
app.MapInternalReference();
app.MapCapture();
app.MapIntelligence();
app.MapOperations();
app.MapGeneration();
app.MapCaptureHealth();
app.MapOpenApi().AllowAnonymous();

if (args.Contains("--export-openapi", StringComparer.Ordinal))
{
    // Resolving endpoint metadata and the provider does not start a listener, open
    // SQL, or discover OIDC. This path is suitable for offline contract generation.
    await app.StartAsync();
    var provider = app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
    var document = await provider.GetOpenApiDocumentAsync();
    var path = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "contracts", "openapi.json"));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await using var stream = File.Create(path);
    await using var writer = new StreamWriter(stream);
    var json = new OpenApiJsonWriter(writer);
    document.SerializeAsV3(json);
    await writer.FlushAsync();
    await app.StopAsync();
    Console.WriteLine($"OpenAPI exported: {path}");
    return;
}

if (args.Contains("--migrate", StringComparer.Ordinal) || args.Contains("--seed-demo", StringComparer.Ordinal))
{
    if (!args.Contains("--migrate", StringComparer.Ordinal) || !LocalDemoGate.AllowsCli(app.Environment, app.Configuration))
        throw new InvalidOperationException("Migration/demo CLI requires an explicit local Development build, configuration, loopback URLs, and project LocalDB connection. Use --migrate [--seed-demo].");
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<EditorialDbContext>();
    await db.Database.MigrateAsync();
    if (args.Contains("--seed-demo", StringComparer.Ordinal)) await DemoSeeder.SeedAsync(db);
    Console.WriteLine("Explicit local migrations completed" + (args.Contains("--seed-demo", StringComparer.Ordinal) ? "; synthetic fixtures seeded." : "."));
    return;
}

await app.RunAsync();

public partial class Program;
