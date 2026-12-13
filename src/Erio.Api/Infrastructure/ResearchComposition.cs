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
        services.AddSingleton<IPublicFundingPdfReader>(sp =>
            CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>()) &&
                !string.Equals(sp.GetRequiredService<IConfiguration>()["ErioHosted"], "true", StringComparison.OrdinalIgnoreCase)
                ? new UnavailableFundingPdfReader()
                : new PublicFundingPdfReader());
        services.AddSingleton<IPublicDiscovery>(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var local = CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>()) &&
                !string.Equals(config["ErioHosted"], "true", StringComparison.OrdinalIgnoreCase);
            var mode = (config["Discovery:Provider"] ?? (local ? "deterministic" : "azurefoundry")).ToLowerInvariant();
            if (mode == "deterministic" && local) return new DeterministicPublicDiscovery();
            if (mode != "azurefoundry" ||
                !Uri.TryCreate(config["Capture:Foundry:Endpoint"], UriKind.Absolute, out var endpoint) ||
                string.IsNullOrWhiteSpace(config["Capture:Foundry:Deployment"]))
                return new UnavailableDiscovery();
            try
            {
                return new AzureFoundryPublicDiscovery(endpoint, config["Capture:Foundry:Deployment"]!,
                    ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]));
            }
            catch (ProviderFailureException) { return new UnavailableDiscovery(); }
        });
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

    private sealed class UnavailableDiscovery : IPublicDiscovery
    {
        public Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
            CancellationToken cancellationToken) =>
            throw new ProviderFailureException("discoveryNotConfigured");
    }

    private sealed class UnavailableFundingPdfReader : IPublicFundingPdfReader
    {
        public Task<byte[]> ReadAsync(Uri url, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("fundingChecklistUnavailable");
    }
}
