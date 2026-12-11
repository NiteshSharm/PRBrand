using System.Net;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefWatchTests
{
    [Fact]
    public async Task Deleting_a_watch_erases_saved_checks_and_late_fetch_cannot_restore_them()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var (project, website) = await ProjectWithWebsiteAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/website-watches";
        var request = new ChiefWebsiteWatchCreateRequest(project.Version, website.Id,
            website.Version, 60, fixture.Clock.GetUtcNow().AddDays(2), true);
        var creationKey = Guid.NewGuid();
        var watch = await founder.PostAsync<ChiefWebsiteWatchDto>(path, request, creationKey);
        var changed = new TestWatchReader((_, publisher, _) => Task.FromResult(Page(publisher,
            "A synthetic changed website passage that should be physically removed.")));
        await using (var db = fixture.Db())
            Assert.True(await Processor(fixture, db, changed).ProcessOneAsync(CancellationToken.None));
        var check = Assert.Single(await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>(
            $"{path}/{watch.Id}/checks"));
        Assert.Equal("pendingReview", check.Status);
        Assert.NotEmpty(check.Summary);
        var current = await founder.GetAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}");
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
            var otherId = Guid.NewGuid();
            db.ChiefProjects.Add(new()
            {
                Id = otherId,
                WorkspaceId = project.WorkspaceId,
                SourceConversationId = project.SourceConversationId,
                CreatedByAccountId = DemoIds.Admin,
                Title = "Other project",
                Outcome = "Other goal",
                Version = 1,
                CreatedAt = fixture.Clock.GetUtcNow()
            });
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = otherId,
                AccountId = DemoIds.Admin,
                CanRead = true,
                CanManage = true,
                Version = 1
            });
            await db.SaveChangesAsync();
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Delete,
                $"/api/workspaces/{project.WorkspaceId}/projects/{otherId}/website-watches/{watch.Id}?expectedVersion={current.Version}"),
                HttpStatusCode.NotFound);
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{watch.Id}?expectedVersion={current.Version}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{watch.Id}?expectedVersion={current.Version - 1}"),
            HttpStatusCode.Conflict, "staleVersion");
        await using (var db = fixture.Db())
        {
            var editorGrant = await db.ChiefProjectGrants.SingleAsync(x =>
                x.WorkspaceId == project.WorkspaceId && x.ProjectId == project.Id &&
                x.AccountId == DemoIds.Editor);
            editorGrant.CanManage = true;
            editorGrant.Version++;
            await db.SaveChangesAsync();
        }
        using (var deleted = await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{watch.Id}?expectedVersion={current.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Delete,
            $"{path}/{watch.Id}?expectedVersion={current.Version}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"{path}/{watch.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request, creationKey), HttpStatusCode.Conflict, "watchDeleted");
        await using (var db = fixture.Db())
        {
            Assert.False(await db.ChiefWebsiteWatches.AnyAsync(x => x.Id == watch.Id));
            Assert.False(await db.ChiefWebsiteWatchChecks.AnyAsync(x => x.WatchId == watch.Id));
            var auditEvents = await db.AuditEvents.ToArrayAsync();
            Assert.Contains(auditEvents, x => x.ResourceId == watch.Id &&
                x.ActorId == DemoIds.Editor && x.Action == "chief.watch.deleted");
            var tombstone = Assert.Single(auditEvents, x =>
                x.ResourceId == creationKey && x.Action == "chief.watch.deletedKey");
            Assert.Equal(DemoIds.Editor, tombstone.ActorId);
            Assert.Equal(DemoIds.Admin, tombstone.SubjectAccountId);
            Assert.DoesNotContain(check.Summary, System.Text.Json.JsonSerializer.Serialize(auditEvents));
            var projectRow = await db.ChiefProjects.SingleAsync(x => x.Id == project.Id);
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
                SourceConversationId = projectRow.SourceConversationId,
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
                Version = 1
            });
            var legacyKey = Guid.NewGuid();
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                WorkspaceId = project.WorkspaceId,
                ActorId = DemoIds.Editor,
                Action = "chief.watch.deletedKey",
                ResourceType = "chiefWebsiteWatchKey",
                ResourceId = legacyKey,
                At = fixture.Clock.GetUtcNow()
            });
            await db.SaveChangesAsync();
            var otherPath = $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{otherProjectId}/website-watches";
            var otherWebsite = await AcceptWebsiteAsync(founder,
                $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{otherProjectId}/websites");
            var otherRequest = new ChiefWebsiteWatchCreateRequest(1, otherWebsite.Id,
                otherWebsite.Version, 60, fixture.Clock.GetUtcNow().AddDays(2), true);
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, creationKey),
                HttpStatusCode.Conflict, "watchDeleted");
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
                path, request, legacyKey),
                HttpStatusCode.Conflict, "watchDeleted");
            var editorWatch = await editor.PostAsync<ChiefWebsiteWatchDto>(
                otherPath, otherRequest, creationKey);
            using (var deletedEditorWatch = await editor.SendAsync(HttpMethod.Delete,
                $"{otherPath}/{editorWatch.Id}?expectedVersion={editorWatch.Version}"))
                Assert.Equal(HttpStatusCode.NoContent, deletedEditorWatch.StatusCode);
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, legacyKey),
                HttpStatusCode.Conflict, "watchDeleted");
            await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
                otherPath, otherRequest, legacyKey),
                HttpStatusCode.Conflict, "watchDeleted");
            var raceKey = Guid.NewGuid();
            var raceWatch = await founder.PostAsync<ChiefWebsiteWatchDto>(path, request, raceKey);
            fixture.Barrier.ArmIdempotencyLock();
            var deleteRace = editor.SendAsync(HttpMethod.Delete,
                $"{path}/{raceWatch.Id}?expectedVersion={raceWatch.Version}");
            var holder = await fixture.Barrier.FirstIdempotencyHeld.WaitAsync(TimeSpan.FromSeconds(15));
            var createRace = founder.SendAsync(HttpMethod.Post, otherPath, request, raceKey);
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
                HttpStatusCode.Conflict, "watchDeleted");
        }

        var inFlight = await founder.PostAsync<ChiefWebsiteWatchDto>(path, request,
            Guid.NewGuid());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new TestWatchReader(async (_, publisher, _) =>
        {
            entered.SetResult();
            await release.Task;
            return Page(publisher, "Late changed content must be discarded after deletion.");
        });
        await using var workerDb = fixture.Db();
        var worker = Processor(fixture, workerDb, delayed).ProcessOneAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var fetching = await founder.GetAsync<ChiefWebsiteWatchDto>($"{path}/{inFlight.Id}");
        using (var deleted = await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{inFlight.Id}?expectedVersion={fetching.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        release.SetResult();
        Assert.True(await worker);
        await using var finalDb = fixture.Db();
        Assert.False(await finalDb.ChiefWebsiteWatches.AnyAsync(x => x.Id == inFlight.Id));
        Assert.False(await finalDb.ChiefWebsiteWatchChecks.AnyAsync(x => x.WatchId == inFlight.Id));
        for (var index = 0; index < 18; index++)
            finalDb.ChiefWebsiteWatches.Add(new()
            {
                Id = Guid.NewGuid(),
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                WebsiteId = website.Id,
                WebsiteVersion = website.Version,
                CreatedByAccountId = DemoIds.Admin,
                IdempotencyKey = Guid.NewGuid(),
                RequestHash = "synthetic",
                FrequencyMinutes = 60,
                ExpiresAt = fixture.Clock.GetUtcNow().AddDays(2),
                Status = "stopped",
                CreatedAt = fixture.Clock.GetUtcNow()
            });
        await finalDb.SaveChangesAsync();
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request, Guid.NewGuid()), (HttpStatusCode)429, "watchRateLimited");
    }

    [Fact]
    public async Task Watch_is_opt_in_bounded_reviewed_and_redacted_on_source_removal()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var (project, website) = await ProjectWithWebsiteAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/website-watches";
        var request = new ChiefWebsiteWatchCreateRequest(project.Version, website.Id,
            website.Version, 60, fixture.Clock.GetUtcNow().AddDays(2), true);
        var reader = new TestWatchReader((_, publisher, _) => Task.FromResult(Page(publisher, website.Summary)));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { FetchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { FrequencyMinutes = 59 }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { ExpiresAt = fixture.Clock.GetUtcNow().AddDays(31) }, Guid.NewGuid()),
            HttpStatusCode.BadRequest);
        var key = Guid.NewGuid();
        var watch = await founder.PostAsync<ChiefWebsiteWatchDto>(path, request, key);
        Assert.Equal("active", watch.Status);
        Assert.Equal(0, reader.Calls); // Create stores consent; the Worker performs the first fetch.
        Assert.Equal(watch.Id, (await founder.PostAsync<ChiefWebsiteWatchDto>(path, request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path, request,
            Guid.NewGuid()), HttpStatusCode.Conflict, "watchAlreadyExists");
        var otherProjectId = Guid.NewGuid();
        await using (var db = fixture.Db())
        {
            db.ChiefProjects.Add(new()
            {
                Id = otherProjectId,
                WorkspaceId = project.WorkspaceId,
                SourceConversationId = project.SourceConversationId,
                CreatedByAccountId = DemoIds.Admin,
                Title = "Other project",
                Outcome = "Other goal",
                Version = 1,
                CreatedAt = fixture.Clock.GetUtcNow()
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
            db.ChiefProjectGrants.Add(new()
            {
                WorkspaceId = project.WorkspaceId,
                ProjectId = project.Id,
                AccountId = DemoIds.Editor,
                CanRead = true,
                CanManage = false,
                Version = 1
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(watch.Id, (await editor.GetAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}")).Id);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            $"{path}/{watch.Id}/pause", new ChiefWebsiteWatchVersionRequest(watch.Version)),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"/api/workspaces/{project.WorkspaceId}/projects/{otherProjectId}/website-watches/{watch.Id}"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{project.WorkspaceId}/projects/{otherProjectId}/website-watches",
            request with { ExpectedProjectVersion = 1 }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "watchSourceChanged");
        await using (var db = fixture.Db())
            Assert.True(await Processor(fixture, db, reader).ProcessOneAsync(CancellationToken.None));
        Assert.Equal(1, reader.Calls);
        var unchanged = Assert.Single(await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>(
            $"{path}/{watch.Id}/checks"));
        Assert.Equal("unchanged", unchanged.Status);
        Assert.Empty(unchanged.Summary);
        var researchPath = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/research-runs";
        var research = await founder.PostAsync<ChiefResearchRunDto>(researchPath,
            new ChiefResearchRunRequest(project.Version,
                "Which venture serves customers with practical services?", 10,
                [new(website.Id, website.Version)]), Guid.NewGuid());
        await using (var db = fixture.Db())
        {
            var processor = new ChiefResearchService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), fixture.Clock,
                new DeterministicProjectResearcher());
            Assert.True(await processor.ProcessOneAsync(CancellationToken.None));
        }
        Assert.Equal("partial", (await founder.GetAsync<ChiefResearchRunDto>(
            $"{researchPath}/{research.Id}")).Status);
        var changedReader = new TestWatchReader((_, publisher, _) => Task.FromResult(Page(publisher,
            "This synthetic website now describes a new project milestone and customer service.")));
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));
        await using (var db = fixture.Db())
            Assert.True(await Processor(fixture, db, changedReader).ProcessOneAsync(CancellationToken.None));
        var checks = await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>($"{path}/{watch.Id}/checks");
        var changed = Assert.Single(checks, x => x.Status == "pendingReview");
        Assert.Equal(2, checks.Length);
        Assert.Contains("new project milestone", changed.Summary);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            $"{path}/{watch.Id}/checks/{changed.Id}/review",
            new ChiefWebsiteWatchCheckReviewRequest(changed.Version, website.Version, true),
            Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{project.WorkspaceId}/projects/{otherProjectId}/website-watches/{watch.Id}/checks/{changed.Id}/review",
            new ChiefWebsiteWatchCheckReviewRequest(changed.Version, website.Version, true),
            Guid.NewGuid()), HttpStatusCode.NotFound);
        var reviewKey = Guid.NewGuid();
        var accepted = await founder.PostAsync<ChiefWebsiteWatchCheckDto>(
            $"{path}/{watch.Id}/checks/{changed.Id}/review",
            new ChiefWebsiteWatchCheckReviewRequest(changed.Version, website.Version, true), reviewKey);
        Assert.Equal("accepted", accepted.Status);
        Assert.Equal(accepted.Version, (await founder.PostAsync<ChiefWebsiteWatchCheckDto>(
            $"{path}/{watch.Id}/checks/{changed.Id}/review",
            new ChiefWebsiteWatchCheckReviewRequest(changed.Version, website.Version, true),
            reviewKey)).Version);
        var currentWatch = await founder.GetAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}");
        Assert.Equal(website.Version + 1, currentWatch.WebsiteVersion);
        var invalidatedResearch = await founder.GetAsync<ChiefResearchRunDto>(
            $"{researchPath}/{research.Id}");
        Assert.Equal("invalidated", invalidatedResearch.Status);
        Assert.All(invalidatedResearch.Findings, x => Assert.Empty(x.Claim));
        var paused = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/pause",
            new ChiefWebsiteWatchVersionRequest(currentWatch.Version));
        fixture.Clock.Advance(TimeSpan.FromHours(2));
        await using (var db = fixture.Db())
            Assert.False(await Processor(fixture, db, changedReader).ProcessOneAsync(CancellationToken.None));
        var resumed = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/resume",
            new ChiefWebsiteWatchResumeRequest(paused.Version, paused.WebsiteVersion, true));
        var pausedAgain = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/pause",
            new ChiefWebsiteWatchVersionRequest(resumed.Version));
        var stopped = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/stop",
            new ChiefWebsiteWatchVersionRequest(pausedAgain.Version));
        Assert.Equal("stopped", stopped.Status);
        var stoppedChecks = await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>($"{path}/{watch.Id}/checks");
        Assert.Contains(stoppedChecks, x => x.Id == accepted.Id && x.Status == "accepted");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{watch.Id}/resume", new ChiefWebsiteWatchResumeRequest(stopped.Version,
                stopped.WebsiteVersion, true)), HttpStatusCode.Conflict, "watchState");
        var expiringWatch = await founder.PostAsync<ChiefWebsiteWatchDto>(path,
            new ChiefWebsiteWatchCreateRequest(project.Version, website.Id,
                currentWatch.WebsiteVersion, 60,
                fixture.Clock.GetUtcNow().AddDays(1).AddMinutes(1), true),
            Guid.NewGuid());
        var readsBeforeExpiry = changedReader.Calls;
        fixture.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(2));
        await using (var db = fixture.Db())
            Assert.True(await Processor(fixture, db, changedReader).ProcessOneAsync(CancellationToken.None));
        Assert.Equal(readsBeforeExpiry, changedReader.Calls);
        Assert.Equal("expired", (await founder.GetAsync<ChiefWebsiteWatchDto>(
            $"{path}/{expiringWatch.Id}")).Status);
        using (var removed = await founder.SendAsync(HttpMethod.Delete,
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites/{website.Id}?expectedVersion={currentWatch.WebsiteVersion}"))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var redacted = await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>($"{path}/{watch.Id}/checks");
        Assert.All(redacted, x =>
        { Assert.Empty(x.Url); Assert.Empty(x.Title); Assert.Empty(x.Summary); Assert.Empty(x.Publisher); });
        await using var persisted = fixture.Db();
        Assert.All(await persisted.ChiefWebsiteWatchChecks.Where(x => x.WatchId == watch.Id).ToArrayAsync(),
            x => Assert.True(string.IsNullOrWhiteSpace(x.ContentDigest)));
    }

    [Fact]
    public async Task Revoked_grant_and_uncertain_retry_cannot_publish_late_fetch()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var (project, website) = await ProjectWithWebsiteAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/website-watches";
        var request = new ChiefWebsiteWatchCreateRequest(project.Version, website.Id,
            website.Version, 60, fixture.Clock.GetUtcNow().AddDays(2), true);
        var watch = await founder.PostAsync<ChiefWebsiteWatchDto>(path, request, Guid.NewGuid());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new TestWatchReader(async (_, publisher, _) =>
        {
            entered.SetResult();
            await release.Task;
            return Page(publisher, "Delayed changed source content for review.");
        });
        await using var firstDb = fixture.Db();
        var firstWorker = Processor(fixture, firstDb, delayed).ProcessOneAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        fixture.Clock.Advance(TimeSpan.FromSeconds(41));
        var second = new TestWatchReader((_, publisher, _) => Task.FromResult(Page(publisher, website.Summary)));
        await using (var secondDb = fixture.Db())
            Assert.True(await Processor(fixture, secondDb, second).ProcessOneAsync(CancellationToken.None));
        release.SetResult();
        Assert.False(await firstWorker);
        var checks = await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>($"{path}/{watch.Id}/checks");
        Assert.Equal("unchanged", Assert.Single(checks).Status);
        Assert.Equal(1, second.Calls);
        var next = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/pause",
            new ChiefWebsiteWatchVersionRequest((await founder.GetAsync<ChiefWebsiteWatchDto>(
                $"{path}/{watch.Id}")).Version));
        var resumed = await founder.PostAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}/resume",
            new ChiefWebsiteWatchResumeRequest(next.Version, next.WebsiteVersion, true));
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.Db())
            Assert.True(await Processor(fixture, db, second).ProcessOneAsync(CancellationToken.None));
        Assert.Equal(1, second.Calls);
        await using var state = fixture.Db();
        Assert.Equal("stopped", (await state.ChiefWebsiteWatches.SingleAsync(x => x.Id == resumed.Id)).Status);
    }

    [Fact]
    public async Task Removing_source_while_fetch_is_pending_discards_returned_text()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var (project, website) = await ProjectWithWebsiteAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/website-watches";
        var watch = await founder.PostAsync<ChiefWebsiteWatchDto>(path,
            new ChiefWebsiteWatchCreateRequest(project.Version, website.Id, website.Version,
                60, fixture.Clock.GetUtcNow().AddDays(2), true), Guid.NewGuid());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new TestWatchReader(async (_, publisher, _) =>
        {
            entered.SetResult();
            await release.Task;
            return Page(publisher, "A changed source that must never be saved after removal.");
        });
        await using var db = fixture.Db();
        var worker = Processor(fixture, db, reader).ProcessOneAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using (var removed = await founder.SendAsync(HttpMethod.Delete,
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites/{website.Id}?expectedVersion={website.Version}"))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        release.SetResult();
        Assert.False(await worker);
        var current = await founder.GetAsync<ChiefWebsiteWatchDto>($"{path}/{watch.Id}");
        Assert.Equal("stopped", current.Status);
        var check = Assert.Single(await founder.GetAsync<ChiefWebsiteWatchCheckDto[]>(
            $"{path}/{watch.Id}/checks"));
        Assert.Equal("invalidated", check.Status);
        Assert.Empty(check.Summary);
        Assert.Empty(check.Url);
    }

    private static ChiefWatchService Processor(SqlApiFixture fixture,
        Erio.Application.Persistence.EditorialDbContext db, ICuratedFeedReader reader) =>
        new(db, new WorkspaceGate(db),
            IntelligenceRuntime.Select("deterministic", [], true), reader, fixture.Clock);

    private static FeedResult Page(string publisher, string summary) =>
        new([new FeedArticle(IntelligenceRuntime.FixtureWebsiteUrl, "Synthetic founder website",
            summary, publisher, null)], ["websitePageRequiresReview"]);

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

    private static async Task<(ChiefProjectDto Project, ChiefProjectWebsiteDto Website)> ProjectWithWebsiteAsync(ApiClient founder)
    {
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Watch a synthetic venture.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var fetched = await founder.PostAsync<ChiefProjectWebsiteDto>(path,
            new ChiefProjectWebsiteRequest(IntelligenceRuntime.FixtureWebsiteUrl, true), Guid.NewGuid());
        var website = await founder.PostAsync<ChiefProjectWebsiteDto>($"{path}/{fetched.Id}/review",
            new ChiefProjectWebsiteReviewRequest(fetched.Version, true), Guid.NewGuid());
        return (project, website);
    }

    private sealed class TestWatchReader(Func<Uri, string, CancellationToken, Task<FeedResult>> read) : ICuratedFeedReader
    {
        public int Calls { get; private set; }
        public async Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken ct)
        {
            Calls++;
            return await read(source, publisher, ct);
        }
    }
}
