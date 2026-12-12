using System.Data.Common;
using System.Net;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefResearchTests
{
    [Fact]
    public async Task Today_shows_only_current_authorized_research_status_and_preview()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Find synthetic funding evidence.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var websitePath = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var website = await AcceptWebsiteAsync(founder, websitePath);
        var researchPath = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/research-runs";
        var queued = await founder.PostAsync<ChiefResearchRunDto>(researchPath,
            new ChiefResearchRunRequest(project.Version,
                "What does this synthetic venture offer customers?", 10,
                [new(website.Id, website.Version)]), Guid.NewGuid());

        var initialToday = await founder.GetAsync<ChiefTodayDto>("/api/today");
        var initial = Assert.Single(initialToday.ResearchRuns);
        Assert.Equal(queued.Id, initial.RunId);
        Assert.Equal(project.Id, initial.ProjectId);
        Assert.Equal(project.WorkspaceId, initial.WorkspaceId);
        Assert.Equal("queued", initial.Status);
        Assert.Null(initial.AnswerPreview);
        Assert.Empty((await editor.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns);

        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock,
                new RelevantResearcher());
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
        }
        var finished = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns);
        Assert.Equal(queued.Id, finished.RunId);
        Assert.Contains(finished.Status, new[] { "completed", "partial" });
        Assert.Equal(1, finished.Attempts);
        Assert.False(string.IsNullOrWhiteSpace(finished.AnswerPreview));
        Assert.True(finished.AnswerPreview!.Length <= 180);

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
            Assert.Single((await editor.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns).RunId);

        // A changed accepted source must fence the preview even before a
        // background cleanup job has invalidated the stored run.
        await using (var db = fixture.Db())
        {
            var site = await db.ChiefProjectWebsites.SingleAsync(x => x.Id == website.Id);
            site.Summary += " Changed source text.";
            await db.SaveChangesAsync();
        }
        var stale = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns);
        Assert.Equal("invalidated", stale.Status);
        Assert.Null(stale.AnswerPreview);
        var latest = await founder.PostAsync<ChiefResearchRunDto>(researchPath,
            new ChiefResearchRunRequest(project.Version,
                "What changed in this synthetic venture source?", 10,
                [new(website.Id, website.Version)]), Guid.NewGuid());
        var cancelled = await founder.PostAsync<ChiefResearchRunDto>(
            $"{researchPath}/{latest.Id}/cancel",
            new ChiefResearchCancelRequest(latest.Version), Guid.NewGuid());
        var latestToday = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns);
        Assert.Equal(cancelled.Id, latestToday.RunId);
        Assert.Equal("cancelled", latestToday.Status);
        Assert.Null(latestToday.AnswerPreview);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x =>
                x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id &&
                x.AccountId == DemoIds.Editor);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        Assert.Empty((await editor.GetAsync<ChiefTodayDto>("/api/today")).ResearchRuns);
    }

    [Fact]
    public async Task Deleting_a_running_research_run_removes_findings_and_blocks_worker()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Delete synthetic research.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var websitePath = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var first = await AcceptWebsiteAsync(founder, websitePath);
        var second = await AcceptWebsiteAsync(founder, websitePath);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/research-runs";
        var creationKey = Guid.NewGuid();
        var creationRequest = new ChiefResearchRunRequest(project.Version,
            "Which venture serves customers with practical services and DELETE-SECRET-QUESTION?", 10,
            [new(first.Id, first.Version), new(second.Id, second.Version)]);
        var run = await founder.PostAsync<ChiefResearchRunDto>(path,
            creationRequest, creationKey);
        var blocking = new BlockingResearcher();
        await using var activeDb = fixture.Db();
        var activeWork = new ChiefResearchService(activeDb, new WorkspaceGate(activeDb),
            IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock, blocking)
            .ProcessOneAsync(CancellationToken.None);
        await blocking.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var running = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{run.Id}");
        Assert.Equal("running", running.Status);
        await using (var db = fixture.Db())
        {
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                AccountId = DemoIds.Editor,
                CanRead = true,
                CanManage = false,
                Version = 1
            });
            var otherProjectId = Guid.NewGuid();
            db.ChiefProjects.Add(new()
            {
                Id = otherProjectId,
                WorkspaceId = project.WorkspaceId,
                SourceConversationId = started.Id,
                CreatedByAccountId = DemoIds.Admin,
                Title = "Other synthetic project",
                Outcome = "Different project",
                CreatedAt = fixture.Clock.GetUtcNow(),
                Version = 1
            });
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = otherProjectId,
                AccountId = DemoIds.Admin,
                CanRead = true,
                CanManage = true,
                Version = 1
            });
            await db.SaveChangesAsync();
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Delete,
                $"/api/workspaces/{project.WorkspaceId}/projects/{otherProjectId}/research-runs/{run.Id}?expectedVersion={running.Version}"),
                HttpStatusCode.NotFound);
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{run.Id}?expectedVersion={running.Version}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{run.Id}?expectedVersion={running.Version - 1}"),
            HttpStatusCode.Conflict, "staleVersion");
        await using (var db = fixture.Db())
        {
            var editorGrant = await db.ChiefProjectGrants.SingleAsync(x =>
                x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id &&
                x.AccountId == DemoIds.Editor);
            editorGrant.CanManage = true;
            editorGrant.CanExecute = true;
            editorGrant.Version++;
            await db.SaveChangesAsync();
        }
        using (var deleted = await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{run.Id}?expectedVersion={running.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        blocking.Release.TrySetResult();
        Assert.True(await activeWork);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{run.Id}?expectedVersion={running.Version}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, $"{path}/{run.Id}"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            creationRequest, creationKey), HttpStatusCode.Conflict, "researchDeleted");
        await using (var db = fixture.Db())
        {
            Assert.False(await db.ChiefResearchRuns.AnyAsync(x => x.Id == run.Id));
            Assert.False(await db.ChiefResearchRunSources.AnyAsync(x => x.RunId == run.Id));
            var auditEvents = await db.AuditEvents.ToArrayAsync();
            Assert.DoesNotContain(auditEvents, x => x.ResourceId == run.Id &&
                x.Action == "chief.research.deletedKey");
            Assert.Contains(auditEvents, x =>
                x.ResourceId == run.Id && x.ActorId == DemoIds.Editor &&
                x.Action == "chief.research.deleted");
            var tombstone = Assert.Single(auditEvents, x =>
                x.ResourceId == creationKey && x.Action == "chief.research.deletedKey");
            Assert.Equal(DemoIds.Editor, tombstone.ActorId);
            Assert.Equal(DemoIds.Admin, tombstone.SubjectAccountId);
            Assert.DoesNotContain("DELETE-SECRET-QUESTION", System.Text.Json.JsonSerializer.Serialize(auditEvents));
            var otherProjectId = Guid.NewGuid();
            db.Memberships.Add(new Membership
            {
                WorkspaceId = DemoIds.OtherWorkspace,
                AccountId = DemoIds.Admin,
                Admin = true
            });
            db.ChiefProjects.Add(new ChiefProject
            {
                Id = otherProjectId,
                WorkspaceId = DemoIds.OtherWorkspace,
                SourceConversationId = started.Id,
                CreatedByAccountId = DemoIds.Admin,
                Title = "Other synthetic project",
                Outcome = "A separate workspace goal",
                CreatedAt = fixture.Clock.GetUtcNow()
            });
            db.ChiefProjectGrants.Add(new ChiefProjectGrant
            {
                WorkspaceId = DemoIds.OtherWorkspace,
                ProjectId = otherProjectId,
                AccountId = DemoIds.Admin,
                CanRead = true,
                CanManage = true,
                CanExecute = true,
                Version = 1
            });
            db.Memberships.Add(new Membership
            {
                WorkspaceId = DemoIds.OtherWorkspace,
                AccountId = DemoIds.Editor
            });
            db.ChiefProjectGrants.Add(new ChiefProjectGrant
            {
                WorkspaceId = DemoIds.OtherWorkspace,
                ProjectId = otherProjectId,
                AccountId = DemoIds.Editor,
                CanRead = true,
                CanManage = true,
                CanExecute = true,
                Version = 1
            });
            var legacyKey = Guid.NewGuid();
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = project.WorkspaceId,
                ActorId = DemoIds.Editor,
                Action = "chief.research.deletedKey",
                ResourceType = "chiefResearchRunKey",
                ResourceId = legacyKey,
                At = fixture.Clock.GetUtcNow()
            });
            await db.SaveChangesAsync();
            var otherPath = $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{otherProjectId}/research-runs";
            var otherWebsite = await AcceptWebsiteAsync(founder,
                $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{otherProjectId}/websites");
            var otherRequest = creationRequest with
            {
                ExpectedProjectVersion = 1,
                Sources = [new(otherWebsite.Id, otherWebsite.Version)]
            };
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, creationKey),
                HttpStatusCode.Conflict, "researchDeleted");
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
                path, creationRequest, legacyKey),
                HttpStatusCode.Conflict, "researchDeleted");
            var editorRun = await editor.PostAsync<ChiefResearchRunDto>(
                otherPath, otherRequest, creationKey);
            using (var deletedEditorRun = await editor.SendAsync(HttpMethod.Delete,
                $"{otherPath}/{editorRun.Id}?expectedVersion={editorRun.Version}"))
                Assert.Equal(HttpStatusCode.NoContent, deletedEditorRun.StatusCode);
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, legacyKey),
                HttpStatusCode.Conflict, "researchDeleted");
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, legacyKey),
                HttpStatusCode.Conflict, "researchDeleted");
            var raceKey = Guid.NewGuid();
            var raceRun = await founder.PostAsync<ChiefResearchRunDto>(path, creationRequest, raceKey);
            fixture.Barrier.ArmIdempotencyLock();
            var deleteRace = editor.SendAsync(HttpMethod.Delete,
                $"{path}/{raceRun.Id}?expectedVersion={raceRun.Version}");
            var holder = await fixture.Barrier.FirstIdempotencyHeld.WaitAsync(TimeSpan.FromSeconds(15));
            var createRace = founder.SendAsync(HttpMethod.Post, otherPath, creationRequest, raceKey);
            var waiter = await fixture.Barrier.SecondIdempotencyExecuting.WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
                await fixture.WaitForSqlLockBlockAsync(holder, waiter);
                Assert.False(createRace.IsCompleted);
            }
            finally { fixture.Barrier.Release(); }
            using (var deletedRace = await deleteRace)
                Assert.Equal(HttpStatusCode.NoContent, deletedRace.StatusCode);
            await ApiClient.ProblemAsync(await createRace,
                HttpStatusCode.Conflict, "researchDeleted");
            var workerRun = await founder.PostAsync<ChiefResearchRunDto>(path,
                creationRequest, Guid.NewGuid());
            var candidateBarrier = new ResearchCandidateBarrier();
            await using (var workerDb = new EditorialDbContext(
                new DbContextOptionsBuilder<EditorialDbContext>()
                    .UseSqlServer(fixture.ConnectionString)
                    .AddInterceptors(candidateBarrier)
                    .Options))
            {
                var worker = new ChiefResearchService(workerDb, new WorkspaceGate(workerDb),
                    IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock)
                    .ProcessOneAsync(CancellationToken.None);
                await candidateBarrier.CandidateSelected.WaitAsync(TimeSpan.FromSeconds(15));
                try
                {
                    using var deletedWorkerRun = await editor.SendAsync(HttpMethod.Delete,
                        $"{path}/{workerRun.Id}?expectedVersion={workerRun.Version}");
                    Assert.Equal(HttpStatusCode.NoContent, deletedWorkerRun.StatusCode);
                }
                finally { candidateBarrier.Release(); }
                Assert.False(await worker);
                Assert.False(await workerDb.ChiefResearchRuns.AnyAsync(x => x.Id == workerRun.Id));
                Assert.False(await workerDb.ChiefResearchRunSources.AnyAsync(x => x.RunId == workerRun.Id));
            }
            for (var index = 0; index < 19; index++)
                db.ChiefResearchRuns.Add(new()
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = project.WorkspaceId,
                    ProjectId = project.Id,
                    RequestedByAccountId = DemoIds.Admin,
                    IdempotencyKey = Guid.NewGuid(),
                    RequestHash = "synthetic",
                    Question = "Synthetic completed research request",
                    TimeLimitMinutes = 10,
                    RequestedAt = fixture.Clock.GetUtcNow(),
                    DeadlineAt = fixture.Clock.GetUtcNow().AddMinutes(10),
                    Status = "completed"
                });
            await db.SaveChangesAsync();
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
                creationRequest, Guid.NewGuid()), (HttpStatusCode)429, "researchRateLimited");
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock);
            Assert.False(await processor.ProcessOneAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Research_is_project_scoped_sourced_reviewed_and_revoked_with_the_website()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: options =>
            options.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Research a synthetic venture.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var websites = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var first = await AcceptWebsiteAsync(founder, websites);
        var second = await AcceptWebsiteAsync(founder, websites);
        await using (var db = fixture.Db())
        {
            var irrelevant = await db.ChiefProjectWebsites.SingleAsync(x => x.Id == second.Id);
            irrelevant.Summary = "A fictional venture describes mild rain across distant islands.";
            await db.SaveChangesAsync();
        }
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/research-runs";
        var request = new ChiefResearchRunRequest(project.Version,
            "Which venture serves customers with practical services?", 10,
            [new(first.Id, first.Version), new(second.Id, second.Version)]);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{project.Id}/research-runs", request,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Sources = [new(first.Id, first.Version - 1)] }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "researchSourceChanged");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { ExpectedProjectVersion = project.Version + 1 }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        var key = Guid.NewGuid();
        var queued = await founder.PostAsync<ChiefResearchRunDto>(path, request, key);
        Assert.Equal("queued", queued.Status);
        Assert.Equal(2, queued.Findings.Length);
        Assert.All(queued.Findings, x => Assert.Equal("pending", x.Status));
        Assert.Equal(queued.Id, (await founder.PostAsync<ChiefResearchRunDto>(path, request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.Conflict, "researchAlreadyRunning");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Question = "A different synthetic question?" }, key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock, new RelevantResearcher());
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
            Assert.False(await processor.ProcessOneAsync(CancellationToken.None));
        }
        var current = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{queued.Id}");
        Assert.Equal("partial", current.Status);
        Assert.Equal(1, current.Attempts);
        Assert.Contains(current.Findings, x => x.Status == "unverified" &&
            x.Claim.Contains("venture building practical services", StringComparison.OrdinalIgnoreCase) &&
            x.Url == IntelligenceRuntime.FixtureWebsiteUrl && x.SupportingText == x.Claim);
        Assert.Contains(current.Findings, x => x.Status == "unknown" &&
            x.ErrorCode == "insufficientEvidence" && x.Claim.Length == 0);
        var otherProjectId = Guid.NewGuid();
        await using (var db = fixture.Db())
        {
            db.ChiefProjects.Add(new()
            {
                Id = otherProjectId,
                WorkspaceId = project.WorkspaceId,
                SourceConversationId = started.Id,
                CreatedByAccountId = DemoIds.Admin,
                Title = "Other synthetic project",
                Outcome = "Different project",
                CreatedAt = fixture.Clock.GetUtcNow(),
                Version = 1
            });
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = otherProjectId,
                AccountId = DemoIds.Admin,
                CanRead = true,
                CanManage = true,
                Version = 1
            });
            await db.SaveChangesAsync();
        }
        var forgedPath = $"/api/workspaces/{project.WorkspaceId}/projects/{otherProjectId}/research-runs/{queued.Id}";
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, forgedPath),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{forgedPath}/review", new ChiefResearchReviewRequest(current.Version, true),
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var db = fixture.Db())
        {
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                AccountId = DemoIds.Editor,
                CanRead = true,
                CanManage = false,
                CanExecute = false,
                Version = 1
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(queued.Id, (await editor.GetAsync<ChiefResearchRunDto>($"{path}/{queued.Id}")).Id);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Editor);
            grant.CanManage = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        var editorProject = await editor.GetAsync<ChiefProjectDto>(
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}");
        Assert.True(editorProject.CanManage);
        Assert.False(editorProject.CanExecute);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Editor);
            grant.CanManage = false;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/review", new ChiefResearchReviewRequest(current.Version, true),
            Guid.NewGuid()), HttpStatusCode.NotFound);
        Assert.Equal(queued.Id, Assert.Single(await founder.GetAsync<ChiefResearchRunDto[]>(path)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, $"{path}/{queued.Id}/retry",
            new ChiefResearchRetryRequest(current.Version), Guid.NewGuid()),
            HttpStatusCode.Conflict, "researchNotRetryable");
        var reviewKey = Guid.NewGuid();
        var accepted = await founder.PostAsync<ChiefResearchRunDto>($"{path}/{queued.Id}/review",
            new ChiefResearchReviewRequest(current.Version, true), reviewKey);
        Assert.Equal("partial", accepted.Status);
        Assert.Equal("accepted", accepted.ReviewStatus);
        Assert.Equal(accepted.Version, (await founder.PostAsync<ChiefResearchRunDto>(
            $"{path}/{queued.Id}/review", new ChiefResearchReviewRequest(current.Version, true),
            reviewKey)).Version);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/review", new ChiefResearchReviewRequest(current.Version, false),
            reviewKey), HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/review", new ChiefResearchReviewRequest(current.Version, false),
            Guid.NewGuid()), HttpStatusCode.Conflict, "staleVersion");
        var interrupted = await founder.PostAsync<ChiefResearchRunDto>(path, request, Guid.NewGuid());
        var interruptedProvider = new BlockingResearcher();
        await using var interruptedDb = fixture.Db();
        var interruptedWork = new ChiefResearchService(interruptedDb, new WorkspaceGate(interruptedDb),
            IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock, interruptedProvider)
            .ProcessOneAsync(CancellationToken.None);
        await interruptedProvider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var processing = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{interrupted.Id}");
        Assert.Equal("running", processing.Status);
        var removedSite = first;
        var survivingSite = second;
        using (var removed = await founder.SendAsync(HttpMethod.Delete,
            $"{websites}/{removedSite.Id}?expectedVersion={removedSite.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        interruptedProvider.Release.TrySetResult();
        Assert.True(await interruptedWork);
        var invalidated = await founder.GetAsync<ChiefResearchRunDto>($"{path}/{queued.Id}");
        Assert.Equal("invalidated", invalidated.Status);
        Assert.Equal("pending", invalidated.ReviewStatus);
        Assert.All(invalidated.Findings, x =>
        { Assert.Empty(x.Claim); Assert.Empty(x.SupportingText); Assert.Empty(x.Url); });
        await using var persisted = fixture.Db();
        Assert.All(await persisted.ChiefResearchRunSources.Where(x => x.RunId == queued.Id).ToArrayAsync(),
            x => Assert.Empty(x.Claim));
        var interruptedAfterRemoval = await founder.GetAsync<ChiefResearchRunDto>(
            $"{path}/{interrupted.Id}");
        Assert.Equal("invalidated", interruptedAfterRemoval.Status);
        Assert.All(interruptedAfterRemoval.Findings, x =>
        { Assert.Empty(x.Claim); Assert.Empty(x.SupportingText); Assert.Empty(x.Url); });
        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock);
            Assert.False(await processor.ProcessOneAsync(CancellationToken.None));
        }

        var revokedRun = await founder.PostAsync<ChiefResearchRunDto>(path,
            new ChiefResearchRunRequest(project.Version,
                "What fictional weather report describes rain?", 10,
                [new(survivingSite.Id, survivingSite.Version)]), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock);
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
        }
        await using var revokedState = fixture.Db();
        Assert.Equal("invalidated", (await revokedState.ChiefResearchRuns.SingleAsync(x =>
            x.Id == revokedRun.Id)).Status);
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = false;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        var executionRevokedRun = await founder.PostAsync<ChiefResearchRunDto>(path,
            new ChiefResearchRunRequest(project.Version,
                "What services are on this synthetic website?", 10,
                [new(survivingSite.Id, survivingSite.Version)]), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.CanExecute = false;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock);
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
        }
        await using (var db = fixture.Db())
        {
            var invalidatedRun = await db.ChiefResearchRuns.SingleAsync(x => x.Id == executionRevokedRun.Id);
            Assert.Equal("invalidated", invalidatedRun.Status);
            Assert.All(await db.ChiefResearchRunSources.Where(x => x.RunId == executionRevokedRun.Id)
                .ToArrayAsync(), x =>
            {
                Assert.Equal("invalidated", x.Status);
                Assert.Empty(x.Claim);
                Assert.Empty(x.SupportingText);
            });
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.CanExecute = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        ChiefResearchRunDto? lastFloodRun = null;
        Guid lastFloodKey = Guid.Empty;
        for (var index = 0; index < 16; index++)
        {
            lastFloodKey = Guid.NewGuid();
            lastFloodRun = await founder.PostAsync<ChiefResearchRunDto>(path,
                new ChiefResearchRunRequest(project.Version,
                    "What services are on this synthetic website?", 10,
                    [new(survivingSite.Id, survivingSite.Version)]), lastFloodKey);
            await using var db = fixture.Db();
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock);
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
        }
        Assert.NotNull(lastFloodRun);
        Assert.Equal(lastFloodRun.Id, (await founder.PostAsync<ChiefResearchRunDto>(path,
            new ChiefResearchRunRequest(project.Version,
                "What services are on this synthetic website?", 10,
                [new(survivingSite.Id, survivingSite.Version)]), lastFloodKey)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            new ChiefResearchRunRequest(project.Version,
                "What services are on this synthetic website?", 10,
                [new(survivingSite.Id, survivingSite.Version)]), Guid.NewGuid()),
            (HttpStatusCode)429, "researchRateLimited");
        await using (var db = fixture.Db())
        {
            var membership = await db.Memberships.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.AccountId == DemoIds.Admin);
            membership.Active = false;
            await db.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, $"{path}/{queued.Id}"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/review", new ChiefResearchReviewRequest(accepted.Version, true),
            Guid.NewGuid()), HttpStatusCode.NotFound);
    }

    private static async Task<ChiefProjectWebsiteDto> AcceptWebsiteAsync(ApiClient founder, string path)
    {
        var fetched = await founder.PostAsync<ChiefProjectWebsiteDto>(path,
            new ChiefProjectWebsiteRequest(IntelligenceRuntime.FixtureWebsiteUrl, true), Guid.NewGuid());
        Assert.Equal("pendingReview", fetched.Status);
        var accepted = await founder.PostAsync<ChiefProjectWebsiteDto>($"{path}/{fetched.Id}/review",
            new ChiefProjectWebsiteReviewRequest(fetched.Version, true), Guid.NewGuid());
        Assert.Equal("accepted", accepted.Status);
        return accepted;
    }

    private sealed class ResearchCandidateBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource candidateSelected =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task CandidateSelected => candidateSelected.Task;
        public void Release() => released.TrySetResult();

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("ChiefResearchRuns", StringComparison.Ordinal))
            {
                candidateSelected.TrySetResult();
                await released.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class BlockingResearcher : IProjectResearcher
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken ct)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return await new RelevantResearcher().ResearchAsync(input, ct);
        }
    }

    private sealed class RelevantResearcher : IProjectResearcher
    {
        public Task<ProjectResearchResult> ResearchAsync(ProjectResearchInput input, CancellationToken ct)
        {
            var source = input.Sources.First(x => x.Summary.Contains("venture building practical services",
                StringComparison.OrdinalIgnoreCase));
            var quote = source.Summary.Split('.')[0];
            return Task.FromResult(new ProjectResearchResult("A selected source describes a synthetic venture.",
                [new(quote, source.Id, source.Version, quote)], ["Other sources may not answer the question."],
                "test", "test", "test"));
        }
    }
}
