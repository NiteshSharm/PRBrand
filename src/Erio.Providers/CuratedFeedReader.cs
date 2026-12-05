using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using HtmlAgilityPack;

namespace Erio.Providers;

public sealed class CuratedFeedReader : ICuratedFeedReader, IDisposable
{
    private readonly SourceNetworkPolicy _policy;
    private readonly HttpClient _http;

    public CuratedFeedReader(IEnumerable<string> configuredHosts)
    {
        _policy = new SourceNetworkPolicy(configuredHosts, new SystemSourceDns(), new SocketSourceConnector());
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            MaxResponseHeadersLength = 32,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = (context, token) => _policy.ConnectAsync(context.DnsEndPoint, token)
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    internal CuratedFeedReader(SourceNetworkPolicy policy, HttpClient http)
    {
        _policy = policy;
        _http = http;
    }

    public async Task<FeedResult> ReadAsync(
        Uri source, string publisher, CancellationToken cancellationToken)
    {
        _policy.ValidateUri(source);
        if (string.IsNullOrWhiteSpace(publisher) || publisher.Length > 300)
            throw new ProviderOutputException("invalidPublisher");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var current = source;
        try
        {
            for (var hop = 0; hop <= 3; hop++)
            {
                _policy.ValidateUri(current);
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml, text/html");
                request.Headers.UserAgent.ParseAdd("ErioCuratedReader/1.0");
                using var response = await _http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    if (hop == 3 || response.Headers.Location is not { } location)
                        throw new ProviderFailureException("sourceRedirectLimit");
                    current = new Uri(current, location);
                    _policy.ValidateUri(current);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new ProviderFailureException(
                        "sourceHttp" + status, status == 429 || status >= 500);
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType is not ("application/rss+xml" or "application/atom+xml" or "application/xml" or "text/xml" or "text/html"))
                    throw new ProviderOutputException("sourceContentTypeRejected");
                const int maximumBytes = 2 * 1024 * 1024;
                if (response.Content.Headers.ContentLength > maximumBytes)
                    throw new ProviderOutputException("sourceTooLarge");
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var body = new MemoryStream();
                var bytes = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(bytes, timeout.Token)) > 0)
                {
                    if (body.Length + read > maximumBytes)
                        throw new ProviderOutputException("sourceTooLarge");
                    await body.WriteAsync(bytes.AsMemory(0, read), timeout.Token);
                }
                body.Position = 0;
                return mediaType == "text/html" ? ParseHtml(body, current, publisher) : Parse(body, current, publisher);
            }
            throw new ProviderFailureException("sourceRedirectLimit");
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailureException("sourceTransportFailed", retryable: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailureException("sourceTimedOut", retryable: true);
        }
    }

    internal static FeedResult Parse(Stream xml, Uri source, string publisher)
    {
        try
        {
            using var reader = XmlReader.Create(xml, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 2 * 1024 * 1024,
                MaxCharactersFromEntities = 0
            });
            var document = XDocument.Load(reader);
            var articles = new List<FeedArticle>();
            var warnings = new HashSet<string>();
            var entries = document.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Take(51).ToArray();
            if (entries.Length > 50) warnings.Add("entryLimitApplied");
            foreach (var entry in entries.Take(50))
            {
                string Value(string name) =>
                    entry.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? "";
                var linkElement = entry.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "link" && (e.Attribute("rel")?.Value is null or "alternate"));
                var link = linkElement?.Attribute("href")?.Value ?? linkElement?.Value;
                if (string.IsNullOrWhiteSpace(link) || !Uri.TryCreate(source, link, out var url) || url.Scheme is not ("https" or "http") ||
                    !string.IsNullOrEmpty(url.UserInfo) || url.AbsoluteUri.Length > 4000)
                {
                    warnings.Add("entryLinkRejected");
                    continue;
                }
                var title = PlainText(Value("title"));
                var summary = PlainText(Value("description"));
                if (string.IsNullOrWhiteSpace(summary)) summary = PlainText(Value("summary"));
                if (string.IsNullOrWhiteSpace(summary)) summary = PlainText(Value("content"));
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(summary))
                {
                    warnings.Add("entryMissingText");
                    continue;
                }
                if (title.Length > 300 || summary.Length > 4000) warnings.Add("entryTextTruncated");
                var date = Value("pubDate");
                if (string.IsNullOrWhiteSpace(date)) date = Value("published");
                DateTimeOffset? publishedAt = null;
                if (DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var parsed))
                    publishedAt = parsed.ToUniversalTime();
                else warnings.Add("publicationDateUnknown");
                articles.Add(new FeedArticle(
                    CanonicalUrl(url), ProviderText.Limit(title, 300),
                    ProviderText.Limit(summary, 4000), publisher, publishedAt));
            }
            if (articles.Count == 0) throw new ProviderOutputException("sourceNoValidItems");
            return new FeedResult(
                articles.DistinctBy(article => article.CanonicalUrl).ToArray(), warnings.Order().ToArray());
        }
        catch (XmlException)
        {
            throw new ProviderOutputException("invalidFeedXml");
        }
    }

    internal static FeedResult ParseHtml(Stream html, Uri source, string publisher)
    {
        var document = new HtmlDocument { OptionFixNestedTags = true };
        document.Load(html, System.Text.Encoding.UTF8);
        var title = HtmlEntity.DeEntitize(document.DocumentNode.SelectSingleNode("//title")?.InnerText ??
            document.DocumentNode.SelectSingleNode("//h1")?.InnerText ?? "").Trim();
        var content = document.DocumentNode.SelectSingleNode("//main") ??
            document.DocumentNode.SelectSingleNode("//article") ??
            document.DocumentNode.SelectSingleNode("//body");
        if (content is null || string.IsNullOrWhiteSpace(title))
            throw new ProviderOutputException("sourceNoReadablePage");
        foreach (var node in content.SelectNodes(".//script|.//style|.//noscript|.//svg|.//nav|.//footer|.//form")?.ToArray() ?? [])
            node.Remove();
        var text = string.Join(" ", content.DescendantsAndSelf()
            .Where(node => node.NodeType == HtmlNodeType.Text)
            .Select(node => HtmlEntity.DeEntitize(node.InnerText).Trim())
            .Where(value => value.Length > 0));
        text = Regex.Replace(text, @"\s+", " ", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).Trim();
        if (text.Length < 20) throw new ProviderOutputException("sourceNoReadablePage");
        var warnings = new List<string> { "publicationDateUnknown", "websitePageRequiresReview" };
        if (title.Length > 300 || text.Length > 4000) warnings.Add("pageTextTruncated");
        return new FeedResult(
            [new FeedArticle(CanonicalUrl(source), ProviderText.Limit(title, 300),
                ProviderText.Limit(text, 4000), publisher, null)], warnings);
    }

    public static string CanonicalUrl(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(url.UserInfo))
            throw new ProviderOutputException("invalidSignalUrl");
        var builder = new UriBuilder(url) { Fragment = "" };
        var query = builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(item =>
            {
                var name = item.Split('=', 2)[0];
                return !name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("fbclid", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("gclid", StringComparison.OrdinalIgnoreCase);
            }).Order(StringComparer.Ordinal).ToArray();
        builder.Query = string.Join("&", query);
        return builder.Uri.AbsoluteUri;
    }

    private static string PlainText(string value) =>
        WebUtility.HtmlDecode(Regex.Replace(
            value, "<[^>]*>", "", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))).Trim();

    public void Dispose() => _http.Dispose();
}

