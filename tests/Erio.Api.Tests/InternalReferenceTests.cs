using System.Net;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class InternalReferenceTests
{
    [Fact]
    public async Task Internal_export_rejects_an_oversized_library_instead_of_silently_truncating_it()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        await using (var db = fixture.Db())
        {
            db.Insights.AddRange(Enumerable.Range(0, 101).Select(index => new Insight
            {
                Id = Guid.NewGuid(),
                WorkspaceId = DemoIds.Workspace,
                ExecutiveId = DemoIds.Executive,
                Text = $"Private synthetic statement {index}.",
                Source = "Synthetic fixture",
                Speaker = "Synthetic executive",
                SourceDate = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            }));
            await db.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/library-export"), HttpStatusCode.Conflict, "libraryExportLimit");
    }

    [Fact]
    public async Task Internal_answers_and_exports_require_owner_or_explicit_private_reference_and_never_clear_material()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var outsider = await fixture.LoginAsync(DemoIds.Outsider);
        var insight = await owner.PostAsync<InsightDto>(SqlApiFixture.Scope + "/insights",
            new CreateInsightRequest("PRIVATE SYNTHETIC: I learned to test operational experiments before expanding them.",
                "Synthetic executive", "Private podcast preparation", "Synthetic interview",
                DateTimeOffset.UtcNow, "Operations"));
        var question = new InternalQueryRequest("What did you learn about operational experiments?");
        var answer = await owner.PostAsync<InternalAnswerDto>(SqlApiFixture.Scope + "/internal/query", question);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal(insight.Id, citation.InsightId);
        Assert.Contains("PRIVATE SYNTHETIC", citation.Text, StringComparison.Ordinal);
        Assert.Contains("Internal reference only", answer.Answer, StringComparison.Ordinal);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/query", question), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/library-export"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/query", question), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/query", question), HttpStatusCode.NotFound);
        var grants = await owner.GetAsync<PrivateAccessDto[]>(SqlApiFixture.Scope + "/private-access");
        var grant = grants.Single(item => item.AccountId == DemoIds.Editor);
        grant = await owner.PutAsync<PrivateAccessDto>(SqlApiFixture.Scope + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Editor, true, grant.Version));
        Assert.Single((await editor.PostAsync<InternalAnswerDto>(
            SqlApiFixture.Scope + "/internal/query", question)).Citations);
        var exported = await editor.PostAsync<InsightDto[]>(SqlApiFixture.Scope + "/internal/library-export", new { });
        Assert.Equal(insight.Id, Assert.Single(exported).Id);
        Assert.Empty(await editor.GetAsync<PublicExcerptDto[]>(SqlApiFixture.Scope + "/excerpts/eligible"));
        await owner.PutAsync<PrivateAccessDto>(SqlApiFixture.Scope + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Editor, false, grant.Version));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            SqlApiFixture.Scope + "/internal/query", question), HttpStatusCode.Forbidden);
        await using var db = fixture.Db();
        Assert.Empty(await db.ClearanceEvents.ToArrayAsync());
        Assert.Single(await db.AuditEvents.Where(a => a.Action == "knowledge.internalLibrary.export").ToArrayAsync());
    }
}
