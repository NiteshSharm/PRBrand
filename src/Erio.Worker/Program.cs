using Erio.Application;
using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Application.Intelligence;
using Erio.Application.Generation;
using Erio.Application.Persistence;
using Erio.Composition;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var once = args.Contains("--once", StringComparer.Ordinal);
var health = args.Contains("--health", StringComparer.Ordinal);
var builder = Host.CreateApplicationBuilder(args.Where(a => a is not ("--once" or "--health")).ToArray());
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<EditorialDbContext>(o => o.UseSqlServer(
    builder.Configuration.GetConnectionString("Editorial") ??
        (CaptureComposition.IsLocal(builder.Environment) ? DesignTimeDbContextFactory.DevelopmentConnection :
            "Server=unconfigured.invalid;Database=unconfigured;Integrated Security=true;Connect Timeout=1;Encrypt=true"),
    sql => sql.CommandTimeout(15)).EnableSensitiveDataLogging(false).EnableDetailedErrors(false));
builder.Services.AddScoped<WorkspaceGate>();
builder.Services.AddScoped<ChiefResearchService>();
builder.Services.AddScoped<ChiefDiscoveryService>();
builder.Services.AddScoped<ChiefScoutService>();
builder.Services.AddScoped<ChiefWatchService>();
builder.Services.AddScoped<EditorialService>();
builder.Services.AddSingleton<IDraftGenerator, DeterministicDraftGenerator>();
builder.Services.AddCaptureProviders(builder.Configuration, builder.Environment);
builder.Services.AddProjectResearcher();
builder.Services.AddSingleton<IScoutPageReader>(sp =>
    CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>())
        ? new FixtureScoutPageReader() : new ScoutPageReader());
