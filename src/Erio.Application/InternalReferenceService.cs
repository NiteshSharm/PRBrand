using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    public Task<InternalAnswerDto> QueryInternalAsync(
        EditorialActor actor, Guid workspaceId, Guid executiveId, InternalQueryRequest request,
        CancellationToken cancellationToken) =>
        gate.RunAsync(actor.AccountId, workspaceId, executiveId, Capability.Private, async _ =>
        {
            Validation.Text(request.Question, "question", 2000);
            var terms = request.Question.Split(
                [' ', '\t', '\r', '\n', '?', '.', ',', ':', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(term => term.Length >= 3).Select(term => term.ToLowerInvariant())
                .Distinct(StringComparer.Ordinal).Take(20).ToArray();
            var library = await db.Insights.AsNoTracking().Where(insight =>
                    insight.WorkspaceId == workspaceId && insight.ExecutiveId == executiveId &&
                    insight.Status == "private")
                .OrderByDescending(insight => insight.CreatedAt).ThenBy(insight => insight.Id)
                .Take(100).ToArrayAsync(cancellationToken);
            var citations = library.Select(insight => new
                {
                    Insight = insight,
                    Rank = terms.Count(term =>
                        insight.Text.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        insight.Topic.Contains(term, StringComparison.OrdinalIgnoreCase))
                })
                .Where(match => match.Rank > 0).OrderByDescending(match => match.Rank)
                .ThenBy(match => match.Insight.Id).Take(5)
                .Select(match => new InternalCitationDto(match.Insight.Id, ReferenceExcerpt(match.Insight.Text, terms),
                    match.Insight.Source, match.Insight.Speaker)).ToArray();
            Audit(actor, workspaceId, executiveId, "knowledge.internalReference.read",
                "executive", executiveId);
            return new InternalAnswerDto(citations.Length == 0
                ? "No matching authorized excerpts were found in the 100 most recent current insights. Try specific topic words."
                : "Internal reference only. The linked firsthand excerpts match your topic words; they are not verified external facts or public clearance.",
                citations);
        }, cancellationToken);

    public Task<InsightDto[]> ExportInternalLibraryAsync(
        EditorialActor actor, Guid workspaceId, Guid executiveId, CancellationToken cancellationToken) =>
        gate.RunAsync(actor.AccountId, workspaceId, executiveId, Capability.Private, async _ =>
        {
            var insights = await db.Insights.AsNoTracking().Where(insight =>
                    insight.WorkspaceId == workspaceId && insight.ExecutiveId == executiveId &&
                    insight.Status == "private")
                .OrderByDescending(insight => insight.CreatedAt).ThenBy(insight => insight.Id)
                .Take(101).ToArrayAsync(cancellationToken);
            if (insights.Length > 100)
                throw EditorialException.Conflict("libraryExportLimit",
                    "This internal export is limited to 100 current insights. Ask for a scoped export rather than silently truncating the library.");
            Audit(actor, workspaceId, executiveId, "knowledge.internalLibrary.export",
                "executive", executiveId);
            return insights.Select(InsightDto).ToArray();
        }, cancellationToken);

    private static string ReferenceExcerpt(string text, IReadOnlyList<string> terms)
    {
        var firstMatch = terms.Select(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase))
            .Where(index => index >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Max(0, firstMatch - 120);
        if (start > 0 && char.IsLowSurrogate(text[start])) start--;
        var end = Math.Min(text.Length, start + 2000);
        if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
        return text[start..end];
    }
}
