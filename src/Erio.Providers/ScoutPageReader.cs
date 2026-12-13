using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Erio.Ports;
using HtmlAgilityPack;

namespace Erio.Providers;

public sealed class ScoutPageReader : IScoutPageReader
{
    private readonly SourceNetworkPolicy? injectedPolicy;
    private readonly HttpClient? injectedClient;

    public ScoutPageReader() { }

    internal ScoutPageReader(SourceNetworkPolicy policy, HttpClient client)
    {
        injectedPolicy = policy;
        injectedClient = client;
    }

    public async Task<ScoutPageContent> ReadAsync(Uri url, string exactHost, CancellationToken ct)
    {
        var policy = injectedPolicy ?? new SourceNetworkPolicy([exactHost],
            new SystemSourceDns(), new SocketSourceConnector());
        if (!string.Equals(url.IdnHost, exactHost, StringComparison.OrdinalIgnoreCase))
            throw new ProviderOutputException("scoutHostChanged");
        policy.ValidateUri(url);
        if (injectedClient is not null)
            return await ReadCoreAsync(url, policy, injectedClient, ct);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            MaxResponseHeadersLength = 32,
            ConnectCallback = (context, token) => policy.ConnectAsync(context.DnsEndPoint, token)
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return await ReadCoreAsync(url, policy, http, ct);
    }

    private static async Task<ScoutPageContent> ReadCoreAsync(Uri source,
        SourceNetworkPolicy policy, HttpClient http, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var current = source;
        try
        {
            for (var hop = 0; hop <= 3; hop++)
            {
                policy.ValidateUri(current);
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.Accept.ParseAdd("text/html");
                request.Headers.UserAgent.ParseAdd("ErioSiteScout/1.0");
                using var response = await http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    if (hop == 3 || response.Headers.Location is not { } location)
                        throw new ProviderFailureException("scoutRedirectLimit");
                    current = new Uri(current, location);
                    policy.ValidateUri(current);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new ProviderFailureException("scoutHttp" + status, status == 429 || status >= 500);
                if (response.Content.Headers.ContentType?.MediaType != "text/html")
                    throw new ProviderOutputException("scoutHtmlRequired");
                const int maximumBytes = 1024 * 1024;
                if (response.Content.Headers.ContentLength > maximumBytes)
                    throw new ProviderOutputException("scoutPageTooLarge");
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var body = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    if (body.Length + read > maximumBytes)
                        throw new ProviderOutputException("scoutPageTooLarge");
                    await body.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                }
                body.Position = 0;
                return ParseHtml(body, current, policy);
            }
            throw new ProviderFailureException("scoutRedirectLimit");
        }
        catch (HttpRequestException)
        { throw new ProviderFailureException("scoutTransportFailed", retryable: true); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new ProviderFailureException("scoutTimedOut", retryable: true); }
    }

    internal static ScoutPageContent ParseHtml(Stream html, Uri source, SourceNetworkPolicy policy)
    {
        policy.ValidateUri(source);
        var document = new HtmlDocument { OptionFixNestedTags = true };
        document.Load(html, Encoding.UTF8);
        var title = Clean(document.DocumentNode.SelectSingleNode("//title")?.InnerText ??
            document.DocumentNode.SelectSingleNode("//h1")?.InnerText ?? "");
        var body = document.DocumentNode.SelectSingleNode("//body");
        if (title.Length == 0 || body is null)
            throw new ProviderOutputException("scoutUnreadablePage");
        var links = new List<ScoutPageLink>();
        var contacts = new List<ScoutPageLink>();
        foreach (var anchor in body.SelectNodes(".//a[@href]")?.Take(200) ?? [])
        {
            var href = HtmlEntity.DeEntitize(anchor.GetAttributeValue("href", "")).Trim();
            var label = Clean(anchor.InnerText);
            if (label.Length > 160) label = label[..160];
            if (href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                var address = href[7..].Split('?', 2)[0];
                if (address.Length is > 3 and <= 254 && !address.Any(char.IsWhiteSpace) &&
                    !address.Contains('%') && !address.Any(char.IsControl) &&
                    MailAddress.TryCreate(address, out var mailbox) && mailbox.Address == address)
                    contacts.Add(new ScoutPageLink("mailto:" + address,
                        label.Length == 0 ? "Email link" : label, "email"));
                continue;
            }
            if (href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
            {
                var phone = href[4..].Split('?', 2)[0];
                if (phone.Length is >= 6 and <= 32 &&
                    phone.All(c => char.IsDigit(c) || c is '+' or '-' or '(' or ')' or ' '))
                    contacts.Add(new ScoutPageLink("tel:" + phone,
                        label.Length == 0 ? "Phone link" : label, "phone"));
                continue;
            }
            if (!Uri.TryCreate(source, href, out var link)) continue;
            try { policy.ValidateUri(link); }
            catch (ProviderOutputException) { continue; }
            var canonical = CuratedFeedReader.CanonicalUrl(link);
            var search = (link.AbsolutePath + " " + label).ToLowerInvariant();
            var kind = search.Contains("contact", StringComparison.Ordinal) ? "contact" :
                search.Contains("portfolio", StringComparison.Ordinal) || search.Contains("invest", StringComparison.Ordinal) ? "mandate" :
                search.Contains("team", StringComparison.Ordinal) || search.Contains("about", StringComparison.Ordinal) ? "about" :
                search.Contains("event", StringComparison.Ordinal) || search.Contains("news", StringComparison.Ordinal) ? "activity" : "other";
            if (kind != "other") links.Add(new ScoutPageLink(canonical, label, kind));
            if (kind == "contact") contacts.Add(new ScoutPageLink(canonical,
                label.Length == 0 ? "Contact page" : label, "contactPage"));
        }
        foreach (var form in body.SelectNodes(".//form[@action]")?.Take(10) ?? [])
        {
            var action = form.GetAttributeValue("action", "");
            if (!Uri.TryCreate(source, action, out var link)) continue;
            try { policy.ValidateUri(link); }
            catch (ProviderOutputException) { continue; }
            var context = (action + " " + form.GetAttributeValue("id", "") + " " +
                form.GetAttributeValue("class", "") + " " + form.InnerText).ToLowerInvariant();
            if (!new[] { "contact", "enquir", "inquir", "invest" }
                .Any(term => context.Contains(term, StringComparison.Ordinal))) continue;
            var label = Clean(form.InnerText);
            contacts.Add(new ScoutPageLink(CuratedFeedReader.CanonicalUrl(link),
                label.Length == 0 ? "Contact form" : label.Length > 160 ? label[..160] : label, "form"));
        }
        var content = body.SelectSingleNode(".//main") ?? body.SelectSingleNode(".//article") ?? body;
        var footer = body.SelectSingleNode(".//footer");
        foreach (var node in body.SelectNodes(".//script|.//style|.//noscript|.//svg|.//template|.//nav")?.ToArray() ?? [])
            node.Remove();
        var text = Clean(content.InnerText);
        if (footer is not null && footer != content && !content.Descendants().Contains(footer))
        {
            var footerText = Clean(footer.InnerText);
            if (footerText.Length > 0) text += " Footer: " + footerText;
        }
        if (text.Length < 20) throw new ProviderOutputException("scoutUnreadablePage");
        var publishedContacts = contacts.DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Url.Length <= 300 && x.Label.Length is > 0 and <= 160).Take(8).ToArray();
        var contactAppendix = string.Join(" ", publishedContacts.Select(x =>
            $"Published link: {x.Label} {x.Url}."));
        var warnings = new List<string>();
        if (text.Length + contactAppendix.Length + 1 > 12000) warnings.Add("scoutTextTruncated");
        if (contactAppendix.Length > 0)
            text = text[..Math.Min(text.Length, 12000 - contactAppendix.Length - 1)] + " " + contactAppendix;
        else if (text.Length > 12000) text = text[..12000];
        return new ScoutPageContent(CuratedFeedReader.CanonicalUrl(source),
            title.Length > 300 ? title[..300] : title, text,
            links.DistinctBy(x => x.Url, StringComparer.OrdinalIgnoreCase).Take(20).ToArray(),
            publishedContacts,
            warnings.ToArray());
    }

    private static string Clean(string value) => Regex.Replace(
        HtmlEntity.DeEntitize(value), @"\s+", " ", RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100)).Trim();
}

