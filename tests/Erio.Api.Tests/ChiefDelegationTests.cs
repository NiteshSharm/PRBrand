using System.Net;
using Erio.Contracts;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefDelegationTests
{
    [Fact]
    public async Task Delegated_work_requires_explicit_grant_acceptance_submission_and_manager_review()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var worker = await fixture.LoginAsync(DemoIds.Editor);
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Create a synthetic operations project.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic operations venture"), Guid.NewGuid());
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        var root = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}";
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Get, root), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Get, root + "/delegation-candidates"),
            HttpStatusCode.NotFound);
        var candidates = await founder.GetAsync<ChiefDelegationCandidateDto[]>(root + "/delegation-candidates");
        Assert.Contains(candidates, x => x.AccountId == DemoIds.Editor);
        var body = new ChiefDelegationRequest(project.Version, DemoIds.Editor,
            "Compare two suppliers", "Return a sourced comparison for review.", 30);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, root + "/assignments", body,
            Guid.NewGuid()), HttpStatusCode.NotFound);
        var key = Guid.NewGuid();
        var offered = await founder.PostAsync<ChiefAssignmentDto>(root + "/assignments", body, key);
        Assert.Equal("offered", offered.Status);
        Assert.Equal(offered.Id, (await founder.PostAsync<ChiefAssignmentDto>(root + "/assignments", body, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, root + "/assignments",
            body with { Title = "Different work" }, key), HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, root + "/assignments", body,
            Guid.NewGuid()), HttpStatusCode.Conflict);
        var workerProject = await worker.GetAsync<ChiefProjectDto>(root);
        Assert.False(workerProject.CanManage);
        Assert.Contains(workerProject.Assignments, x => x.Id == offered.Id);
        var assignment = root + $"/assignments/{offered.Id}";
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, assignment + "/accept",
            new VersionRequest(offered.Version)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, assignment + "/start",
            new VersionRequest(offered.Version)), HttpStatusCode.Conflict);
        var accepted = await worker.PostAsync<ChiefAssignmentDto>(assignment + "/accept",
            new VersionRequest(offered.Version));
        Assert.Equal("planned", accepted.Status);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, assignment + "/accept",
            new VersionRequest(offered.Version)), HttpStatusCode.Conflict);
        var running = await worker.PostAsync<ChiefAssignmentDto>(assignment + "/start",
            new VersionRequest(accepted.Version));
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, assignment + "/complete",
            new ChiefAssignmentCompleteRequest(running.Version, "Bypass review")), HttpStatusCode.Conflict);
        var submitted = await worker.PostAsync<ChiefAssignmentDto>(assignment + "/submit",
            new ChiefAssignmentCompleteRequest(running.Version, "Supplier A has a documented delivery window."));
        Assert.Equal("submitted", submitted.Status);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, assignment + "/review",
            new ChiefAssignmentReviewRequest(submitted.Version, true, "")), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, assignment + "/review",
            new ChiefAssignmentReviewRequest(submitted.Version, false, "")), HttpStatusCode.BadRequest);
        var changes = await founder.PostAsync<ChiefAssignmentDto>(assignment + "/review",
            new ChiefAssignmentReviewRequest(submitted.Version, false, "Add a source for supplier B."));
        Assert.Equal("changesRequested", changes.Status);
        Assert.Equal("Add a source for supplier B.", changes.ReviewNote);
        var resumed = await worker.PostAsync<ChiefAssignmentDto>(assignment + "/start",
            new VersionRequest(changes.Version));
        var resubmitted = await worker.PostAsync<ChiefAssignmentDto>(assignment + "/submit",
            new ChiefAssignmentCompleteRequest(resumed.Version, "Both supplier claims now have sources."));
        var approved = await founder.PostAsync<ChiefAssignmentDto>(assignment + "/review",
            new ChiefAssignmentReviewRequest(resubmitted.Version, true, "Checked."));
        Assert.Equal("approved", approved.Status);
        Assert.Equal(DemoIds.Admin, approved.ReviewedByAccountId);
        Assert.NotNull(approved.ReviewedAt);
        Assert.Contains((await founder.GetAsync<ChiefProjectDto>(root)).Assignments,
            x => x.Id == offered.Id && x.Status == "approved");
        var currentProject = await founder.GetAsync<ChiefProjectDto>(root);
        var declinedOffer = await founder.PostAsync<ChiefAssignmentDto>(root + "/assignments",
            body with { ExpectedProjectVersion = currentProject.Version, Title = "Optional follow-up" }, Guid.NewGuid());
        var declined = await worker.PostAsync<ChiefAssignmentDto>(
            root + $"/assignments/{declinedOffer.Id}/decline", new VersionRequest(declinedOffer.Version));
        Assert.Equal("declined", declined.Status);
        currentProject = await founder.GetAsync<ChiefProjectDto>(root);
        var pendingOffer = await founder.PostAsync<ChiefAssignmentDto>(root + "/assignments",
            body with { ExpectedProjectVersion = currentProject.Version, Title = "Future supplier check" }, Guid.NewGuid());
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Get, root + "/grants"),
            HttpStatusCode.NotFound);
        var grant = Assert.Single(await founder.GetAsync<ChiefProjectGrantDto[]>(root + "/grants"),
            x => x.AccountId == DemoIds.Editor);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            root + $"/grants/{DemoIds.Editor}/revoke", new VersionRequest(grant.Version - 1)),
            HttpStatusCode.Conflict);
        var revoked = await founder.PostAsync<ChiefProjectGrantDto>(
            root + $"/grants/{DemoIds.Editor}/revoke", new VersionRequest(grant.Version));
        Assert.True(revoked.Revoked);
        Assert.Contains((await founder.GetAsync<ChiefProjectDto>(root)).Assignments,
            x => x.Id == pendingOffer.Id && x.Status == "blocked");
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Get, root), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await worker.SendAsync(HttpMethod.Post, assignment + "/start",
            new VersionRequest(approved.Version)), HttpStatusCode.NotFound);
    }
}
