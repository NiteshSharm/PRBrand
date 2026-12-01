using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace Erio.Api.Infrastructure;

// Host endpoint discovery without binding a socket or issuing any request.
internal sealed class OpenApiOnlyServer : IServer
{
    public IFeatureCollection Features { get; } = new FeatureCollection();
    public OpenApiOnlyServer() => Features.Set<IServerAddressesFeature>(new ServerAddressesFeature());
    public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull =>
        Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public void Dispose() { }
}
