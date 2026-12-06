using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Erio.Api.Auth;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefPlanningSelectionTests
{
    private sealed class CapturingPlanner : IChiefPlanner
    {
        public ChiefPlannerInput? LastInput { get; private set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Block { get; init; }

        public async Task<ChiefPlannerResult> PlanAsync(ChiefPlannerInput input, CancellationToken ct)
        {
            LastInput = input;
            Entered.TrySetResult();
            if (Block) await Release.Task.WaitAsync(ct);
            return await new DeterministicChiefPlanner().PlanAsync(input, ct);
        }
    }

    private static async Task<ChiefSourceDto> UploadAsync(ApiClient user, Guid conversationId, string text)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/chief/conversations/{conversationId}/sources");
        request.Headers.Add("X-CSRF-TOKEN", user.Csrf);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(content, "file", "synthetic.txt");
        request.Content = form;
        return await ApiClient.ReadAsync<ChiefSourceDto>(await user.Http.SendAsync(request));
    }

    [Fact]
    public async Task Private_passage_requires_exact_consent_and_each_destination_acknowledgement_then_deletion_blocks_work()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var founder = await f.LoginAsync(DemoIds.Admin);
        using var other = await f.LoginAsync(DemoIds.Editor);
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Plan two synthetic ventures.", false), Guid.NewGuid());
        var source = await UploadAsync(founder, conversation.Id, "NORTH PRIVATE passage. SOUTH PRIVATE context.");
        var basePath = $"/api/chief/conversations/{conversation.Id}";
        var request = new ChiefPlanningPassageRequest(conversation.Version, source.Id, 0, 21,
            source.Sha256, true);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Post, basePath + "/planning-passages",
            request, Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/planning-passages",
            request with { UseInPlanConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/planning-passages",
            request with { ExpectedSourceSha256 = new string('A', 64) }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleSource");
        var key = Guid.NewGuid();
        var passage = await founder.PostAsync<ChiefPlanningPassageDto>(basePath + "/planning-passages", request, key);
        Assert.Equal("NORTH PRIVATE passage", passage.Text);
        Assert.Equal(passage.Id, (await founder.PostAsync<ChiefPlanningPassageDto>(
            basePath + "/planning-passages", request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/planning-passages",
            request with { Length = 20 }, key), HttpStatusCode.Conflict, "idempotencyConflict");
        Assert.Single(await founder.GetAsync<ChiefPlanningPassageDto[]>(basePath + "/planning-passages"));

        conversation = await founder.GetAsync<ChiefConversationDto>(basePath);
        var available = await founder.PostAsync<ChiefAvailabilitySelectionDto>(basePath + "/availability-selections",
            new ChiefAvailabilitySelectionRequest(conversation.Version, "manual",
                DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddHours(2), null, true), Guid.NewGuid());
        Assert.Equal("manual", available.Kind);
        conversation = await founder.PostAsync<ChiefConversationDto>(basePath + "/plan", new ChiefPlanRequest(true));
        Assert.Equal("question", conversation.Status);
        conversation = await founder.PostAsync<ChiefConversationDto>(basePath + "/turns",
            new ChiefTurnRequest(conversation.Version, "Venture North\nVenture South"), Guid.NewGuid());
        Assert.Equal([passage.Id], conversation.Proposal!.InputManifest!.PassageIds);
        Assert.Equal([available.Id], conversation.Proposal.InputManifest.AvailabilitySelectionIds);
        Assert.All(conversation.Proposal.Candidates, x => Assert.Contains(x.Context,
            context => context.Provenance == "selectedSource" && context.PlanningPassageId == passage.Id));
        var tampered = conversation.Proposal with
        {
            Candidates = conversation.Proposal.Candidates.Select((x, i) => i == 0 ? x with
            {
                Context = x.Context.Select(context => context.Provenance == "selectedSource" ?
                    context with { PlanningPassageId = Guid.NewGuid() } : context).ToArray()
            } : x).ToArray()
        };
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Put, basePath + "/proposal",
            new ChiefProposalCorrectionRequest(conversation.Version, conversation.Proposal.Revision, tampered)),
            HttpStatusCode.BadRequest);
        var laundered = tampered with
        {
            Candidates = tampered.Candidates.Select((x, i) => i == 0 ? x with
            {
                Context = x.Context.Select(context => context.PlanningPassageId is not null ?
                    context with { Provenance = "confirmed", UserTurnNumber = 2 } : context).ToArray()
            } : x).ToArray()
        };
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Put, basePath + "/proposal",
            new ChiefProposalCorrectionRequest(conversation.Version, conversation.Proposal.Revision, laundered)),
            HttpStatusCode.BadRequest);
        var org = await founder.PostAsync<OrganizationDto>("/api/organizations", new CreateOrganizationRequest("Second synthetic org"));
        var second = await founder.PostAsync<WorkspaceDto>("/api/workspaces",
            new CreateWorkspaceRequest(org.Id, "Second synthetic venture"));
        var mappings = conversation.Proposal.Candidates.Select((x, i) =>
            new ChiefProjectMappingDto(x.Id, i == 0 ? DemoIds.Workspace : second.Id,
                i == 0 ? [passage.Id] : [])).ToArray();
        var commit = new ChiefCommitRequest(conversation.Version, conversation.Proposal.Revision, mappings);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/commit",
            commit, Guid.NewGuid()), HttpStatusCode.BadRequest);
        mappings[1] = mappings[1] with { AcknowledgedPlanningPassageIds = [passage.Id, passage.Id] };
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/commit",
            commit with { Projects = mappings }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await using (var db = f.Db()) Assert.Empty(await db.ChiefProjects.ToArrayAsync());
        mappings[1] = mappings[1] with { AcknowledgedPlanningPassageIds = [passage.Id] };
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/commit",
            commit with { Projects = mappings }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        mappings[0] = mappings[0] with { AcknowledgedAvailabilitySelectionIds = [available.Id] };
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, basePath + "/commit",
            commit with { Projects = mappings }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        mappings[1] = mappings[1] with { AcknowledgedAvailabilitySelectionIds = [available.Id] };
        var committed = await founder.PostAsync<ChiefCommitDto>(basePath + "/commit",
            commit with { Projects = mappings }, Guid.NewGuid());
        Assert.Equal(2, committed.Projects.Length);
        await using (var db = f.Db())
        {
            Assert.Equal(2, await db.ChiefProjectPlanningLineages.CountAsync());
            Assert.Equal(2, await db.ChiefProjectAvailabilityLineages.CountAsync());
        }

        var unrelatedStart = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Independent synthetic goal", true), Guid.NewGuid());
        var unrelatedProposal = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{unrelatedStart.Id}/turns",
            new ChiefTurnRequest(unrelatedStart.Version, "Unrelated Venture"), Guid.NewGuid());
        var unrelated = await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{unrelatedStart.Id}/commit",
            new ChiefCommitRequest(unrelatedProposal.Version, unrelatedProposal.Proposal!.Revision,
                [new ChiefProjectMappingDto(unrelatedProposal.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid());

        await ApiClient.ReadAsync<object>(await founder.SendAsync(HttpMethod.Delete,
            $"{basePath}/sources/{source.Id}"));
        Assert.Empty(await founder.GetAsync<ChiefPlanningPassageDto[]>(basePath + "/planning-passages"));
        var today = await founder.GetAsync<ChiefTodayDto>("/api/today");
        Assert.Equal(3, today.Projects.Length);
        Assert.All(today.Projects.Where(x => x.SourceConversationId == conversation.Id), x =>
        {
            Assert.Equal("sourceRevoked", x.Status);
            Assert.Empty(x.FirstDayPlan);
            Assert.Empty(x.Goal);
            Assert.Empty(Assert.Single(x.Assignments).Title);
        });
        Assert.Equal("active", today.Projects.Single(x => x.Id == unrelated.Projects[0].Id).Status);
        var first = committed.Projects[0];
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{first.WorkspaceId}/projects/{first.Id}/assignments/{first.Assignments[0].Id}/start",
            new VersionRequest(first.Assignments[0].Version)), HttpStatusCode.Conflict, "projectSourceRevoked");
        await using var after = f.Db();
        Assert.All(await after.ChiefPlanningPassages.ToArrayAsync(), x =>
        {
            Assert.NotNull(x.RevokedAt);
            Assert.Empty(x.Text);
        });
        Assert.All(await after.ChiefPlanVersions.Where(x => x.ProjectId != unrelated.Projects[0].Id).ToArrayAsync(),
            x => Assert.Empty(x.FirstDayPlan));
        Assert.All(await after.ChiefGoals.Where(x => x.ProjectId != unrelated.Projects[0].Id).ToArrayAsync(),
            x => Assert.Empty(x.Text));
        Assert.All(await after.ChiefCommitReceipts.Where(x => x.ConversationId == conversation.Id).ToArrayAsync(),
            x => Assert.DoesNotContain("NORTH PRIVATE", x.ResultJson));
    }

    [Fact]
    public async Task Revocation_invalidates_proposal_and_retries_are_bound_to_selection_version()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var founder = await f.LoginAsync(DemoIds.Admin);
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Plan a synthetic venture.", false), Guid.NewGuid());
        var source = await UploadAsync(founder, conversation.Id, "Synthetic private passage");
        var path = $"/api/chief/conversations/{conversation.Id}";
        var passage = await founder.PostAsync<ChiefPlanningPassageDto>(path + "/planning-passages",
            new ChiefPlanningPassageRequest(conversation.Version, source.Id, 0, 17, source.Sha256, true), Guid.NewGuid());
        conversation = await founder.PostAsync<ChiefConversationDto>(path + "/plan", new ChiefPlanRequest(true));
        conversation = await founder.PostAsync<ChiefConversationDto>(path + "/turns",
            new ChiefTurnRequest(conversation.Version, "Synthetic venture"), Guid.NewGuid());
        Assert.Equal("proposed", conversation.Status);
        var deletePath = $"{path}/planning-passages/{passage.Id}?expectedVersion={conversation.Version}";
        var key = Guid.NewGuid();
        using (var response = await founder.SendAsync(HttpMethod.Delete, deletePath, key: key))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await founder.SendAsync(HttpMethod.Delete, deletePath, key: key))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        conversation = await founder.GetAsync<ChiefConversationDto>(path);
        Assert.Equal("plannerFailed", conversation.Status);
        Assert.Null(conversation.Proposal);
        Assert.Empty(await founder.GetAsync<ChiefPlanningPassageDto[]>(path + "/planning-passages"));
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path + "/commit",
            new ChiefCommitRequest(conversation.Version - 1, 1, []), Guid.NewGuid()), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Committed_availability_requires_destination_acknowledgement_and_revocation_redacts_work()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var founder = await f.LoginAsync(DemoIds.Admin);
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic scheduling goal", false), Guid.NewGuid());
        var path = $"/api/chief/conversations/{conversation.Id}";
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var selection = await founder.PostAsync<ChiefAvailabilitySelectionDto>(path + "/availability-selections",
            new ChiefAvailabilitySelectionRequest(conversation.Version, "manual", start,
                start.AddHours(2), null, true), Guid.NewGuid());
        conversation = await founder.PostAsync<ChiefConversationDto>(path + "/plan", new ChiefPlanRequest(true));
        conversation = await founder.PostAsync<ChiefConversationDto>(path + "/turns",
            new ChiefTurnRequest(conversation.Version, "Synthetic venture with founder window"), Guid.NewGuid());
        var candidate = Assert.Single(conversation.Proposal!.Candidates);
        var request = new ChiefCommitRequest(conversation.Version, conversation.Proposal.Revision,
            [new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace)]);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path + "/commit",
            request, Guid.NewGuid()), HttpStatusCode.BadRequest);
        request = request with
        {
            Projects = [new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace,
            AcknowledgedAvailabilitySelectionIds: [selection.Id])]
        };
        var committed = await founder.PostAsync<ChiefCommitDto>(path + "/commit", request, Guid.NewGuid());
        var project = Assert.Single(committed.Projects);
        await using (var db = f.Db())
            Assert.Single(await db.ChiefProjectAvailabilityLineages.ToArrayAsync());
        var current = await founder.GetAsync<ChiefConversationDto>(path);
        using (var response = await founder.SendAsync(HttpMethod.Delete,
            $"{path}/availability-selections/{selection.Id}?expectedVersion={current.Version}",
            key: Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await founder.GetAsync<ChiefConversationDto>(path);
        Assert.Equal("sourceRevoked", after.Status);
        Assert.Null(after.Proposal);
        var redacted = await founder.GetAsync<ChiefProjectDto>(
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}");
        Assert.Equal("sourceRevoked", redacted.Status);
        Assert.Empty(redacted.Goal);
        Assert.Empty(redacted.FirstDayPlan);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/assignments/{project.Assignments[0].Id}/start",
            new VersionRequest(project.Assignments[0].Version)), HttpStatusCode.Conflict, "projectSourceRevoked");
        await using var final = f.Db();
        Assert.All(await final.ChiefPlanVersions.Where(x => x.ProjectId == project.Id).ToArrayAsync(),
            x => Assert.Empty(x.FirstDayPlan));
        Assert.All(await final.ChiefCommitReceipts.Where(x => x.ConversationId == conversation.Id).ToArrayAsync(),
            x => Assert.DoesNotContain("Synthetic venture", x.ResultJson));
    }

    [Fact]
    public async Task Planner_receives_only_selected_passage_and_stale_response_cannot_restore_revoked_input()
    {
        var planner = new CapturingPlanner { Block = true };
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.ChiefPlanner = planner);
        using var founder = await f.LoginAsync(DemoIds.Admin);
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic goal", false), Guid.NewGuid());
        var selectedSource = await UploadAsync(founder, conversation.Id, "SELECTED private context");
        var inertSource = await UploadAsync(founder, conversation.Id, "INERT private context");
        var path = $"/api/chief/conversations/{conversation.Id}";
        var selected = await founder.PostAsync<ChiefPlanningPassageDto>(path + "/planning-passages",
            new ChiefPlanningPassageRequest(conversation.Version, selectedSource.Id, 0, 16,
                selectedSource.Sha256, true), Guid.NewGuid());
        var pending = founder.SendAsync(HttpMethod.Post, path + "/plan", new ChiefPlanRequest(true));
        await planner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(selected.Id, Assert.Single(planner.LastInput!.Passages!).Id);
        Assert.DoesNotContain("INERT", Assert.Single(planner.LastInput.Passages!).Text);
        Assert.Equal("selectedPrivateSource", Assert.Single(planner.LastInput.Passages!).Provenance);
        var during = await founder.GetAsync<ChiefConversationDto>(path);
        var deletePath = $"{path}/planning-passages/{selected.Id}?expectedVersion={during.Version}";
        using (var response = await founder.SendAsync(HttpMethod.Delete, deletePath, key: Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        planner.Release.TrySetResult();
        await ApiClient.ProblemAsync(await pending, HttpStatusCode.Conflict, "staleVersion");
        var after = await founder.GetAsync<ChiefConversationDto>(path);
        Assert.Equal("plannerFailed", after.Status);
        Assert.Null(after.Proposal);
        Assert.Empty(await founder.GetAsync<ChiefPlanningPassageDto[]>(path + "/planning-passages"));
        Assert.Equal(2, (await founder.GetAsync<ChiefSourceSummaryDto[]>(path + "/sources")).Length);
        _ = inertSource;
    }
}
