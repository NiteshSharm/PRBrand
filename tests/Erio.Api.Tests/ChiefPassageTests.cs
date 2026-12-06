using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Erio.Api.Auth;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefPassageTests
{
    private static async Task<(ChiefConversationDto Conversation, ChiefProjectDto[] Projects)> ProjectsAsync(ApiClient admin)
    {
        var org = await admin.PostAsync<OrganizationDto>("/api/organizations",
            new CreateOrganizationRequest("Passage test venture"));
        var second = await admin.PostAsync<WorkspaceDto>("/api/workspaces",
            new CreateWorkspaceRequest(org.Id, "Passage test workspace"));
        var first = await admin.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Two synthetic ventures need separate evidence.", true), Guid.NewGuid());
        var proposed = await admin.PostAsync<ChiefConversationDto>($"/api/chief/conversations/{first.Id}/turns",
            new ChiefTurnRequest(first.Version, "North venture\nSouth venture"), Guid.NewGuid());
        var candidates = proposed.Proposal!.Candidates;
        var committed = await admin.PostAsync<ChiefCommitDto>($"/api/chief/conversations/{first.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal.Revision,
                [new(candidates[0].Id, DemoIds.Workspace), new(candidates[1].Id, second.Id)]), Guid.NewGuid());
        return (proposed, committed.Projects);
    }

    private static async Task<ChiefSourceDto> UploadAsync(ApiClient owner, Guid conversationId, string text)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/chief/conversations/{conversationId}/sources");
        request.Headers.Add("X-CSRF-TOKEN", owner.Csrf);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(content, "file", "private.txt");
        request.Content = form;
        return await ApiClient.ReadAsync<ChiefSourceDto>(await owner.Http.SendAsync(request));
    }

    [Fact]
    public async Task Transfer_copies_only_selected_text_with_exact_provenance_and_rechecks_project_authority()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var (conversation, projects) = await ProjectsAsync(admin);
        var north = projects.Single(x => x.WorkspaceId == DemoIds.Workspace);
        var south = projects.Single(x => x.WorkspaceId != DemoIds.Workspace);
        Assert.All(projects, p => Assert.Equal(conversation.Id, p.SourceConversationId));
        const string privateText = "PREFIX PRIVATE. Selected evidence for North. SUFFIX PRIVATE.";
        const string selected = "Selected evidence for North.";
        var source = await UploadAsync(admin, conversation.Id, privateText);
        var offset = source.ExtractedText.IndexOf(selected, StringComparison.Ordinal);
        Assert.True(offset >= 0);
        var body = new ChiefProjectSourcePassageRequest(conversation.Id, source.Id, offset,
            selected.Length, source.Sha256);
        var path = $"/api/workspaces/{north.WorkspaceId}/projects/{north.Id}/source-passages";
        var key = Guid.NewGuid();
        var passage = await admin.PostAsync<ChiefProjectSourcePassageDto>(path, body, key);
        Assert.Equal(selected, passage.Text);
        Assert.True(passage.CanOpenSource);
        Assert.Equal(source.Id, passage.SourceId);
        Assert.Equal(source.Sha256, passage.SourceSha256);
        Assert.Equal(passage.Id, (await admin.PostAsync<ChiefProjectSourcePassageDto>(path, body, key)).Id);
        Assert.Equal(selected, Assert.Single(await admin.GetAsync<ChiefProjectSourcePassageDto[]>(path)).Text);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, path,
            body with { Length = body.Length - 1 }, key), HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, path,
            body with { ExpectedSourceSha256 = new string('A', 64) }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleSource");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, path, body, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get,
            $"/api/workspaces/{south.WorkspaceId}/projects/{north.Id}/source-passages"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{south.WorkspaceId}/projects/{south.Id}/source-passages",
            body with { ConversationId = Guid.NewGuid() }, Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var db = f.Db())
        {
            var stored = Assert.Single(await db.ChiefProjectSourcePassages.ToArrayAsync());
            Assert.Equal(selected, stored.Text);
            Assert.DoesNotContain("PREFIX PRIVATE", stored.Text);
            Assert.DoesNotContain("SUFFIX PRIVATE", stored.Text);
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == north.WorkspaceId &&
                x.ProjectId == north.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, path, body, key), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Deleting_private_source_erases_all_project_passages_and_blocks_replay()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var (conversation, projects) = await ProjectsAsync(admin);
        var north = projects.Single(x => x.WorkspaceId == DemoIds.Workspace);
        var south = projects.Single(x => x.WorkspaceId != DemoIds.Workspace);
        const string text = "Shared selected sentence. Additional private context.";
        var source = await UploadAsync(admin, conversation.Id, text);
        var selected = "Shared selected sentence.";
        var body = new ChiefProjectSourcePassageRequest(conversation.Id, source.Id, 0,
            selected.Length, source.Sha256);
        var northPath = $"/api/workspaces/{north.WorkspaceId}/projects/{north.Id}/source-passages";
        var southPath = $"/api/workspaces/{south.WorkspaceId}/projects/{south.Id}/source-passages";
        var key = Guid.NewGuid();
        await admin.PostAsync<ChiefProjectSourcePassageDto>(northPath, body, key);
        await admin.PostAsync<ChiefProjectSourcePassageDto>(southPath, body, Guid.NewGuid());
        await ApiClient.ReadAsync<object>(await admin.SendAsync(HttpMethod.Delete,
            $"/api/chief/conversations/{conversation.Id}/sources/{source.Id}"));
        Assert.Empty(await admin.GetAsync<ChiefProjectSourcePassageDto[]>(northPath));
        Assert.Empty(await admin.GetAsync<ChiefProjectSourcePassageDto[]>(southPath));
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, northPath, body, key), HttpStatusCode.NotFound);
        await using var db = f.Db();
        Assert.All(await db.ChiefProjectSourcePassages.ToArrayAsync(), p =>
        {
            Assert.Equal("", p.Text);
            Assert.True(string.IsNullOrWhiteSpace(p.SourceSha256));
            Assert.NotNull(p.DeletedAt);
        });
        Assert.Equal(2, await db.AuditEvents.CountAsync(x => x.Action == "chief.source.passage.revoked"));
    }

    [Fact]
    public async Task Concurrent_transfer_then_delete_cannot_leave_live_passage()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var firstClient = await f.LoginAsync(DemoIds.Admin);
        using var secondClient = await f.LoginAsync(DemoIds.Admin);
        var (conversation, projects) = await ProjectsAsync(firstClient);
        var project = projects.Single(x => x.WorkspaceId == DemoIds.Workspace);
        var source = await UploadAsync(firstClient, conversation.Id, "Race selected passage. Private remainder.");
        var body = new ChiefProjectSourcePassageRequest(conversation.Id, source.Id, 0,
            "Race selected passage.".Length, source.Sha256);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/source-passages";
        f.Barrier.Arm();
        try
        {
            var transfer = firstClient.PostAsync<ChiefProjectSourcePassageDto>(path, body, Guid.NewGuid());
            await f.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(10));
            var deletion = secondClient.SendAsync(HttpMethod.Delete,
                $"/api/chief/conversations/{conversation.Id}/sources/{source.Id}");
            await f.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(10));
            f.Barrier.Release();
            Assert.Equal("Race selected passage.", (await transfer).Text);
            await ApiClient.ReadAsync<object>(await deletion);
        }
        finally { f.Barrier.Release(); }
        Assert.Empty(await firstClient.GetAsync<ChiefProjectSourcePassageDto[]>(path));
        await using var db = f.Db();
        Assert.All(await db.ChiefProjectSourcePassages.ToArrayAsync(),
            passage => { Assert.NotNull(passage.DeletedAt); Assert.Equal("", passage.Text); });
    }
}
