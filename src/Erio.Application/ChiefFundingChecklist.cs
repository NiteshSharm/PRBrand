using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

internal static partial class ChiefFundingChecklist
{
    internal const string SourceUrl = "https://www.ireda.in/IredaWebPortal/documents/loan-products/forms/checklist-cbg.pdf";
    private const string FormsUrl = "https://www.ireda.in/IredaWebPortal/loan-products/forms";
    // Numbered summaries of IREDA's indicative checklist, checked on 2026-12-13.
    // Used when a saved brief predates retrieval or the publisher cannot be reached.
    private static readonly string[] PublishedSummary =
    [
        "Project allotment letter of intent or award.",
        "Concession agreement, where one applies.",
        "Feedstock agreements and details of collection and processing.",
        "Techno-economic valuation from an eligible empanelled firm, with the cost basis and a feedstock resource assessment.",
        "Offtake agreements or arrangements, with the buyer's annual reports for the past three years.",
        "Land sale or lease deed, plus a project layout or site plan.",
        "Regulatory and statutory clearances applicable at the current stage of the project.",
        "Equipment manufacturer and EPC contractor details, agreements and plant or machinery quotes.",
        "Plant process flow and implementation schedule or PERT chart.",
        "In-house or outsourced delivery plan, including relevant tenders, agreements and contractor or supplier profiles.",
        "Technology partner and the arrangements for converting waste into the end product.",
        "Three years of audited annual reports for the applicant, promoter companies and guarantor companies, as relevant.",
        "Provisional financial statements if the most recent audited statements are over six months old.",
        "CA-certified director, promoter or guarantor net-worth certificates in IREDA's format, with property valuation where applicable.",
        "External credit rating, if available.",
        "Applicant's statutory auditor certificate for the source of promoter funds, with supporting records.",
        "IREDA-format certificates and undertakings to accompany the loan application.",
        "Details of the promoters' existing businesses, if applicable."
    ];

    // Phrases identify references worth reviewing. They do not prove that a
    // document exists, is signed, or satisfies IREDA.
    private static readonly string[][] EvidenceTerms =
    [
        ["letter of intent", "letter of award", "allotment letter"],
        ["concession agreement"],
        ["feedstock agreement", "raw material agreement", "feedstock supply contract"],
        ["techno-economic valuation", "tev study", "tev report"],
        ["offtake agreement", "off-take agreement", "offtake contract"],
        ["lease deed", "sale deed", "land title", "site layout"],
        ["consent to establish", "pollution control board", "environmental clearance", "statutory approval"],
        ["epc agreement", "epc contractor", "oem quotation"],
        ["process flow diagram", "implementation schedule", "pert chart"],
        ["procurement plan", "tender documents", "outsourcing agreement"],
        ["technology partner", "technology license", "technology licensing"],
        ["audited financial statement", "audited annual report", "auditor's report"],
        ["provisional financial statement", "interim financial statement"],
        ["net worth certificate", "networth certificate", "property valuation report"],
        ["external credit rating", "credit rating letter"],
        ["source of promoter contribution", "promoter contribution certificate", "source of promoters' contribution"],
        ["ireda format", "ireda undertaking"],
        ["existing business of the promoter", "promoter company profile"]
    ];

    internal static bool AppliesTo(FundingResearchInput input)
    {
        if (!Uri.TryCreate(input.OptionUrl, UriKind.Absolute, out var url) ||
            url.IdnHost is not ("ireda.in" or "www.ireda.in")) return false;
        var path = url.AbsolutePath;
        return path.Equals("/IredaWebPortal/documents/loan-products/schemes/scheme-20.pdf", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/IredaWebPortal/loan-products/sectors/cbg", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/IredaWebPortal/documents/loan-products/financing-norms", StringComparison.OrdinalIgnoreCase) &&
            (input.OptionName.Contains("CBG", StringComparison.OrdinalIgnoreCase) ||
                input.OptionName.Contains("biogas", StringComparison.OrdinalIgnoreCase));
    }

