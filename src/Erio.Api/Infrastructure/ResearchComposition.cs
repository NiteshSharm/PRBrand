using Erio.Ports;
using Erio.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Erio.Composition;

public static class ResearchComposition
{
    public static IServiceCollection AddProjectResearcher(this IServiceCollection services)
    {
        services.AddSingleton<IProjectResearcher>(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var local = CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>()) &&
                !string.Equals(config["ErioHosted"], "true", StringComparison.OrdinalIgnoreCase);
            var mode = (config["Research:Provider"] ?? (local ? "deterministic" : "azurefoundry")).ToLowerInvariant();
            if (mode == "deterministic" && local) return new DeterministicProjectResearcher();
            if (mode != "azurefoundry" ||
                !Uri.TryCreate(config["Capture:Foundry:Endpoint"], UriKind.Absolute, out var endpoint) ||
                string.IsNullOrWhiteSpace(config["Capture:Foundry:Deployment"]))
                return new UnavailableResearcher();
            try
            {
                return new AzureFoundryProjectResearcher(endpoint, config["Capture:Foundry:Deployment"]!,
                    ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]));
            }
            catch (ProviderFailureException) { return new UnavailableResearcher(); }
        });
        return services;
    }

    private sealed class UnavailableResearcher : IProjectResearcher
    {
        public Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("researchNotConfigured");
    }
}