internal interface ISourceDns
{
    ValueTask<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

internal interface ISourceConnector
{
    ValueTask<Stream> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken);
}

internal sealed class SourceNetworkPolicy
{
    private readonly HashSet<string> _hosts;
    private readonly ISourceDns _dns;
    private readonly ISourceConnector _connector;

    public SourceNetworkPolicy(IEnumerable<string> hosts, ISourceDns dns, ISourceConnector connector)
    {
        _hosts = hosts.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_hosts.Any(host => Uri.CheckHostName(host) != UriHostNameType.Dns))
            throw new ProviderOutputException("curatedHostnameRequired");
        _dns = dns;
        _connector = connector;
    }

    public void ValidateUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) ||
            uri.AbsoluteUri.Length > 4000 || !_hosts.Contains(Normalize(uri.IdnHost)))
            throw new ProviderOutputException("sourceNotCurated");
        var queryNames = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(item => Uri.UnescapeDataString(item.Split('=', 2)[0]).ToLowerInvariant());
        if (queryNames.Any(name => name is "token" or "access_token" or "key" or "api_key" or "sig" or "password" or "secret"))
            throw new ProviderOutputException("sourceCredentialsNotAllowed");
    }

    public async ValueTask<Stream> ConnectAsync(DnsEndPoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint.Port != 443 || !_hosts.Contains(Normalize(endpoint.Host)))
            throw new ProviderOutputException("sourceNotCurated");
        var addresses = await _dns.ResolveAsync(endpoint.Host, cancellationToken);
        if (addresses.Length is < 1 or > 16 || addresses.Any(address => !IsPublicAddress(address)))
            throw new ProviderOutputException("sourceDestinationBlocked");
        SocketError? lastError = null;
        foreach (var address in addresses)
        {
            try { return await _connector.ConnectAsync(address, endpoint.Port, cancellationToken); }
            catch (SocketException exception) { lastError = exception.SocketErrorCode; }
        }
        throw new ProviderFailureException("sourceConnectionFailed" + lastError, retryable: true);
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv4MappedToIPv6) return false;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var a = bytes[0]; var b = bytes[1]; var c = bytes[2];
            return !(a is 0 or 10 or 127 || a >= 224 ||
                (a == 100 && b is >= 64 and <= 127) ||
                (a == 169 && b == 254) || (a == 172 && b is >= 16 and <= 31) ||
                (a == 192 && ((b == 0 && c is 0 or 2) || (b == 88 && c == 99) || b == 168)) ||
                (a == 198 && (b is 18 or 19 || (b == 51 && c == 100))) ||
                (a == 203 && b == 0 && c == 113) ||
                (a == 168 && b == 63 && c == 129 && bytes[3] == 16));
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6 ||
            (bytes[0] & 0xE0) != 0x20) return false;
        return !((bytes[0] == 0x20 && bytes[1] == 0x01 &&
                    (bytes[2] <= 1 || (bytes[2] == 0x0d && bytes[3] == 0xb8))) ||
                 (bytes[0] == 0x20 && bytes[1] == 0x02) ||
                 (bytes[0] == 0x3f && bytes[1] is 0xfe or 0xff));
    }

    private static string Normalize(string host) =>
        new IdnMapping().GetAscii(host.Trim().TrimEnd('.')).ToLowerInvariant();
}

internal sealed class SystemSourceDns : ISourceDns
{
    public async ValueTask<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        await Dns.GetHostAddressesAsync(host, cancellationToken);
}

internal sealed class SocketSourceConnector : ISourceConnector
{
    public async ValueTask<Stream> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        var connected = false;
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
            connected = true;
            return new NetworkStream(socket, ownsSocket: true);
        }
        finally
        {
            if (!connected) socket.Dispose();
        }
    }
}