    internal static async Task<FundingChecklistSnapshot?> ReadAsync(
        IPublicFundingPdfReader reader, TimeProvider clock, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var bytes = await reader.ReadAsync(new Uri(SourceUrl), timeout.Token);
            var (_, _, text) = ChiefDocumentExtractor.Extract("checklist-cbg.pdf", "application/pdf", bytes);
            var rows = Parse(text);
            return rows is null ? null : new(clock.GetUtcNow(), Convert.ToHexStringLower(SHA256.HashData(bytes)), rows);
        }
        catch (Exception ex) when (ex is EditorialException or ProviderFailureException or
            ProviderOutputException or HttpRequestException or IOException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static string[]? Parse(string text)
    {
        var heading = ChecklistHeading().Match(text);
        if (!heading.Success) return null;
        var entries = NumberedItem().Matches(text, heading.Index + heading.Length);
        if (entries.Count != EvidenceTerms.Length) return null;
        var rows = new string[entries.Count];
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Groups[1].Value != (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
                return null;
            var start = entry.Index + entry.Length;
            var end = index + 1 == entries.Count ? text.Length : entries[index + 1].Index;
            rows[index] = Whitespace().Replace(text[start..end].Trim(), " ");
            if (rows[index].Length is < 8 or > 600 || rows[index].Any(char.IsControl)) return null;
        }
        return rows;
    }

    internal static async Task<ChiefFundingChecklistDto> CompareAsync(EditorialDbContext db, Guid workspaceId,
        Guid projectId, FundingChecklistSnapshot? checklist, CancellationToken ct)
    {
        var passages = await (from passage in db.ChiefProjectSourcePassages.AsNoTracking()
                              join source in db.ChiefSources.AsNoTracking() on passage.SourceId equals source.Id
                              where passage.WorkspaceId == workspaceId && passage.ProjectId == projectId &&
                                  passage.DeletedAt == null && source.DeletedAt == null && passage.SourceSha256 == source.Sha256
                              orderby passage.CreatedAt descending, passage.Id
                              select new { passage.Id, passage.Text }).Take(100).ToArrayAsync(ct);
        var rows = (checklist?.Rows ?? PublishedSummary).Select((requirement, index) =>
        {
            var match = passages.FirstOrDefault(p => FindTerm(p.Text, EvidenceTerms[index]) >= 0);
            if (match is null)
                return new ChiefFundingChecklistItemDto(index + 1, requirement, IsConditional(index + 1),
                    "noEvidence", null, null);
            var offset = FindTerm(match.Text, EvidenceTerms[index]);
            var start = Math.Max(0, offset - 45);
            if (char.IsLowSurrogate(match.Text[start])) start--;
            var end = Math.Min(match.Text.Length, start + 210);
            if (char.IsHighSurrogate(match.Text[end - 1])) end--;
            return new ChiefFundingChecklistItemDto(index + 1, requirement, IsConditional(index + 1),
                "possibleEvidence", match.Id, match.Text[start..end].Trim());
        }).ToArray();
        return new(SourceUrl, FormsUrl, checklist is null ? "publishedSummary" : "retrieved",
            checklist?.RetrievedAt, checklist?.SourceSha256, passages.Length, rows);
    }

    private static int FindTerm(string text, string[] terms) =>
        terms.Select(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase))
            .Where(offset => offset >= 0).DefaultIfEmpty(-1).Min();

    private static bool IsConditional(int number) => number is 2 or 7 or 13 or 14 or 15 or 18;

    internal static ChiefFundingInvestorRouteDto[] InvestorRoutes() =>
    [
        new("SBI Ventures · Neev II", "Suken Shah or the Neev II investment team",
            "SBI Ventures lists Suken Shah as a principal investment officer for the Neev Fund.",
            "https://sbiventures.co.in/about-us/our-people/", "contact@sbiventures.co.in",
            "https://sbiventures.co.in/contact-us/"),
        new("Eversource Capital", "Khushboo Shahani or the resource efficiency investment team",
            "Eversource lists Khushboo Shahani as an executive director investing in resource efficiency and circular economy.",
            "https://eversourcecapital.com/team/", "contact@eversourcecapital.com",
            "https://eversourcecapital.com/contact-us/")
    ];

    [GeneratedRegex(@"(?im)^\s*checklist\s*[-–—]\s*CBG\b")]
    private static partial Regex ChecklistHeading();

    [GeneratedRegex(@"(?m)^\s*(\d{1,2})\.\s*")]
    private static partial Regex NumberedItem();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

internal sealed record FundingChecklistSnapshot(DateTimeOffset RetrievedAt, string SourceSha256, string[] Rows);
