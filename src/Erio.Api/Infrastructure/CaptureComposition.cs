using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Ports;
using Erio.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Linked into the Worker project: concrete provider selection exists ONLY in
// the two composition roots, never in Application or Ports.
namespace Erio.Composition;

public static class CaptureComposition
{
    public static bool IsLocal(IHostEnvironment environment) =>
        environment.IsDevelopment() && !Environment.GetEnvironmentVariables().Keys.Cast<object>()
            .Select(x => x.ToString() ?? "").Any(key =>
                key.StartsWith("WEBSITE", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("CONTAINER_APP", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("FUNCTIONS", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("KUBERNETES", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("DOTNET_RUNNING_IN_CONTAINER", StringComparison.OrdinalIgnoreCase));

    public static IServiceCollection AddCaptureProviders(
        this IServiceCollection services, IConfiguration config, IHostEnvironment environment)
    {
        // Resolve configuration after host construction, including validated
        // deployment/test overrides. No adapter is created during OpenAPI export.
        services.AddSingleton<SelectedProviders>(sp => Select(
            sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton(sp => sp.GetRequiredService<SelectedProviders>().Runtime);
        services.AddSingleton<IInterviewAssistant>(sp => sp.GetRequiredService<SelectedProviders>().Interview());
        services.AddSingleton<ISpeechTranscriber>(sp => sp.GetRequiredService<SelectedProviders>().Speech());
        services.AddSingleton<IAudioStore>(sp => sp.GetRequiredService<SelectedProviders>().Audio());
        services.AddSingleton(sp => sp.GetRequiredService<SelectedProviders>().Queue());
        services.AddCaptureJobs();
        return services;
    }

    private sealed record SelectedProviders(
        CaptureRuntime Runtime, Func<IInterviewAssistant> Interview,
        Func<ISpeechTranscriber> Speech, Func<IAudioStore> Audio, Func<JobQueue> Queue);

    private static SelectedProviders Select(IConfiguration config, IHostEnvironment environment)
    {
        var local = IsLocal(environment);
        var interviewMode = Mode(config["Capture:InterviewProvider"], local ? "deterministic" : "none");
        var speechMode = Mode(config["Capture:SpeechProvider"], local ? "deterministic" : "none");
        var audioMode = Mode(config["Capture:AudioStore"], local ? "local" : "none");
        var queueMode = Mode(config["Capture:WorkQueue"], local ? "sql" : "none");
        var foundry = Endpoint(config["Capture:Foundry:Endpoint"], ".openai.azure.com");
        var deployment = config["Capture:Foundry:Deployment"];
        var speech = Endpoint(config["Capture:Speech:Endpoint"], ".cognitiveservices.azure.com");
        var blob = Endpoint(config["Capture:Audio:Endpoint"], ".blob.core.windows.net");
        var container = config["Capture:Audio:Container"];
        var queue = Endpoint(config["Capture:Queue:Endpoint"], ".queue.core.windows.net");
        var queueName = config["Capture:Queue:Name"];
        var poisonName = config["Capture:Queue:PoisonName"];
        var localRoot = LocalRoot(config["Capture:Audio:LocalRoot"], environment.ContentRootPath);

        var interviewStatus = interviewMode switch
        {
            "deterministic" when local => new CaptureProvider("deterministic", true, "deterministic-interview", "interview-rules-v1",
                "Explicitly synthetic local questions/extraction. Suggestions require correction and acceptance; nothing is cleared."),
            "azurefoundry" when foundry is not null && ValidName(deployment, 200) =>
                new("azureFoundry", true, "azure-foundry", deployment!, "Selected Azure Foundry structured interview/extraction; human review required. Live connectivity is not checked here."),
            _ => Unavailable(interviewMode, "interview/extraction", local)
        };
        var speechStatus = speechMode switch
        {
            "deterministic" when local => new CaptureProvider("deterministic", true, "deterministic", "known-fixture-sha256-v1",
                "Synthetic exact-hash fixture only. Arbitrary/browser audio requires a manually corrected transcript; this is not speech recognition."),
            "azurespeech" when speech is not null => new("azureSpeech", true, "azure-speech", "fast-2025-10-15",
                "Selected Azure Speech fast transcription. Live connectivity is not checked here; every transcript requires correction/review."),
            _ => Unavailable(speechMode, "speech", local)
        };
        var audioStatus = audioMode switch
        {
            "local" when local && localRoot is not null => new CaptureProvider("local", true, "local-private-audio", "",
                "Private local .local storage, scoped by workspace/executive/recording; no public audio route."),
            "azureblob" when blob is not null && ValidStorageName(container) => new("azureBlob", true, "azure-blob-private-audio", "",
                "Private Azure Blob storage using server-side managed identity when hosted. Soft-delete/version/backup retention is operator-controlled."),
            _ => Unavailable(audioMode, "audio storage", local)
        };
        var queueStatus = queueMode switch
        {
            "sql" when local => new CaptureProvider("sql", true, "sql-polling", "", "Authoritative durable SQL jobs; the separate Worker polls local SQL."),
            "azurequeue" when queue is not null && ValidStorageName(queueName) && ValidStorageName(poisonName) && queueName != poisonName =>
                new("azureQueue", true, "azure-queue", "", "Metadata-only Azure Queue wakeups; fenced SQL jobs remain authoritative."),
            _ => Unavailable(queueMode, "work queue", local)
        };
        return new(new CaptureRuntime(interviewStatus, speechStatus, audioStatus, queueStatus),
            () =>
            interviewStatus.Configured
                ? interviewMode == "deterministic"
                    ? new DeterministicInterviewAssistant()
                    : new AzureFoundryGenerator(foundry!, deployment!, ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]))
                : new UnavailableInterview(),
            () =>
            speechStatus.Configured
                ? speechMode == "deterministic"
                    ? new DeterministicSpeechTranscriber()
                    : new AzureSpeechTranscriber(ProviderHttpClients.Create(), speech!,
                        ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]))
                : new UnavailableSpeech(),
            () =>
            audioStatus.Configured
                ? audioMode == "local"
                    ? new LocalAudioStore(localRoot!)
                    : new AzureBlobAudioStore(blob!, container!, ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]))
                : new UnavailableAudio(),
            () => new JobQueue(queueStatus.Configured && queueMode == "azurequeue"
                ? new AzureWorkQueue(queue!, queueName!, poisonName!,
                    ProviderCredentials.Create(local, config["Capture:ManagedIdentityClientId"]))
                : null));
    }

