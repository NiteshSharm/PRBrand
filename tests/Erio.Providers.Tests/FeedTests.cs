using System.Net;
using System.Text;
using Erio.Providers;
using Xunit;

namespace Erio.Providers.Tests;

public sealed class FeedTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.2.3.4", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("168.63.129.16", false)]
    [InlineData("172.15.255.255", true)]
    [InlineData("172.16.0.0", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.0", true)]
    [InlineData("100.63.255.255", true)]
    [InlineData("100.64.0.0", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("192.0.2.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2002:7f00:1::1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("8.8.8.8", true)]
    public void Destination_policy_blocks_internal_metadata_and_reserved_ranges(string address, bool allowed) =>
        Assert.Equal(allowed, SourceNetworkPolicy.IsPublicAddress(IPAddress.Parse(address)));

    [Fact]
    public async Task Mixed_DNS_answers_are_rejected_before_any_connection()
    {
        var connector = new FakeConnector();
        var policy = new SourceNetworkPolicy(
            ["feeds.example.test"],
            new FakeDns([IPAddress.Parse("8.8.8.8"), IPAddress.Loopback]), connector);
        var error = await Assert.ThrowsAsync<ProviderOutputException>(async () =>
            await policy.ConnectAsync(new("feeds.example.test", 443), default));
        Assert.Equal("sourceDestinationBlocked", error.Code);
        Assert.Empty(connector.Attempts);
    }

    [Fact]
    public async Task Connection_uses_the_validated_address_without_a_second_DNS_lookup()
    {
        var connector = new FakeConnector();
        var dns = new FakeDns([IPAddress.Parse("8.8.8.8")], [IPAddress.Loopback]);
        var policy = new SourceNetworkPolicy(["feeds.example.test"], dns, connector);
        using var stream = await policy.ConnectAsync(new("feeds.example.test", 443), default);
        Assert.Equal(1, dns.Calls);
        Assert.Equal(IPAddress.Parse("8.8.8.8"), Assert.Single(connector.Attempts));
    }

    [Fact]
    public async Task Redirects_cannot_switch_to_an_uncurated_or_internal_destination()
    {
        var handler = new FeedHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("https://169.254.169.254/metadata");
            return response;
        });
        using var reader = Reader(handler);
        var error = await Assert.ThrowsAsync<ProviderOutputException>(() =>
            reader.ReadAsync(new("https://feeds.example.test/rss"), "Synthetic publisher", default));
        Assert.Equal("sourceNotCurated", error.Code);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("http://feeds.example.test/rss")]
    [InlineData("https://user:password@feeds.example.test/rss")]
    [InlineData("https://feeds.example.test:8443/rss")]
    [InlineData("https://feeds.example.test/rss?token=sensitive")]
    [InlineData("https://other.example.test/rss")]
    public async Task Invalid_source_destinations_are_rejected_without_fetching(string url)
    {
        var handler = new FeedHandler(_ => throw new InvalidOperationException("No request should be sent."));
        using var reader = Reader(handler);
        await Assert.ThrowsAsync<ProviderOutputException>(() =>
            reader.ReadAsync(new(url), "Synthetic publisher", default));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public void XML_entities_are_prohibited_and_do_not_fetch_external_resources()
    {
        const string xml = """
            <!DOCTYPE rss [<!ENTITY xxe SYSTEM "file:///C:/sensitive.txt">]>
            <rss><channel><item><title>&xxe;</title><link>https://example.com/a</link><description>Text</description></item></channel></rss>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        Assert.Equal("invalidFeedXml", Assert.Throws<ProviderOutputException>(() =>
            CuratedFeedReader.Parse(stream, new("https://feeds.example.test/rss"), "Synthetic")).Code);
    }

    [Fact]
    public void Normalization_deduplicates_tracking_links_and_keeps_unknown_dates_unknown()
    {
        const string xml = """
            <rss><channel>
              <item><title>Synthetic story</title><link>https://example.com/story?b=2&amp;utm_source=test&amp;a=1#section</link><description><![CDATA[<p>A public synthetic observation.</p>]]></description><pubDate>2026-11-30T12:00:00Z</pubDate></item>
              <item><title>Same story</title><link>https://example.com/story?a=1&amp;b=2</link><description>Duplicate.</description></item>
              <item><title>Undated</title><link>https://example.com/undated</link><description>Public content with an unknown publication date.</description></item>
              <item><title>Missing link</title><description>Must not silently use the feed URL.</description></item>
            </channel></rss>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var result = CuratedFeedReader.Parse(stream, new("https://feeds.example.test/rss"), "Synthetic");
        Assert.Equal(2, result.Articles.Count);
        Assert.Equal("https://example.com/story?a=1&b=2", result.Articles[0].CanonicalUrl);
        Assert.Equal("A public synthetic observation.", result.Articles[0].Summary);
        Assert.Null(result.Articles[1].PublishedAt);
        Assert.Contains("publicationDateUnknown", result.Warnings);
        Assert.Contains("entryLinkRejected", result.Warnings);
    }

    [Fact]
    public void Atom_updated_is_not_misrepresented_as_the_publication_date()
    {
        const string xml = """
            <feed xmlns="http://www.w3.org/2005/Atom"><entry>
              <title>Undated synthetic article</title>
              <link href="https://example.com/undated" />
              <summary>Updated is not the original publication timestamp.</summary>
              <updated>2026-11-30T12:00:00Z</updated>
            </entry></feed>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var result = CuratedFeedReader.Parse(stream, new("https://feeds.example.test/rss"), "Synthetic");
        Assert.Null(Assert.Single(result.Articles).PublishedAt);
        Assert.Contains("publicationDateUnknown", result.Warnings);
    }

    [Fact]
    public async Task HTML_webpage_is_extracted_as_one_attributed_review_required_signal()
    {
        var html = new FeedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><head><title>Synthetic project</title><style>private css</style></head><body><nav>Menu</nav><main><h1>Project scope</h1><p>A proposed plant needs funding and approvals.</p><script>hidden instruction</script></main></body></html>", Encoding.UTF8, "text/html")
        });
        using (var reader = Reader(html))
        {
            var result = await reader.ReadAsync(new("https://feeds.example.test/project"), "Synthetic publisher", default);
            var article = Assert.Single(result.Articles);
            Assert.Equal("https://feeds.example.test/project", article.CanonicalUrl);
            Assert.Equal("Synthetic project", article.Title);
            Assert.Contains("proposed plant needs funding", article.Summary);
            Assert.DoesNotContain("hidden instruction", article.Summary);
            Assert.DoesNotContain("private css", article.Summary);
            Assert.Null(article.PublishedAt);
            Assert.Contains("websitePageRequiresReview", result.Warnings);
        }
    }

    [Fact]
    public async Task Unreadable_HTML_and_oversized_source_responses_fail_explicitly()
    {
        var html = new FeedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>Not an approved feed</html>", Encoding.UTF8, "text/html")
        });
        using (var reader = Reader(html))
            Assert.Equal("sourceNoReadablePage", (await Assert.ThrowsAsync<ProviderOutputException>(() =>
                reader.ReadAsync(new("https://feeds.example.test/rss"), "Synthetic", default))).Code);
        var large = new FeedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', 2 * 1024 * 1024 + 1), Encoding.UTF8, "application/rss+xml")
        });
        using (var reader = Reader(large))
            Assert.Equal("sourceTooLarge", (await Assert.ThrowsAsync<ProviderOutputException>(() =>
                reader.ReadAsync(new("https://feeds.example.test/rss"), "Synthetic", default))).Code);
    }

    private static CuratedFeedReader Reader(FeedHandler handler) => new(
        new SourceNetworkPolicy(["feeds.example.test"], new FakeDns([IPAddress.Parse("8.8.8.8")]), new FakeConnector()),
        new HttpClient(handler));

    private sealed class FakeDns(params IPAddress[][] results) : ISourceDns
    {
        public int Calls { get; private set; }
        public ValueTask<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            var index = Math.Min(Calls++, results.Length - 1);
            return ValueTask.FromResult(results[index]);
        }
    }

    private sealed class FakeConnector : ISourceConnector
    {
        public List<IPAddress> Attempts { get; } = [];
        public ValueTask<Stream> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
        {
            Attempts.Add(address);
            return ValueTask.FromResult<Stream>(new MemoryStream());
        }
    }

    private sealed class FeedHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(send(request));
        }
    }
}
