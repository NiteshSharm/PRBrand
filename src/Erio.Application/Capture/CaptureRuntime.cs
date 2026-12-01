using System.Diagnostics.Metrics;
using Erio.Contracts;

namespace Erio.Application.Capture;

public sealed record CaptureProvider(string Mode, bool Configured, string Provider, string Model, string Detail)
{
    public void Require(string feature)
    {
        if (!Configured)
            throw new EditorialException(503, feature + "NotConfigured",
                $"The selected {feature} provider is unavailable. Configure it explicitly; no fallback is used.");
    }
}

public sealed record CaptureRuntime(
    CaptureProvider Interview, CaptureProvider Speech, CaptureProvider Audio, CaptureProvider Queue)
{
    public ProviderDto[] Status() =>
    [
        new("capture", Interview.Mode, Interview.Configured ? "ready" : "notConfigured", Interview.Detail),
        new("extraction", Interview.Mode, Interview.Configured ? "ready" : "notConfigured", Interview.Detail),
        new("speech", Speech.Mode, Speech.Configured ? "ready" : "notConfigured", Speech.Detail),
        new("audioStorage", Audio.Mode, Audio.Configured ? "ready" : "notConfigured", Audio.Detail),
        new("workQueue", Queue.Mode, Queue.Configured ? "ready" : "notConfigured", Queue.Detail)
    ];
}

public static class CaptureTelemetry
{
    private static readonly Meter Meter = new("Erio.CaptureJobs", "1.0");
    private static readonly Counter<long> Jobs = Meter.CreateCounter<long>("erio.jobs.transitions");
    private static readonly Counter<long> Providers = Meter.CreateCounter<long>("erio.capture.provider.calls");
    public static void Job(string kind, string status) => Jobs.Add(1, new("kind", kind), new("status", status));
    public static void Provider(string feature, string status) => Providers.Add(1, new("feature", feature), new("status", status));
}