public sealed class FixtureScoutPageReader : IScoutPageReader
{
    public Task<ScoutPageContent> ReadAsync(Uri url, string exactHost, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (exactHost != "fixtures.example.test" || url.IdnHost != exactHost)
            throw new ProviderOutputException("scoutFixtureHostRequired");
        var root = "https://fixtures.example.test/founder-site";
        var pages = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [root] = "<html><title>Synthetic Green Fund</title><body><main><h1>Synthetic Green Fund</h1><p>We invest in waste-to-energy infrastructure.</p><a href='/about'>About us</a><a href='/portfolio'>Portfolio</a><a href='/contact'>Contact</a></main></body></html>",
            ["https://fixtures.example.test/about"] = "<html><title>About Synthetic Green Fund</title><body><main><p>Our mandate includes circular energy plants in Europe.</p></main></body></html>",
            ["https://fixtures.example.test/portfolio"] = "<html><title>Synthetic portfolio</title><body><main><p>We announced a synthetic biogas investment in 2026.</p></main></body></html>",
            ["https://fixtures.example.test/contact"] = "<html><title>Contact Synthetic Green Fund</title><body><main><p>For investment enquiries use our public team address.</p><a href='mailto:invest@fixtures.example.test'>Email investment team</a></main></body></html>"
        };
        if (!pages.TryGetValue(url.AbsoluteUri, out var html))
            throw new ProviderFailureException("scoutFixturePageMissing");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
        var policy = new SourceNetworkPolicy([exactHost], new SystemSourceDns(), new SocketSourceConnector());
        return Task.FromResult(ScoutPageReader.ParseHtml(stream, url, policy));
    }
}
