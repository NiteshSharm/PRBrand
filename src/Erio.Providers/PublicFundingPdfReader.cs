using System.Net;
using Erio.Ports;

namespace Erio.Providers;

public sealed class PublicFundingPdfReader : IPublicFundingPdfReader
{
    public async Task<byte[]> ReadAsync(Uri url, CancellationToken cancellationToken)
    {
        var policy = new SourceNetworkPolicy([url.IdnHost], new SystemSourceDns(), new SocketSourceConnector());
        policy.ValidateUri(url);
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxResponseHeadersLength = 32,
            ConnectCallback = (context, token) => policy.ConnectAsync(context.DnsEndPoint, token)
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/pdf");
        request.Headers.UserAgent.ParseAdd("ErioResearcher/1.0");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/pdf")
            throw new ProviderOutputException("fundingChecklistUnavailable");
        await response.Content.LoadIntoBufferAsync(512 * 1024, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }
}
