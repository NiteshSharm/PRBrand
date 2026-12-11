using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erio.Api.Auth;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefApiTests
{
    [Fact]
    public async Task Clear_goal_reaches_review_without_a_second_turn_or_optional_sources()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var proposed = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest(
                "I want to find investors for a waste-to-energy and compressed-biogas plant. First prepare a reviewable funding landscape and candidate investor types; do not contact anyone.",
                true), Guid.NewGuid());

        Assert.Equal("proposed", proposed.Status);
        Assert.Null(proposed.Question);
        var candidate = Assert.Single(proposed.Proposal!.Candidates);
        Assert.Equal("Fundraising research", candidate.Title);
        Assert.Contains("funding landscape", candidate.Outcome, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("confirmed", Assert.Single(candidate.Context).Provenance);
        Assert.Empty(proposed.Proposal.InputManifest!.PassageIds);
        Assert.Empty(proposed.Proposal.InputManifest.AvailabilitySelectionIds);

        var committed = await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{proposed.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal.Revision,
                [new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace)]), Guid.NewGuid());
        Assert.Single(committed.Projects);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Synthetic_planner_creates_only_the_ventures_the_founder_named(int count)
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var first = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("I need a first-day plan for my ventures.", true), Guid.NewGuid());
        var names = Enumerable.Range(1, count).Select(i => $"Synthetic venture {i}").ToArray();
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{first.Id}/turns",
            new ChiefTurnRequest(first.Version, string.Join('\n', names)), Guid.NewGuid());
        var candidates = proposed.Proposal!.Candidates;
        Assert.Equal(count, candidates.Length);
        Assert.Equal(names, candidates.Select(x => x.Title));
        Assert.All(candidates, x => Assert.Equal("confirmed", Assert.Single(x.Context).Provenance));
        var committed = await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{first.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal.Revision,
                candidates.Select(x => new ChiefProjectMappingDto(x.Id, DemoIds.Workspace)).ToArray()),
            Guid.NewGuid());
        Assert.Equal(count, committed.Projects.Length);
        Assert.Equal(count, (await founder.GetAsync<ChiefTodayDto>("/api/today")).Projects.Length);
    }

    private const string SeedWorkspace = "/api/workspaces/20000000-0000-0000-0000-000000000001";

    private sealed class InterruptedChiefPlanner : IChiefPlanner
    {
        private int calls;
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ChiefPlannerResult> PlanAsync(ChiefPlannerInput input, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                Started.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return await new DeterministicChiefPlanner().PlanAsync(input, cancellationToken);
        }
    }

    private sealed class FailingOnceChiefPlanner(bool invalidOutput) : IChiefPlanner
    {
        private int calls;

        public Task<ChiefPlannerResult> PlanAsync(ChiefPlannerInput input, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                if (invalidOutput) throw new ProviderOutputException("chiefInvalidOutput");
                throw new ProviderFailureException("chiefFoundryHttp429", retryable: true);
            }
            return new DeterministicChiefPlanner().PlanAsync(input, cancellationToken);
        }
    }

    private sealed class InvalidOnceChiefPlanner : IChiefPlanner
    {
        public int Calls { get; private set; }
        public string? Feedback { get; private set; }

        public async Task<ChiefPlannerResult> PlanAsync(ChiefPlannerInput input, CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls == 1)
            {
                var invalid = await new DeterministicChiefPlanner().PlanAsync(input, cancellationToken);
                var proposal = invalid.Proposal!;
                return invalid with
                {
                    Provider = "azure-foundry",
                    Proposal = proposal with { Candidates = [proposal.Candidates[0] with { FirstAssignment = "" }] }
                };
            }
            Feedback = input.ValidationFeedback;
            return (await new DeterministicChiefPlanner().PlanAsync(input, cancellationToken)) with
            { Provider = "azure-foundry" };
        }
    }

    [Fact]
    public async Task Invalid_model_plan_gets_one_bounded_retry_and_preserves_saved_goal()
    {
        var planner = new InvalidOnceChiefPlanner();
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.ChiefPlanner = planner);
        using var founder = await fixture.LoginOidcAsync("validation-founder", "validation-founder@example.invalid");
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("I want to find investors for a synthetic energy venture. Prepare a bounded funding research plan for my review before contacting anyone.", true), Guid.NewGuid());
        Assert.Equal("proposed", conversation.Status);
        Assert.Equal(2, planner.Calls);
        Assert.Equal("text:firstAssignment", planner.Feedback);
        Assert.Single(conversation.Turns);
        Assert.NotNull(conversation.Proposal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runtime_planner_failure_is_not_reported_as_missing_configuration_and_saved_turn_can_be_retried(
        bool invalidOutput)
    {
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.ChiefPlanner = new FailingOnceChiefPlanner(invalidOutput));
        using var founder = await fixture.LoginOidcAsync("retry-founder", "retry-founder@example.invalid");
        using var response = await founder.SendAsync(HttpMethod.Post, "/api/chief/conversations",
            new ChiefStartRequest("A private synthetic goal", true), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ApiClient.Json);
        Assert.Equal("Service unavailable", problem.GetProperty("title").GetString());
        Assert.Equal("chiefPlannerFailed", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        var saved = Assert.Single(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        Assert.Equal("plannerFailed", saved.Status);
        var retried = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{saved.Id}/plan", new ChiefPlanRequest(true));
        Assert.Equal("question", retried.Status);
        Assert.Equal("A private synthetic goal", Assert.Single(retried.Turns).Text);
    }

    private static async Task<ChiefConversationDto> Proposed(ApiClient user)
    {
        var first = await user.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("I run two ventures and need a first-day plan.", true), Guid.NewGuid());
        Assert.Equal("question", first.Status);
        return await user.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{first.Id}/turns",
            new ChiefTurnRequest(first.Version, "Venture North\nVenture South"), Guid.NewGuid());
    }

    [Fact]
    public async Task Starting_a_conversation_replays_only_the_same_account_and_request()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var founder = await fixture.LoginOidcAsync("start-founder", "start-founder@example.invalid");
        using var other = await fixture.LoginOidcAsync("start-other", "start-other@example.invalid");
        var key = Guid.NewGuid();
        var request = new ChiefStartRequest("Private synthetic goal", false);

        var first = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations", request, key);
        var replay = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations", request, key);
        Assert.Equal(first.Id, replay.Id);
        Assert.Single(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, "/api/chief/conversations",
            new ChiefStartRequest("Different private goal", false), key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, "/api/chief/conversations", request),
            HttpStatusCode.BadRequest);
        var separate = await other.PostAsync<ChiefConversationDto>("/api/chief/conversations", request, key);
        Assert.NotEqual(first.Id, separate.Id);
        await using var db = fixture.Db();
        Assert.Equal(2, await db.ChiefConversations.CountAsync());
    }

    [Fact]
    public async Task Cancelled_planning_releases_SQL_locks_and_can_be_retried_after_lease()
    {
        var planner = new InterruptedChiefPlanner();
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.ChiefPlanner = planner);
        using var founder = await fixture.LoginOidcAsync("interrupted-chief", "interrupted-chief@example.invalid");
        var accountId = (await founder.GetAsync<SessionDto>("/api/session")).User!.Id;
        using var cancel = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chief/conversations")
        {
            Content = JsonContent.Create(new ChiefStartRequest("A synthetic goal with an interrupted planner", true),
                options: ApiClient.Json)
        };
        request.Headers.Add("X-CSRF-TOKEN", founder.Csrf);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var pending = founder.Http.SendAsync(request, cancel.Token);
        await planner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await using (var competing = fixture.Db())
        {
            competing.Database.SetCommandTimeout(2);
            var account = await competing.Accounts.FromSqlInterpolated(
                $"SELECT * FROM [Accounts] WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {accountId}")
                .SingleAsync();
            Assert.True(account.Active);
        }
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var saved = Assert.Single(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        Assert.Equal("planning", saved.Status);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{saved.Id}/plan", new ChiefPlanRequest(true)),
            HttpStatusCode.Conflict, "conversationState");
        fixture.Clock.Advance(TimeSpan.FromMinutes(3));
        var resumed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{saved.Id}/plan", new ChiefPlanRequest(true));
        Assert.Equal("question", resumed.Status);
        await using var db = fixture.Db();
        Assert.Equal(2, await db.ChiefAccountAudits.CountAsync(x => x.Action == "chief.planner.dispatched"));
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.planner.retried").ToArrayAsync());
    }

    [Fact]
    public async Task Zero_workspace_intake_is_private_resumable_and_provider_failure_keeps_turn()
    {
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.Configuration["Chief:Provider"] = "none");
        using var founder = await f.LoginOidcAsync("chief-founder", "chief-founder@example.invalid");
        using var other = await f.LoginOidcAsync("chief-other", "chief-other@example.invalid");
        Assert.Empty((await founder.GetAsync<SessionDto>("/api/session")).Workspaces);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, "/api/chief/conversations",
            new ChiefStartRequest("Private account goal", true), Guid.NewGuid()), HttpStatusCode.ServiceUnavailable, "chiefPlannerFailed");
        var saved = Assert.Single(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        Assert.Equal("plannerFailed", saved.Status);
        Assert.Equal("Private account goal", Assert.Single(saved.Turns).Text);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get,
            $"/api/chief/conversations/{saved.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{saved.Id}/plan", new ChiefPlanRequest(true)),
            HttpStatusCode.ServiceUnavailable, "chiefPlannerFailed");
        Assert.Single((await founder.GetAsync<ChiefConversationDto>($"/api/chief/conversations/{saved.Id}")).Turns);
        await using var db = f.Db();
        var accountId = (await founder.GetAsync<SessionDto>("/api/session")).User!.Id;
        var account = await db.Accounts.SingleAsync(x => x.Id == accountId);
        account.Active = false;
        await db.SaveChangesAsync();
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"/api/chief/conversations/{saved.Id}"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Two_workspace_commit_is_atomic_idempotent_and_today_rechecks_grants()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var org = await admin.PostAsync<OrganizationDto>("/api/organizations", new CreateOrganizationRequest("Second venture org"));
        var second = await admin.PostAsync<WorkspaceDto>("/api/workspaces", new CreateWorkspaceRequest(org.Id, "Second venture"));
        var proposal = await Proposed(admin);
        Assert.Equal(2, proposal.Proposal!.Candidates.Length);
        var scoped = proposal.Proposal with
        {
            Candidates = proposal.Proposal!.Candidates.Select((candidate, index) => candidate with
            {
                FirstDayPlan = index == 0 ? "NORTH-PRIVATE first action" : "SOUTH-PRIVATE first action"
            }).ToArray()
        };
        proposal = await admin.PutAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{proposal.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposal.Version, proposal.Proposal.Revision, scoped));
        var mappings = new[]
        {
            new ChiefProjectMappingDto(proposal.Proposal!.Candidates[0].Id, DemoIds.Workspace),
            new ChiefProjectMappingDto(proposal.Proposal!.Candidates[1].Id, Guid.NewGuid())
        };
        var invalid = new ChiefCommitRequest(proposal.Version, proposal.Proposal.Revision, mappings);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{proposal.Id}/commit", invalid, Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var db = f.Db()) Assert.Empty(await db.ChiefProjects.ToArrayAsync());
        mappings[1] = mappings[1] with { WorkspaceId = second.Id };
        var request = new ChiefCommitRequest(proposal.Version, proposal.Proposal.Revision, mappings);
        var key = Guid.NewGuid();
        var committed = await admin.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{proposal.Id}/commit", request, key);
        Assert.Equal(2, committed.Projects.Length);
        Assert.Equal("NORTH-PRIVATE first action", committed.Projects[0].FirstDayPlan);
        Assert.Equal("SOUTH-PRIVATE first action", committed.Projects[1].FirstDayPlan);
        var north = await admin.GetAsync<ChiefProjectDto>($"{SeedWorkspace}/projects/{committed.Projects[0].Id}");
        var south = await admin.GetAsync<ChiefProjectDto>($"/api/workspaces/{second.Id}/projects/{committed.Projects[1].Id}");
        Assert.DoesNotContain("SOUTH-PRIVATE", north.FirstDayPlan);
        Assert.DoesNotContain("NORTH-PRIVATE", south.FirstDayPlan);
        var replay = await admin.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{proposal.Id}/commit", request, key);
        Assert.Equal(committed.Projects.Select(x => x.Id), replay.Projects.Select(x => x.Id));
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{proposal.Id}/commit", request, Guid.NewGuid()),
            HttpStatusCode.Conflict, "alreadyCommitted");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get,
            $"{SeedWorkspace}/projects/{committed.Projects[0].Id}"), HttpStatusCode.NotFound);
        Assert.Empty((await editor.GetAsync<ChiefTodayDto>("/api/today")).Projects);
        var today = await admin.GetAsync<ChiefTodayDto>("/api/today");
        Assert.Equal(2, today.Projects.Length);
        var first = committed.Projects[0];
        var assignment = Assert.Single(first.Assignments);
        assignment = await admin.PostAsync<ChiefAssignmentDto>(
            $"{SeedWorkspace}/projects/{first.Id}/assignments/{assignment.Id}/start",
            new VersionRequest(assignment.Version));
        Assert.Equal("inProgress", assignment.Status);
        assignment = await admin.PostAsync<ChiefAssignmentDto>(
            $"{SeedWorkspace}/projects/{first.Id}/assignments/{assignment.Id}/complete",
            new ChiefAssignmentCompleteRequest(assignment.Version, "Manual result reviewed."));
        Assert.Equal("completed", assignment.Status);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"{SeedWorkspace}/projects/{first.Id}/assignments/{assignment.Id}/complete",
            new ChiefAssignmentCompleteRequest(assignment.Version - 1, "Again")),
            HttpStatusCode.Conflict, "staleVersion");
        await using (var db = f.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == second.Id && x.ProjectId == committed.Projects[1].Id);
            grant.ExpiresAt = f.Clock.GetUtcNow().AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.Single((await admin.GetAsync<ChiefTodayDto>("/api/today")).Projects);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get,
            $"/api/workspaces/{second.Id}/projects/{committed.Projects[1].Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{proposal.Id}/commit", request, key), HttpStatusCode.NotFound);
        await using (var db = f.Db())
        {
            var member = await db.Memberships.SingleAsync(x => x.WorkspaceId == DemoIds.Workspace && x.AccountId == DemoIds.Admin);
            member.Active = false;
            member.Version++;
            await db.SaveChangesAsync();
        }
        Assert.Empty((await admin.GetAsync<ChiefTodayDto>("/api/today")).Projects);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get,
            $"{SeedWorkspace}/projects/{first.Id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Corrections_and_wrong_workspace_do_not_change_legacy_communications()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var proposal = await Proposed(admin);
        var corrected = proposal.Proposal! with
        {
            FirstDayPlan = "Founder confirmed a revised first-day plan."
        };
        var saved = await admin.PutAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{proposal.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposal.Version, proposal.Proposal!.Revision, corrected));
        Assert.Equal(2, saved.Proposal!.Revision);
        Assert.Equal(corrected.FirstDayPlan, saved.Proposal.FirstDayPlan);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put,
            $"/api/chief/conversations/{proposal.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposal.Version, proposal.Proposal.Revision, corrected)),
            HttpStatusCode.Conflict, "staleVersion");
        var legacy = await admin.GetAsync<ExecutiveDto[]>(SeedWorkspace + "/executives");
        Assert.NotEmpty(legacy);
        await using var db = f.Db();
        Assert.Empty(await db.ChiefProjects.ToArrayAsync());
        Assert.NotEmpty(await db.Executives.ToArrayAsync());
    }

    [Fact]
    public async Task Membership_without_admin_cannot_map_a_proposal_to_a_workspace()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var proposal = await Proposed(editor);
        var mappings = proposal.Proposal!.Candidates.Select(candidate =>
            new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace)).ToArray();

        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post,
            $"/api/chief/conversations/{proposal.Id}/commit",
            new ChiefCommitRequest(proposal.Version, proposal.Proposal.Revision, mappings), Guid.NewGuid()),
            HttpStatusCode.Forbidden);
        await using var db = fixture.Db();
        Assert.Empty(await db.ChiefProjects.ToArrayAsync());
    }

    [Fact]
    public async Task Reactivating_a_member_does_not_restore_old_project_grants()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var founder = await fixture.LoginAsync(DemoIds.Owner);
        await using (var db = fixture.Db())
        {
            var membership = await db.Memberships.SingleAsync(x => x.WorkspaceId == DemoIds.Workspace &&
                x.AccountId == DemoIds.Owner);
            membership.Admin = true;
            membership.Version++;
            await db.SaveChangesAsync();
        }
        var proposal = await Proposed(founder);
        var mappings = proposal.Proposal!.Candidates.Select(candidate =>
            new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace)).ToArray();
        var committed = await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{proposal.Id}/commit",
            new ChiefCommitRequest(proposal.Version, proposal.Proposal.Revision, mappings), Guid.NewGuid());
        var project = committed.Projects[0];
        var assignment = Assert.Single(project.Assignments);
        var member = (await admin.GetAsync<MemberDto[]>(SeedWorkspace + "/members"))
            .Single(x => x.Account.Id == DemoIds.Owner);
        var disabled = await admin.PutAsync<MemberDto>(SeedWorkspace + $"/members/{DemoIds.Owner}",
            new UpdateMemberRequest(member.Version, [], []) { Active = false, ScopedGrants = [] });
        Assert.False(disabled.Active);
        var restored = await admin.PutAsync<MemberDto>(SeedWorkspace + $"/members/{DemoIds.Owner}",
            new UpdateMemberRequest(disabled.Version, [WorkspaceRole.Admin], [])
            { Active = true, ScopedGrants = [] });
        Assert.True(restored.Active);

        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get,
            $"{SeedWorkspace}/projects/{project.Id}"), HttpStatusCode.NotFound);
        Assert.Empty((await founder.GetAsync<ChiefTodayDto>("/api/today")).Projects);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{SeedWorkspace}/projects/{project.Id}/assignments/{assignment.Id}/start",
            new VersionRequest(assignment.Version)), HttpStatusCode.NotFound);
        await using var after = fixture.Db();
        Assert.All(await after.ChiefProjectGrants.Where(x => x.AccountId == DemoIds.Owner).ToArrayAsync(),
            grant => Assert.True(grant.Revoked));
    }
}
