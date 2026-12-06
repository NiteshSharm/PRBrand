using System.Net;
using Erio.Api.Auth;
using Erio.Application.Intelligence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefWebsiteTests
{
    private sealed class CountingReader : ICuratedFeedReader
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            return new FixtureFeedReader().ReadAsync(source, publisher, ct);
        }
    }

    [Fact]
    public async Task Intake_url_is_inert_until_owner_fetches_reviews_and_selects_exact_planning_passage()
    {
        var reader = new CountingReader();
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: options =>
        {
            options.Configuration["Intelligence:SourceMode"] = "deterministic";
            options.FeedReader = reader;
        });
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var other = await fixture.LoginAsync(DemoIds.Editor);
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest($"Please use {IntelligenceRuntime.FixtureWebsiteUrl} as a reference.", false), Guid.NewGuid());
        Assert.Equal(0, reader.Calls);
        var path = $"/api/chief/conversations/{conversation.Id}/websites";
        var body = new ChiefConversationWebsiteRequest(IntelligenceRuntime.FixtureWebsiteUrl, true);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Post, path, body, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { FetchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { Url = "https://unapproved.example.test/" }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        Assert.Equal(0, reader.Calls);

        var key = Guid.NewGuid();
        var website = await founder.PostAsync<ChiefConversationWebsiteDto>(path, body, key);
        Assert.Equal("pendingReview", website.Status);
        Assert.Contains("This synthetic website", website.Text);
        Assert.Null(website.SourceId);
        Assert.Empty(await founder.GetAsync<ChiefSourceSummaryDto[]>(
            $"/api/chief/conversations/{conversation.Id}/sources"));
        Assert.Equal(website.Id, (await founder.PostAsync<ChiefConversationWebsiteDto>(path, body, key)).Id);
        Assert.Equal(1, reader.Calls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { Url = IntelligenceRuntime.FixtureUrl }, key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        var reviewPath = $"{path}/{website.Id}/review";
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefConversationWebsiteReviewRequest(website.Version, true), Guid.NewGuid()),
            HttpStatusCode.NotFound);
        var reviewKey = Guid.NewGuid();
        var accepted = await founder.PostAsync<ChiefConversationWebsiteDto>(reviewPath,
            new ChiefConversationWebsiteReviewRequest(website.Version, true), reviewKey);
        Assert.Equal("accepted", accepted.Status);
        Assert.Empty(accepted.Text);
        Assert.NotNull(accepted.SourceId);
        Assert.Equal(accepted.SourceId, (await founder.PostAsync<ChiefConversationWebsiteDto>(reviewPath,
            new ChiefConversationWebsiteReviewRequest(website.Version, true), reviewKey)).SourceId);
        var source = await founder.GetAsync<ChiefSourceDto>(
            $"/api/chief/conversations/{conversation.Id}/sources/{accepted.SourceId}");
        Assert.Equal("website", source.Origin);
        Assert.Equal(IntelligenceRuntime.FixtureWebsiteUrl, source.ProviderResourceId);
        Assert.Equal("This synthetic website describes a venture building practical services for its customers.",
            source.ExtractedText);

        var passage = await founder.PostAsync<ChiefPlanningPassageDto>(
            $"/api/chief/conversations/{conversation.Id}/planning-passages",
            new ChiefPlanningPassageRequest(conversation.Version, source.Id, 0,
                source.ExtractedText.Length, source.Sha256, true), Guid.NewGuid());
        Assert.Equal("website", passage.SourceOrigin);
        Assert.Equal("website", Assert.Single(await founder.GetAsync<ChiefPlanningPassageDto[]>(
            $"/api/chief/conversations/{conversation.Id}/planning-passages")).SourceOrigin);
        conversation = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{conversation.Id}/plan", new ChiefPlanRequest(true));
        conversation = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{conversation.Id}/turns",
            new ChiefTurnRequest(conversation.Version, "Synthetic venture"), Guid.NewGuid());
        Assert.Equal([passage.Id], conversation.Proposal!.InputManifest!.PassageIds);
        Assert.Contains(conversation.Proposal.Candidates[0].Context, x =>
            x.Provenance == "selectedSource" && x.PlanningPassageId == passage.Id);
        var mapping = new ChiefProjectMappingDto(conversation.Proposal.Candidates[0].Id, DemoIds.Workspace);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{conversation.Id}/commit",
            new ChiefCommitRequest(conversation.Version, conversation.Proposal.Revision, [mapping]), Guid.NewGuid()),
            HttpStatusCode.BadRequest);
        var committed = await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{conversation.Id}/commit",
            new ChiefCommitRequest(conversation.Version, conversation.Proposal.Revision,
                [mapping with { AcknowledgedPlanningPassageIds = [passage.Id] }]), Guid.NewGuid());
        Assert.Single(committed.Projects);
        await ApiClient.ReadAsync<object>(await founder.SendAsync(HttpMethod.Delete,
            $"/api/chief/conversations/{conversation.Id}/sources/{source.Id}"));
        var redacted = Assert.Single(await founder.GetAsync<ChiefConversationWebsiteDto[]>(path));
        Assert.Equal("sourceDeleted", redacted.Status);
        Assert.Empty(redacted.Url);
        Assert.Empty(redacted.Text);
        Assert.Equal("sourceRevoked", (await founder.GetAsync<ChiefProjectDto>(
            $"/api/workspaces/{DemoIds.Workspace}/projects/{committed.Projects[0].Id}")).Status);
    }

    [Fact]
    public async Task Website_reference_requires_project_authority_approved_host_and_explicit_review()
    {
        var reader = new CountingReader();
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: options =>
        {
            options.Configuration["Intelligence:SourceMode"] = "deterministic";
            options.FeedReader = reader;
        });
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Review a website for a synthetic venture.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var body = new ChiefProjectWebsiteRequest(IntelligenceRuntime.FixtureWebsiteUrl, true);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, body, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path,
            body with { Url = "https://unapproved.example.test/" }, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { FetchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { Url = "https://unapproved.example.test/" }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        Assert.Equal(0, reader.Calls);
        await using (var before = fixture.Db()) Assert.Empty(await before.ChiefProjectWebsites.ToArrayAsync());

        var key = Guid.NewGuid();
        var website = await founder.PostAsync<ChiefProjectWebsiteDto>(path, body, key);
        Assert.Equal("pendingReview", website.Status);
        Assert.Contains("founder website", website.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("websitePageRequiresReview", website.Warnings);
        Assert.Equal(website.Id, (await founder.PostAsync<ChiefProjectWebsiteDto>(path, body, key)).Id);
        Assert.Equal(1, reader.Calls);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            body with { Url = IntelligenceRuntime.FixtureUrl }, key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        Assert.Equal(website.Id, Assert.Single(await founder.GetAsync<ChiefProjectWebsiteDto[]>(path)).Id);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);

        var reviewPath = $"{path}/{website.Id}/review";
        var reviewKey = Guid.NewGuid();
        var accepted = await founder.PostAsync<ChiefProjectWebsiteDto>(reviewPath,
            new ChiefProjectWebsiteReviewRequest(website.Version, true), reviewKey);
        Assert.Equal("accepted", accepted.Status);
        Assert.Equal(accepted.Id, (await founder.PostAsync<ChiefProjectWebsiteDto>(reviewPath,
            new ChiefProjectWebsiteReviewRequest(website.Version, true), reviewKey)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefProjectWebsiteReviewRequest(website.Version, false), reviewKey),
            HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefProjectWebsiteReviewRequest(website.Version, false), Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefProjectWebsiteReviewRequest(accepted.Version, false), Guid.NewGuid()),
            HttpStatusCode.NotFound);
        var removePath = $"{path}/{website.Id}?expectedVersion={accepted.Version}";
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Delete, removePath),
            HttpStatusCode.NotFound);
        using (var removed = await founder.SendAsync(HttpMethod.Delete, removePath))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using (var replay = await founder.SendAsync(HttpMethod.Delete, removePath))
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Empty(await founder.GetAsync<ChiefProjectWebsiteDto[]>(path));
        var feed = await founder.PostAsync<ChiefProjectWebsiteDto>(path,
            new ChiefProjectWebsiteRequest(IntelligenceRuntime.FixtureUrl, true), Guid.NewGuid());
        Assert.Equal("failed", feed.Status);
        Assert.Equal("websitePageRequired", feed.ErrorCode);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{feed.Id}/review",
            new ChiefProjectWebsiteReviewRequest(feed.Version, true), Guid.NewGuid()),
            HttpStatusCode.Conflict, "websiteState");
        await using var after = fixture.Db();
        var stored = Assert.Single(await after.ChiefProjectWebsites.Where(x => x.Id == website.Id).ToArrayAsync());
        Assert.Equal("removed", stored.Status);
        Assert.Empty(stored.Url);
        Assert.Empty(stored.Summary);
        Assert.All(await after.AuditEvents.Where(x => x.ResourceType == "chiefProjectWebsite").ToArrayAsync(),
            x => Assert.StartsWith("chief.website.", x.Action, StringComparison.Ordinal));
    }
}
