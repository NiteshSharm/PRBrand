namespace Erio.Api.Infrastructure;

internal static class HostedDataProtectionPolicy
{
    public static bool AllowUnencryptedKeys(IConfiguration configuration)
    {
        var requested = configuration.GetValue<bool>("DataProtection:AllowUnencryptedKeysForDevelopment");
        if (requested && configuration["Deployment:Environment"] != "dev")
            throw new InvalidOperationException("Unencrypted Data Protection keys are permitted only for the dev deployment.");
        return requested;
    }
}
