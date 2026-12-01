using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;

namespace Erio.Api.Auth;

internal static class LocalDemoGate
{
    public static bool Enabled(IHostEnvironment environment, IConfiguration configuration)
    {
#if DEBUG || ENABLE_LOCAL_DEMO
        return environment.IsDevelopment() && configuration.GetValue<bool>("LocalDemo:Enabled") &&
            !Environment.GetEnvironmentVariables().Keys.Cast<object>().Select(x => x.ToString() ?? "").Any(IsHostedMarker);
#else
        return false;
#endif
    }

    private static bool IsHostedMarker(string key) =>
        key.StartsWith("WEBSITE", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("CONTAINER_APP", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("FUNCTIONS", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("KUBERNETES", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("DOTNET_RUNNING_IN_CONTAINER", StringComparison.OrdinalIgnoreCase);

    public static bool AllowsRequest(HttpContext http)
    {
        if (!Enabled(http.RequestServices.GetRequiredService<IHostEnvironment>(),
                http.RequestServices.GetRequiredService<IConfiguration>()) ||
            http.Connection.LocalIpAddress is not { } local || !IPAddress.IsLoopback(local) ||
            http.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
            return false;
        var addresses = http.RequestServices.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        return addresses is { Count: > 0 } && addresses.All(IsLoopbackUrl);
    }

    public static bool AllowsCli(IHostEnvironment environment, IConfiguration config)
    {
        if (!Enabled(environment, config)) return false;
        var urls = (config["Urls"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (urls.Length == 0 || !urls.All(IsLoopbackUrl)) return false;
        var connection = config.GetConnectionString("Editorial");
        if (string.IsNullOrEmpty(connection)) return false;
        var sql = new SqlConnectionStringBuilder(connection);
        return sql.DataSource.Equals("(localdb)\\ERIOS-Development", StringComparison.OrdinalIgnoreCase) &&
            sql.IntegratedSecurity && sql.InitialCatalog.StartsWith("Erio_", StringComparison.Ordinal) &&
            !sql.InitialCatalog.Equals("master", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLoopbackUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.IsLoopback &&
        string.IsNullOrEmpty(uri.UserInfo);
}
