using Erio.Application.Intelligence;
using Erio.Application.Jobs;
using Erio.Application.Operations;
using Erio.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erio.Application;

public static class IntelligenceRegistration
{
    // Adapter construction stays in the API/Worker composition roots. Resolve
    // configuration lazily, after host/test configuration has been finalized.
    public static IServiceCollection AddIntelligenceOperations(
        this IServiceCollection services, Func<IServiceProvider, bool> isLocal,
        Func<IntelligenceRuntime, ICuratedFeedReader> reader, ISignalMatcher matcher)
    {
        services.AddSingleton(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            return IntelligenceRuntime.Select(config["Intelligence:SourceMode"],
                config.GetSection("Intelligence:CuratedHosts").GetChildren().Select(x => x.Value).OfType<string>(), isLocal(sp));
        });
        services.AddSingleton<ICuratedFeedReader>(sp =>
        {
            var runtime = sp.GetRequiredService<IntelligenceRuntime>();
            return runtime.Configured ? reader(runtime) : new UnavailableFeedReader();
        });
        services.AddSingleton(matcher);
        services.AddScoped<SourceService>();
        services.AddScoped<OpportunityService>();
        services.AddScoped<OperationsService>();
        services.AddScoped<FeedScheduler>();
        services.AddScoped<IJobHandler, FeedIngestionJobHandler>();
        return services;
    }
}
