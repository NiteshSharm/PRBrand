using Erio.Api.Infrastructure;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Erio.Api.Tests;

public sealed class HostedDataProtectionPolicyTests
{
    [Theory]
    [InlineData("dev", true, true)]
    [InlineData("dev", false, false)]
    [InlineData("prod", false, false)]
    public void Only_dev_may_request_unencrypted_keys(string environment, bool requested, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Environment"] = environment,
            ["DataProtection:AllowUnencryptedKeysForDevelopment"] = requested.ToString()
        }).Build();
        Assert.Equal(expected, HostedDataProtectionPolicy.AllowUnencryptedKeys(configuration));
    }

    [Theory]
    [InlineData("prod")]
    [InlineData(null)]
    public void Non_dev_rejects_unencrypted_keys(string? environment)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Environment"] = environment,
            ["DataProtection:AllowUnencryptedKeysForDevelopment"] = "true"
        }).Build();
        Assert.Throws<InvalidOperationException>(() => HostedDataProtectionPolicy.AllowUnencryptedKeys(configuration));
    }
}
