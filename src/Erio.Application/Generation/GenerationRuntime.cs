namespace Erio.Application.Generation;

public sealed record GenerationRuntime(
    string Mode, bool Configured, string Provider, string Model, bool SynchronousAllowed)
{
    public void Require()
    {
        if (!Configured)
            throw new EditorialException(503, "generationNotConfigured",
                "The selected drafting provider is unavailable. Configure it explicitly; no deterministic fallback is used.");
    }
}
