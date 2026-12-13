using System.Text.Json;
using Erio.Providers;
using Xunit;

namespace Erio.Providers.Tests;

public sealed class PublicDiscoveryOptionsTests
{
    [Fact]
    public void Financing_only_includes_recognized_lines_with_inline_citations()
    {
        const string eligibility = "ELIGIBILITY: The scheme requires an active permit.";
        const string uncited = "DOCUMENTS: A report would be useful.";
        const string investor = "EQUITY | Green Fund invests in clean energy assets.";
        const string terms = "https://lender.example.org/terms.pdf";
        const string termsCitation = terms + "%3Bjsessionid%3D743A88778A3438570E81CB6583291478";
        const string mandate = "https://green.example.org/mandate";
        var firstLine = eligibility + $" ([Lender]({termsCitation}))";
        var prefix = firstLine + "\n" + uncited + "\n";
        var output = prefix + investor + $" ([Green Fund]({mandate}))";
        using var document = JsonSerializer.SerializeToDocument(new
        {
            output = new object[]
            {
                new
                {
                    type = "web_search_call",
                    status = "completed",
                    action = new { sources = new[] { new { url = "https://irrelevant.example.org/" } } }
                },
                new
                {
                    type = "message",
                    content = new[]
                    {
                        new
                        {
                            text = output,
                            annotations = new[]
                            {
                                new { type = "url_citation", url = termsCitation, title = "Lender terms",
                                    start_index = eligibility.Length + 1, end_index = firstLine.Length },
                                new { type = "url_citation", url = mandate, title = "Green Fund",
                                    start_index = prefix.Length + investor.Length + 1, end_index = output.Length }
                            }
                        }
                    }
                }
            }
        });
        var findings = AzureFoundryPublicDiscovery.ParseFundingFindings(document.RootElement);
        Assert.Collection(findings,
            x => { Assert.Equal("eligibility", x.Section); Assert.Equal(terms, x.SourceUrl); },
            x => { Assert.Equal("equity", x.Section); Assert.Equal(mandate, x.SourceUrl); });
    }

    [Fact]
    public void A_long_live_style_explanation_retains_its_name_and_a_bounded_preview()
    {
        const string url = "https://funding.example.org/project-finance.pdf";
        const string name = "Synthetic lender project finance";
        var note = name + " — The option serves new plants. " +
            string.Join(" ", Enumerable.Repeat("Review the published conditions before using this route.", 10));
        var output = note + $" ([funding.example.org]({url}))";
        using var document = JsonSerializer.SerializeToDocument(new
        {
            output = new object[]
            {
                new { type = "web_search_call", status = "completed" },
                new
                {
                    type = "message",
                    content = new[]
                    {
                        new
                        {
                            text = output,
                            annotations = new[]
                            {
                                new { type = "url_citation", url, title = "Synthetic \u0012 PDF title", start_index = note.Length + 1, end_index = output.Length }
                            }
                        }
                    }
                }
            }
        });
        var option = Assert.Single(AzureFoundryPublicDiscovery.ParseOptions(document.RootElement, 5));
        Assert.Equal(name, option.Title);
        Assert.Equal(url, option.Url);
        Assert.StartsWith(name + " — The option serves new plants.", option.ResearchNote);
        Assert.EndsWith("…", option.ResearchNote);
        Assert.InRange(option.ResearchNote!.Length, 1, 400);
        Assert.DoesNotContain("https://", option.ResearchNote);
    }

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
