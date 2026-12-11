using System.Net;
using System.Diagnostics;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Erio.Worker;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ProjectResearcherSliceTests
{
    [Fact]
    public async Task Sql_claim_cancel_source_revocation_and_forged_result_are_fenced()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Research a synthetic project.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>($"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic project"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]), Guid.NewGuid())).Projects);
        var root = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}";
        var website = await AcceptAsync(founder, root);
        ChiefResearchRunRequest Request(ChiefProjectWebsiteDto source) =>
            new(project.Version, "What services does the synthetic project provide?", 10, [new(source.Id, source.Version)]);
        var path = root + "/research-runs";
        var startKey = Guid.NewGuid();
        var queued = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), startKey);
        Assert.Equal(queued.Id, (await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), startKey)).Id);
        await using (var db = fixture.Db())
        {
            var source = await db.ChiefResearchRunSources.SingleAsync(x => x.RunId == queued.Id);
            Assert.Equal(website.Summary, source.SnapshotSummary);
            Assert.NotNull(source.SnapshotHash);
        }

        var blocked = new BlockingResearcher();
        var processing = ProcessAsync(fixture, blocked);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(await ProcessAsync(fixture, blocked));
        Assert.Equal(1, blocked.Calls);
        var running = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{queued.Id}");
        Assert.Equal("running", running.Status);
        var cancelKey = Guid.NewGuid();
        var cancelled = await founder.PostAsync<ChiefResearchRunDto>($"{path}/{queued.Id}/cancel",
            new ChiefResearchCancelRequest(running.Version), cancelKey);
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Equal(cancelled.Version, (await founder.PostAsync<ChiefResearchRunDto>($"{path}/{queued.Id}/cancel",
            new ChiefResearchCancelRequest(running.Version), cancelKey)).Version);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, $"{path}/{queued.Id}/cancel",
            new ChiefResearchCancelRequest(running.Version + 1), cancelKey), HttpStatusCode.Conflict, "idempotencyConflict");
        blocked.Release.TrySetResult();
        Assert.True(await processing);
        Assert.Null((await founder.GetAsync<ChiefResearchRunDto>($"{path}/{queued.Id}")).Artifact);

        var success = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        Assert.True(await ProcessAsync(fixture, new DeterministicProjectResearcher()));
        var finished = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{success.Id}");
        Assert.Equal("partial", finished.Status);
        Assert.NotNull(finished.Artifact);
        Assert.Equal(1, finished.Artifact.Attempt);
        Assert.Contains(Assert.Single(finished.Artifact.Citations).Quote, website.Summary, StringComparison.Ordinal);
        Assert.Equal(64, finished.Artifact.ContentHash.Length);
        Assert.Equal("pending", finished.ReviewStatus);

        var revoked = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        blocked = new BlockingResearcher();
        processing = ProcessAsync(fixture, blocked);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using (var response = await founder.SendAsync(HttpMethod.Delete,
            $"{root}/websites/{website.Id}?expectedVersion={website.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        blocked.Release.TrySetResult();
        Assert.True(await processing);
        var invalidated = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{revoked.Id}");
        Assert.Equal("invalidated", invalidated.Status);
        Assert.Null(invalidated.Artifact);
        await using (var db = fixture.Db())
        {
            Assert.Null((await db.ChiefResearchRuns.SingleAsync(x => x.Id == success.Id)).ArtifactJson);
            Assert.All(await db.ChiefResearchRunSources.Where(x => x.WebsiteId == website.Id).ToArrayAsync(),
                x => Assert.Null(x.SnapshotSummary));
        }

        website = await AcceptAsync(founder, root);
        var forged = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        Assert.True(await ProcessAsync(fixture, new ForgedResearcher()));
        var failed = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{forged.Id}");
        Assert.Equal("failed", failed.Status);
        Assert.Equal("researchInvalidOutput", failed.ErrorCode);
        Assert.Null(failed.Artifact);

        var permissionRace = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        blocked = new BlockingResearcher();
        processing = ProcessAsync(fixture, blocked);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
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
        blocked.Release.TrySetResult();
        Assert.True(await processing);
        var permissionInvalidated = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{permissionRace.Id}");
        Assert.Equal("invalidated", permissionInvalidated.Status);
        Assert.Null(permissionInvalidated.Artifact);

        var legacy = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var row = await db.ChiefResearchRuns.SingleAsync(x => x.Id == legacy.Id);
            var source = await db.ChiefResearchRunSources.SingleAsync(x => x.RunId == legacy.Id);
            row.Status = "running";
            row.Attempts = 1;
            source.SnapshotHash = null;
            source.SnapshotSummary = null;
            await db.SaveChangesAsync();
        }
        var neverCalled = new BlockingResearcher();
        Assert.True(await ProcessAsync(fixture, neverCalled));
        Assert.Equal(0, neverCalled.Calls);
        var legacyResult = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{legacy.Id}");
        Assert.Equal("invalidated", legacyResult.Status);
        Assert.Equal("researchSourceChanged", legacyResult.ErrorCode);
        Assert.Null(legacyResult.Artifact);

        var workerRun = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        var worker = await WorkerOnceAsync(fixture);
        Assert.True(worker.Exit == 0, worker.Output);
        var workerResult = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{workerRun.Id}");
        Assert.Equal("partial", workerResult.Status);
        Assert.NotNull(workerResult.Artifact);

        var sourceRace = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        blocked = new BlockingResearcher();
        processing = ProcessAsync(fixture, blocked);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await using (var db = fixture.Db())
        {
            var site = await db.ChiefProjectWebsites.SingleAsync(x => x.Id == website.Id);
            site.Version++;
            await db.SaveChangesAsync();
        }
        blocked.Release.TrySetResult();
        Assert.True(await processing);
        Assert.Equal("invalidated", (await founder.GetAsync<ChiefResearchRunDto>($"{path}/{sourceRace.Id}")).Status);
        await using (var db = fixture.Db())
        {
            var source = await db.ChiefResearchRunSources.SingleAsync(x => x.RunId == sourceRace.Id);
            Assert.Null(source.SnapshotSummary);
            Assert.Null((await db.ChiefResearchRuns.SingleAsync(x => x.Id == sourceRace.Id)).ArtifactJson);
        }

        website = website with { Version = website.Version + 1 };
        var providerFailure = await founder.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        Assert.True(await ProcessAsync(fixture, new FailingResearcher()));
        var failedProviderResult = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{providerFailure.Id}");
        Assert.Equal("failed", failedProviderResult.Status);
        Assert.Equal("researchFoundryTransportFailed", failedProviderResult.ErrorCode);
        Assert.Null(failedProviderResult.Artifact);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, $"{path}/{providerFailure.Id}/retry",
            new ChiefResearchRetryRequest(failedProviderResult.Version), Guid.NewGuid()),
            HttpStatusCode.Conflict, "researchNotRetryable");

        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        await using (var db = fixture.Db())
        {
            db.ChiefProjectGrants.Add(new ChiefProjectGrant
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                AccountId = DemoIds.Editor,
                CanRead = true,
                CanManage = true,
                CanExecute = true,
                Version = 1
            });
            await db.SaveChangesAsync();
        }
        var editorRun = await editor.PostAsync<ChiefResearchRunDto>(path, Request(website), Guid.NewGuid());
        Assert.True(await ProcessAsync(fixture, new DeterministicProjectResearcher()));
        Assert.NotNull((await editor.GetAsync<ChiefResearchRunDto>($"{path}/{editorRun.Id}")).Artifact);
        _ = await founder.PostAsync<ChiefProjectGrantDto>($"{root}/grants/{DemoIds.Editor}/revoke",
            new VersionRequest(1));
        Assert.Equal("invalidated", (await founder.GetAsync<ChiefResearchRunDto>($"{path}/{editorRun.Id}")).Status);
        await using (var db = fixture.Db())
        {
            Assert.Null((await db.ChiefResearchRuns.SingleAsync(x => x.Id == editorRun.Id)).ArtifactJson);
            Assert.Null((await db.ChiefResearchRunSources.SingleAsync(x => x.RunId == editorRun.Id)).SnapshotSummary);
        }

        var unrelatedProjectChange = await founder.PostAsync<ChiefResearchRunDto>(
            path, Request(website), Guid.NewGuid());
        blocked = new BlockingResearcher();
        processing = ProcessAsync(fixture, blocked);
        await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await using (var db = fixture.Db())
        {
            var changedProject = await db.ChiefProjects.SingleAsync(x => x.Id == project.Id);
            changedProject.Version++;
            await db.SaveChangesAsync();
        }
        blocked.Release.TrySetResult();
        Assert.True(await processing);
        var unaffected = await founder.GetAsync<ChiefResearchRunDto>(
            $"{path}/{unrelatedProjectChange.Id}");
        Assert.Equal("partial", unaffected.Status);
        Assert.NotNull(unaffected.Artifact);
    }

    private static async Task<ChiefProjectWebsiteDto> AcceptAsync(ApiClient client, string root)
    {
        var path = root + "/websites";
        var fetched = await client.PostAsync<ChiefProjectWebsiteDto>(path,
            new ChiefProjectWebsiteRequest(IntelligenceRuntime.FixtureWebsiteUrl, true), Guid.NewGuid());
        return await client.PostAsync<ChiefProjectWebsiteDto>($"{path}/{fetched.Id}/review",
            new ChiefProjectWebsiteReviewRequest(fetched.Version, true), Guid.NewGuid());
    }

    private static async Task<bool> ProcessAsync(SqlApiFixture fixture, IProjectResearcher researcher)
    {
        await using var db = fixture.Db();
        return await new ChiefResearchService(db, new WorkspaceGate(db),
            IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock, researcher)
            .ProcessOneAsync(CancellationToken.None);
    }

    private static async Task<(int Exit, string Output)> WorkerOnceAsync(SqlApiFixture fixture)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = CaptureTestOptions.ProjectRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(typeof(WorkerAssemblyMarker).Assembly.Location);
        start.ArgumentList.Add("--once");
        start.Environment["DOTNET_ENVIRONMENT"] = "Development";
        start.Environment["ConnectionStrings__Editorial"] = fixture.ConnectionString;
        start.Environment["Capture__InterviewProvider"] = "none";
        start.Environment["Capture__SpeechProvider"] = "none";
        start.Environment["Capture__AudioStore"] = "none";
        start.Environment["Capture__WorkQueue"] = "sql";
        start.Environment["Generation__Provider"] = "none";
        start.Environment["Intelligence__SourceMode"] = "deterministic";
        start.Environment["Research__Provider"] = "deterministic";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)); }
        catch { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); throw; }
        return (process.ExitCode, await stdout + await stderr);
    }

    private sealed class BlockingResearcher : IProjectResearcher
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public async Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return await new DeterministicProjectResearcher().ResearchAsync(input, cancellationToken);
        }
    }

    private sealed class ForgedResearcher : IProjectResearcher
    {
        public Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken cancellationToken) =>
            Task.FromResult(new ProjectResearchResult("Invented answer.",
                [new("Invented claim.", Guid.NewGuid(), 1, "Invented quote.")], [],
                "test", "test", "test"));
    }

    private sealed class FailingResearcher : IProjectResearcher
    {
        public Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken cancellationToken) =>
            throw new ProviderFailureException("researchFoundryTransportFailed", outcomeUncertain: true);
    }
}
