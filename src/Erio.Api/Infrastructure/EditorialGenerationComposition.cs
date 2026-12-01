using Erio.Application.Generation;
using Erio.Application.Jobs;
using Erio.Ports;
using Erio.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Erio.Composition;

public static class EditorialGenerationComposition
{
    public static IServiceCollection AddEditorialGeneration(
        this IServiceCollection services, IConfiguration config, IHostEnvironment environment)
    {
        services.AddSingleton(sp =>
        {
            var current = sp.GetRequiredService<IConfiguration>();
            var local = CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>());
            var mode = (current["Generation:Provider"] ?? (local ? "deterministic" : "none")).ToLowerInvariant();
            var configured = mode == "deterministic" && local ||
                mode == "azurefoundry" &&
                ValidEndpoint(current["Capture:Foundry:Endpoint"]) &&
                !string.IsNullOrWhiteSpace(current["Capture:Foundry:Deployment"]);
            return new GenerationRuntime(mode, configured, mode == "azurefoundry" ? "azure-foundry" : "deterministic",
                mode == "azurefoundry" ? current["Capture:Foundry:Deployment"] ?? "" : "editorial-rules-v1",
                mode == "deterministic" && local);
        });
        services.AddSingleton<IEditorialGenerator>(sp =>
        {
            var selected = sp.GetRequiredService<GenerationRuntime>();
            if (!selected.Configured) return new UnavailableGeneration();
            if (selected.SynchronousAllowed) return new DeterministicEditorialGenerator();
            var current = sp.GetRequiredService<IConfiguration>();
            return new AzureFoundryGenerator(new Uri(current["Capture:Foundry:Endpoint"]!), selected.Model,
                ProviderCredentials.Create(
                    CaptureComposition.IsLocal(sp.GetRequiredService<IHostEnvironment>()),
                    current["Capture:ManagedIdentityClientId"]));
        });
        services.AddScoped<GenerationService>();
        services.AddScoped<IJobHandler, GenerationJobHandler>();
        return services;
    }

    private static bool ValidEndpoint(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint)) return false;
        try { ProviderEndpoints.RequireAzureEndpoint(endpoint, ".openai.azure.com"); return true; }
        catch (ProviderFailureException) { return false; }
    }

    private sealed class UnavailableGeneration : IEditorialGenerator
    {
        public Task<GeneratedDraft> GeneratePublicAsync(PublicDraftInput input, CancellationToken ct) =>
            throw new ProviderFailureException("generationNotConfigured");
        public Task<GeneratedDraft> GenerateInternalAsync(InternalDraftInput input, CancellationToken ct) =>
            throw new ProviderFailureException("generationNotConfigured");
        public Task<GeneratedDraft> RevisePublicAsync(PublicRevisionInput input, CancellationToken ct) =>
            throw new ProviderFailureException("generationNotConfigured");
        public Task<GeneratedDraft> ReviseInternalAsync(InternalRevisionInput input, CancellationToken ct) =>
            throw new ProviderFailureException("generationNotConfigured");
    }
}