builder.Services.AddIntelligenceOperations(sp => CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>()), r => r.Mode == "deterministic" ? new Erio.Providers.FixtureFeedReader() : new Erio.Providers.CuratedFeedReader(r.CuratedHosts), new Erio.Providers.DeterministicSignalMatcher());
builder.Services.AddEditorialGeneration(builder.Configuration, builder.Environment);
using var host = builder.Build();
var runtime = host.Services.GetRequiredService<CaptureRuntime>();
var intelligence = host.Services.GetRequiredService<IntelligenceRuntime>();
var generation = host.Services.GetRequiredService<GenerationRuntime>();
var research = host.Services.GetRequiredService<IProjectResearcher>() is AzureFoundryProjectResearcher or DeterministicProjectResearcher;
var configured = runtime.Queue.Configured && (research || intelligence.Configured || generation.Configured || (runtime.Speech.Configured && runtime.Audio.Configured));
if (!configured)
{
    Console.Error.WriteLine("Worker not configured: select a queue and at least one configured job provider (research, generation, curated feeds, or speech with private audio). No hosted synthetic fallback is available.");
    return 2;
}
if (health)
{
    try
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EditorialDbContext>();
        _ = await db.BackgroundJobs.AsNoTracking().Select(x => x.Id).Take(1).ToArrayAsync(timeout.Token);
        Console.WriteLine($"Worker ready: queue configuration and SQL ledger available; research={(research ? "ready" : "notConfigured")}, feeds={(intelligence.Configured ? "ready" : "notConfigured")}, generation={(generation.Configured ? "ready" : "notConfigured")}, speech={(runtime.Speech.Configured && runtime.Audio.Configured ? "ready" : "notConfigured")}. Provider connectivity/identity is not exercised.");
        return 0;
    }
    catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
    {
        Console.Error.WriteLine("Worker not ready: SQL ledger unavailable or migrations have not been explicitly applied.");
        return 3;
    }
}
var batch = Math.Clamp(builder.Configuration.GetValue("Worker:BatchSize", 20), 1, 100);
var lastGoogleCleanup = DateTimeOffset.MinValue;
await host.StartAsync();
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var stopping = lifetime.ApplicationStopping;
try
{
    do
    {
        var processed = 0;
        await using (var schedulerScope = host.Services.CreateAsyncScope())
        {
            await schedulerScope.ServiceProvider.GetRequiredService<FeedScheduler>().ScheduleDueAsync(stopping);
            var now = TimeProvider.System.GetUtcNow();
            if (now - lastGoogleCleanup >= TimeSpan.FromHours(1))
            {
                var db = schedulerScope.ServiceProvider.GetRequiredService<EditorialDbContext>();
                await db.ChiefGoogleAuthorizations.Where(x => x.ExpiresAt <= now).ExecuteDeleteAsync(stopping);
                await db.ChiefCalendarChecks.Where(x => x.ExpiresAt <= now && x.BusyJson != "[]")
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.BusyJson, "[]"), stopping);
                await db.ChiefProjectWebsites.Where(x => x.Status == "fetching" &&
                    x.RequestedAt <= now.AddMinutes(-2))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.Status, "failed")
                        .SetProperty(x => x.ErrorCode, "websiteFetchInterrupted")
                        .SetProperty(x => x.Version, x => x.Version + 1), stopping);
                await db.ChiefConversationWebsites.Where(x => x.Status == "fetching" &&
                    x.RequestedAt <= now.AddMinutes(-2))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.Status, "failed")
                        .SetProperty(x => x.ErrorCode, "websiteFetchInterrupted")
                        .SetProperty(x => x.Version, x => x.Version + 1), stopping);
                lastGoogleCleanup = now;
            }
        }
        for (var i = 0; i < batch && !stopping.IsCancellationRequested; i++)
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CaptureErasure>().PurgePendingAsync(stopping);
            await scope.ServiceProvider.GetRequiredService<JobNotifications>().DispatchPendingAsync(stopping);
            var processor = scope.ServiceProvider.GetRequiredService<JobProcessor>();
            var queue = scope.ServiceProvider.GetRequiredService<JobQueue>().Transport;
            WorkQueueLease? message = null;
            if (queue is not null)
            {
                try { message = await queue.ReceiveAsync(stopping); }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
                {
                    Console.Error.WriteLine("Queue wakeup unavailable; authoritative SQL polling continues.");
                    CaptureTelemetry.Provider("queueReceive", "failedSqlPollingAvailable");
                }
            }
            var found = false;
            if (message is not null)
            {
                if (message.ErrorCode is not null || message.Notification is null)
                    await queue!.PoisonAsync(message, "invalidNotification", stopping);
                else
                {
                    found = await processor.ProcessOneAsync(message.Notification, stopping);
                    await queue!.CompleteAsync(message, stopping);
                }
            }
            if (!found) found = await processor.ProcessOneAsync(ct: stopping);
            if (!found) found = await scope.ServiceProvider.GetRequiredService<ChiefResearchService>()
                .ProcessOneAsync(stopping);
            if (!found) found = await scope.ServiceProvider.GetRequiredService<ChiefDiscoveryService>()
                .ProcessOneAsync(stopping);
            if (!found) found = await scope.ServiceProvider.GetRequiredService<ChiefScoutService>()
                .ProcessOneAsync(stopping);
            if (!found) found = await scope.ServiceProvider.GetRequiredService<ChiefWatchService>()
                .ProcessOneAsync(stopping);
            if (!found && message is null) break;
            if (found) processed++;
        }
        if (once) Console.WriteLine($"Worker finite batch complete: {processed} job(s) processed.");
        else await Task.Delay(TimeSpan.FromSeconds(2), stopping);
    } while (!once && !stopping.IsCancellationRequested);
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
{
    Console.Error.WriteLine($"Worker stopped with recoverable operational failure ({e.GetType().Name}); no request/provider content logged.");
    return 4;
}
finally { await host.StopAsync(CancellationToken.None); }
return 0;

namespace Erio.Worker
{
    public sealed class WorkerAssemblyMarker;
}
