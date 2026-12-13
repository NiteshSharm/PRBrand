using System.Net;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefScoutTests
{
    [Fact]
    public async Task Today_shows_current_scout_progress_without_page_text_or_stale_owner_details()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var queued = await founder.PostAsync<ChiefScoutRunDto>(path,
            new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
                IntelligenceRuntime.FixtureWebsiteUrl, 5, true), Guid.NewGuid());
        var initial = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns);
        Assert.Equal(queued.Id, initial.RunId);
        Assert.Equal("queued", initial.Status);
        Assert.Equal(0, initial.PagesFetched);
        Assert.Empty((await editor.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns);
        await using (var db = fixture.Db())
        {
            Assert.True(await new ChiefScoutService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true),
                new FixtureScoutPageReader(), fixture.Clock).ProcessOneAsync(CancellationToken.None));
        }
        var fetched = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}");
        var progress = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns);
        Assert.Equal("awaitingReview", progress.Status);
        Assert.Equal(4, progress.PagesFetched);
        Assert.Equal(4, progress.PagesToReview);
        Assert.Equal(0, progress.PagesAccepted);
        var root = Assert.Single(fetched.Pages, x => x.Url == IntelligenceRuntime.FixtureWebsiteUrl);
        _ = await founder.PostAsync<ChiefScoutRunDto>($"{path}/{queued.Id}/pages/{root.Id}/review",
            new ChiefScoutPageReviewRequest(root.Version, true), Guid.NewGuid());
        progress = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns);
        Assert.Equal(3, progress.PagesToReview);
        Assert.Equal(1, progress.PagesAccepted);
        await using (var db = fixture.Db())
        {
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                AccountId = DemoIds.Editor,
                CanRead = true,
                Version = 1
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(queued.Id,
            Assert.Single((await editor.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns).RunId);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Version++;
            await db.SaveChangesAsync();
        }
        var stale = Assert.Single((await editor.GetAsync<ChiefTodayDto>("/api/today")).ScoutRuns);
        Assert.Equal("invalidated", stale.Status);
        Assert.Null(stale.TargetName);
        Assert.Equal(0, stale.PagesFetched);
        Assert.Equal(0, stale.PagesAccepted);
    }

    [Fact]
    public async Task Selected_site_becomes_reviewable_pages_and_only_accepted_pages_make_a_card()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var request = new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
            IntelligenceRuntime.FixtureWebsiteUrl, 5, true);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{project.Id}/scout-runs"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { FetchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { SeedUrl = "https://localhost/private" }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        var key = Guid.NewGuid();
        var queued = await founder.PostAsync<ChiefScoutRunDto>(path, request, key);
        Assert.Equal(queued.Id, (await founder.PostAsync<ChiefScoutRunDto>(path, request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { TargetName = "Different target" }, key), HttpStatusCode.Conflict,
            "idempotencyConflict");
        Assert.Empty(queued.Pages);
        await using (var db = fixture.Db())
        {
            Assert.True(await new ChiefScoutService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true),
                new FixtureScoutPageReader(), fixture.Clock).ProcessOneAsync(CancellationToken.None));
        }
        var fetched = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}");
        Assert.Equal("awaitingReview", fetched.Status);
        Assert.Equal(4, fetched.Pages.Length);
        Assert.Null(fetched.Card);
        var root = Assert.Single(fetched.Pages, x => x.Url == IntelligenceRuntime.FixtureWebsiteUrl);
        Assert.Equal("pendingReview", root.Status);
        var reviewPath = $"{path}/{queued.Id}/pages/{root.Id}/review";
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefScoutPageReviewRequest(root.Version, true), Guid.NewGuid()), HttpStatusCode.NotFound);
        var reviewKey = Guid.NewGuid();
        var reviewed = await founder.PostAsync<ChiefScoutRunDto>(reviewPath,
            new ChiefScoutPageReviewRequest(root.Version, true), reviewKey);
        Assert.Equal(reviewed.Id, (await founder.PostAsync<ChiefScoutRunDto>(reviewPath,
            new ChiefScoutPageReviewRequest(root.Version, true), reviewKey)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, reviewPath,
            new ChiefScoutPageReviewRequest(root.Version, false), Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        Assert.NotNull(reviewed.Card);
        Assert.Contains("waste-to-energy", reviewed.Card.ActivityQuote);
        Assert.DoesNotContain(reviewed.Card.Routes, x => x.Kind == "email");
        var contact = Assert.Single(reviewed.Pages, x => x.Url == "https://fixtures.example.test/contact");
        reviewed = await founder.PostAsync<ChiefScoutRunDto>(
            $"{path}/{queued.Id}/pages/{contact.Id}/review",
            new ChiefScoutPageReviewRequest(contact.Version, true), Guid.NewGuid());
        Assert.Contains(reviewed.Card!.Routes, x =>
            x.Kind == "email" && x.Value == "mailto:invest@fixtures.example.test" &&
            x.PageId == contact.Id && x.PageSha256 == contact.Sha256);
        Assert.Equal("email", reviewed.Card.Routes[0].Kind);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Version++;
            await db.SaveChangesAsync();
        }
        var stale = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}");
        Assert.Equal("invalidated", stale.Status);
        Assert.Empty(stale.Pages);
        Assert.Null(stale.Card);
        using var deleted = await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{queued.Id}?expectedVersion={stale.Version}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, $"{path}/{queued.Id}"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path, request, key),
            HttpStatusCode.Conflict, "scoutDeleted");
        await using var check = fixture.Db();
        Assert.False(await check.ChiefScoutPages.AnyAsync(x => x.RunId == queued.Id));
    }

    [Fact]
    public async Task Deleting_a_scout_does_not_reset_project_account_or_host_rate_limits()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var request = new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
            IntelligenceRuntime.FixtureWebsiteUrl, 1, true);
        for (var i = 0; i < 10; i++)
        {
            var run = await founder.PostAsync<ChiefScoutRunDto>(path, request, Guid.NewGuid());
            using var deleted = await founder.SendAsync(HttpMethod.Delete,
                $"{path}/{run.Id}?expectedVersion={run.Version}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request, Guid.NewGuid()), HttpStatusCode.TooManyRequests, "scoutRateLimited");
        Assert.Empty(await founder.GetAsync<ChiefScoutRunDto[]>(path));
    }

    [Fact]
    public async Task Cancellation_and_revoke_regrant_fence_late_page_text()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var request = new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
            IntelligenceRuntime.FixtureWebsiteUrl, 4, true);
        var first = await founder.PostAsync<ChiefScoutRunDto>(path, request, Guid.NewGuid());
        var blocked = new BlockingReader();
        var work = ProcessAsync(fixture, blocked);
        await blocked.Entered;
        var running = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{first.Id}");
        Assert.Equal("fetching", running.Status);
        var cancelled = await founder.PostAsync<ChiefScoutRunDto>($"{path}/{first.Id}/cancel",
            new ChiefScoutVersionRequest(running.Version), Guid.NewGuid());
        blocked.Release();
        Assert.True(await work);
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Empty((await founder.GetAsync<ChiefScoutRunDto>($"{path}/{first.Id}")).Pages);

        var second = await founder.PostAsync<ChiefScoutRunDto>(path, request, Guid.NewGuid());
        var blockedAgain = new BlockingReader();
        work = ProcessAsync(fixture, blockedAgain);
        await blockedAgain.Entered;
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
            grant.Revoked = false;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        blockedAgain.Release();
        Assert.True(await work);
        var invalidated = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{second.Id}");
        Assert.Equal("invalidated", invalidated.Status);
        Assert.Empty(invalidated.Pages);
        Assert.Null(invalidated.Card);
    }

    [Fact]
    public async Task Forged_contact_with_unrelated_page_text_cannot_become_a_route()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var queued = await founder.PostAsync<ChiefScoutRunDto>(path,
            new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
                IntelligenceRuntime.FixtureWebsiteUrl, 1, true), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var reader = new ForgedContactReader();
            Assert.True(await new ChiefScoutService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), reader, fixture.Clock)
                .ProcessOneAsync(CancellationToken.None));
        }
        var failed = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}");
        Assert.Equal("failed", failed.Status);
        Assert.Null(failed.Card);
        Assert.DoesNotContain(failed.Pages.SelectMany(x => x.ContactLinks),
            x => x.Value.Contains("fabricated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Interrupted_fetch_fails_cleanly_and_can_retry_with_a_current_version()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = Path(project);
        var queued = await founder.PostAsync<ChiefScoutRunDto>(path,
            new ChiefScoutStartRequest(project.Version, "Synthetic Green Fund",
                IntelligenceRuntime.FixtureWebsiteUrl, 1, true), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var run = await db.ChiefScoutRuns.SingleAsync(x => x.Id == queued.Id);
            run.Status = "fetching";
            run.StartedAt = fixture.Clock.GetUtcNow().AddMinutes(-3);
            run.Attempts = 1;
            run.Version++;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.Db())
        {
            Assert.True(await new ChiefScoutService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true),
                new FixtureScoutPageReader(), fixture.Clock).ProcessOneAsync(CancellationToken.None));
        }
        var failed = await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}");
        Assert.Equal("failed", failed.Status);
        Assert.Equal("scoutFetchInterrupted", failed.ErrorCode);
        Assert.Empty(failed.Pages);
        var retried = await founder.PostAsync<ChiefScoutRunDto>($"{path}/{queued.Id}/retry",
            new ChiefScoutVersionRequest(failed.Version), Guid.NewGuid());
        Assert.Equal("queued", retried.Status);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/retry", new ChiefScoutVersionRequest(failed.Version)),
            HttpStatusCode.Conflict, "staleVersion");
        await using (var db = fixture.Db())
        {
            Assert.True(await new ChiefScoutService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true),
                new FixtureScoutPageReader(), fixture.Clock).ProcessOneAsync(CancellationToken.None));
        }
        Assert.Equal("awaitingReview", (await founder.GetAsync<ChiefScoutRunDto>($"{path}/{queued.Id}")).Status);
    }

    private static Task<bool> ProcessAsync(SqlApiFixture fixture, IScoutPageReader reader) => Task.Run(async () =>
    {
        await using var db = fixture.Db();
        return await new ChiefScoutService(db, new WorkspaceGate(db),
            IntelligenceRuntime.Select("deterministic", [], true), reader, fixture.Clock)
            .ProcessOneAsync(CancellationToken.None);
    });

    private sealed class BlockingReader : IScoutPageReader
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Entered => entered.Task;
        public void Release() => release.SetResult();
        public async Task<ScoutPageContent> ReadAsync(Uri url, string exactHost, CancellationToken ct)
        {
            entered.SetResult();
            await release.Task.WaitAsync(ct);
            return await new FixtureScoutPageReader().ReadAsync(url, exactHost, ct);
        }
    }

    private sealed class ForgedContactReader : IScoutPageReader
    {
        public Task<ScoutPageContent> ReadAsync(Uri url, string exactHost, CancellationToken ct) =>
            Task.FromResult(new ScoutPageContent(url.AbsoluteUri, "Synthetic fund",
                "A synthetic fund describes a clean-energy investment mandate.", [],
                [new ScoutPageLink("mailto:fabricated@fixtures.example.test", "Contact", "email")], []));
    }

    private static string Path(ChiefProjectDto project) =>
        $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/scout-runs";

    private static async Task<ChiefProjectDto> CreateProjectAsync(ApiClient founder)
    {
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Find funding for a synthetic clean energy venture.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        return Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
    }
}
