using System.Text.Json;
using Erio.Providers;
using Xunit;

namespace Erio.Providers.Tests;

public sealed class PublicDiscoveryOptionsTests
{
    [Fact]
    public void Cited_option_carries_its_note_without_padding_the_result_with_raw_hits()
    {
        const string note = "Green Fund invests in clean energy.";
        using var document = JsonSerializer.SerializeToDocument(new
        {
            output = new object[]
            {
                new
                {
                    type = "web_search_call",
                    status = "completed",
                    action = new { sources = new[] { new { url = "https://directory.example.org/" }, new { url = "https://green.example.org/" } } }
                },
                new
                {
                    type = "message",
                    content = new[]
                    {
                        new
                        {
                            text = note + " Other text without a citation.",
                            annotations = new[]
                            {
                                new { type = "url_citation", url = "https://green.example.org/", title = "Green Fund", start_index = 0, end_index = note.Length }
                            }
                        }
                    }
                }
            }
        });
        var option = Assert.Single(AzureFoundryPublicDiscovery.ParseOptions(document.RootElement, 2));
        Assert.Equal("https://green.example.org/", option.Url);
        Assert.Equal(note, option.ResearchNote);
    }
}