    private static CaptureProvider Unavailable(string mode, string feature, bool local) =>
        new(mode, false, "unavailable", "", mode == "none"
            ? $"No {feature} provider is selected/configured. No fallback is used."
            : $"The selected {feature} mode is unavailable or missing configuration.{(!local ? " Synthetic/local providers are forbidden outside non-hosted Development." : "")} No fallback is used.");

    private static string Mode(string? value, string fallback)
    {
        var selected = (value ?? fallback).Trim().ToLowerInvariant();
        return selected is "none" or "deterministic" or "azurefoundry" or "azurespeech" or "local" or "azureblob" or "sql" or "azurequeue"
            ? selected : "unsupported";
    }
    private static bool ValidName(string? value, int max) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= max && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    private static bool ValidStorageName(string? value) => value is { Length: >= 3 and <= 63 } &&
        (char.IsAsciiLetterLower(value[0]) || char.IsAsciiDigit(value[0])) && value[^1] != '-' &&
        !value.Contains("--", StringComparison.Ordinal) && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static Uri? Endpoint(string? value, string suffix)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
        try { ProviderEndpoints.RequireAzureEndpoint(uri, suffix); return uri; }
        catch (ProviderFailureException) { return null; }
    }

    private static string? LocalRoot(string? configured, string contentRoot)
    {
        try
        {
            var workspace = Path.GetFullPath(contentRoot);
            if (File.Exists(Path.Combine(workspace, "Erio.Api.csproj")) ||
                File.Exists(Path.Combine(workspace, "Erio.Worker.csproj")))
                workspace = Path.GetFullPath(Path.Combine(workspace, "..", ".."));
            var allowed = Path.GetFullPath(Path.Combine(workspace, ".local")) + Path.DirectorySeparatorChar;
            if (configured is not null && !Path.IsPathFullyQualified(configured)) return null;
            var selected = Path.GetFullPath(configured ?? Path.Combine(allowed, "audio"));
            return selected.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) ? selected : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private sealed class UnavailableInterview : IInterviewAssistant
    {
        public Task<string> FollowUpAsync(string question, string answer, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("interviewNotConfigured");
        public Task<ProfileSuggestion> ExtractAsync(string correctedTranscript, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("extractionNotConfigured");
    }
    private sealed class UnavailableSpeech : ISpeechTranscriber
    {
        public Task<TranscriptionResult> TranscribeAsync(Stream audio, string contentType, string locale, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("speechNotConfigured");
    }
    private sealed class UnavailableAudio : IAudioStore
    {
        public Task<long> SaveAsync(AudioKey key, Stream content, string contentType, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("audioStorageNotConfigured");
        public Task<Stream> OpenReadAsync(AudioKey key, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("audioStorageNotConfigured");
        public Task<bool> DeleteAsync(AudioKey key, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("audioStorageNotConfigured");
    }
}
