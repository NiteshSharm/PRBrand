using System.Net;
using System.Text.Json.Nodes;
using Erio.Api.Auth;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefFirstDayTests
{
    private static string ProjectPath(Guid workspaceId, Guid projectId) =>
        $"/api/workspaces/{workspaceId}/projects/{projectId}";

    private static async Task<ChiefConversationDto> Proposed(ApiClient user)
    {
        var started = await user.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Plan my synthetic ventures.", true), Guid.NewGuid());
        var proposed = await user.PostAsync<ChiefConversationDto>($"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Venture North\nVenture South"), Guid.NewGuid());
        Assert.All(proposed.Proposal!.Candidates, x =>
        {
            Assert.Equal("unset", x.DueBasis);
            Assert.Null(x.DueAtUtc);
            Assert.Equal("founder", x.FirstActionOwner);
        });
        return proposed;
    }

    [Fact]
    public async Task Correction_rejects_inconsistent_due_and_duplicate_decision_options()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var proposed = await Proposed(admin);
        var candidate = proposed.Proposal!.Candidates[0];
        var invalidDue = proposed.Proposal with
        {
            Candidates = [candidate with { DueBasis = "founderConfirmed" }, proposed.Proposal.Candidates[1]]
        };
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put,
            $"/api/chief/conversations/{proposed.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposed.Version, proposed.Proposal.Revision, invalidDue)),
            HttpStatusCode.BadRequest);
        var invalidDecision = proposed.Proposal with
        {
            Candidates = [candidate with
            {
                Decision = new ChiefDecisionSuggestionDto("Pick a route",
                    [new("same", "A"), new("same", "B")])
            }, proposed.Proposal.Candidates[1]]
        };
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put,
            $"/api/chief/conversations/{proposed.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposed.Version, proposed.Proposal.Revision, invalidDecision)),
            HttpStatusCode.BadRequest);
        Assert.Equal(proposed.Version,
            (await admin.GetAsync<ChiefConversationDto>($"/api/chief/conversations/{proposed.Id}")).Version);
    }

    [Fact]
    public async Task Corrected_due_and_decision_are_scoped_versioned_and_audited()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var proposed = await Proposed(admin);
        var due = DateTimeOffset.UtcNow.AddDays(2);
        var candidates = proposed.Proposal!.Candidates.Select((candidate, i) => candidate with
        {
            DueAtUtc = i == 0 ? due : due.AddDays(-1),
            DueBasis = i == 0 ? "founderConfirmed" : "suggested",
            PriorityReason = i == 0 ? "Founder confirmed a near deadline." : "Suggested next action.",
            FirstActionOwner = i == 0 ? "unassigned" : "founder",
            Decision = new ChiefDecisionSuggestionDto("Which first route should we take?",
                [new("route-a", "Route A"), new("route-b", "Route B")])
        }).ToArray();
        proposed = await admin.PutAsync<ChiefConversationDto>($"/api/chief/conversations/{proposed.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposed.Version, proposed.Proposal.Revision,
                proposed.Proposal with { Candidates = candidates }));
        var committed = await admin.PostAsync<ChiefCommitDto>($"/api/chief/conversations/{proposed.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                candidates.Select(x => new ChiefProjectMappingDto(x.Id, DemoIds.Workspace)).ToArray()), Guid.NewGuid());
        var north = committed.Projects.Single(x => x.Title == "Venture North");
        var south = committed.Projects.Single(x => x.Title == "Venture South");
        Assert.Equal("founderConfirmed", north.DueBasis);
        Assert.Equal(due, north.DueAtUtc);
        Assert.Null(Assert.Single(north.Assignments).OwnerAccountId);
        Assert.Equal("open", north.Decision!.Status);
        Assert.Equal(north.Id, (await admin.GetAsync<ChiefTodayDto>("/api/today")).Projects[0].Id);
        var northPath = ProjectPath(DemoIds.Workspace, north.Id);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"{northPath}/assignments/{north.Assignments[0].Id}/start",
            new VersionRequest(north.Assignments[0].Version)), HttpStatusCode.Conflict, "assignmentUnassigned");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"{northPath}/assignments/{north.Assignments[0].Id}/complete",
            new ChiefAssignmentCompleteRequest(north.Assignments[0].Version, "Invalid")),
            HttpStatusCode.Conflict, "assignmentUnassigned");
        var claimPath = $"{northPath}/assignments/{north.Assignments[0].Id}/claim";
        await using (var grantDb = f.Db())
        {
            var grant = await grantDb.ChiefProjectGrants.SingleAsync(x => x.ProjectId == north.Id);
            grant.CanExecute = false;
            await grantDb.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, claimPath,
            new VersionRequest(north.Assignments[0].Version), Guid.NewGuid()), HttpStatusCode.NotFound);
        await using (var grantDb = f.Db())
        {
            var grant = await grantDb.ChiefProjectGrants.SingleAsync(x => x.ProjectId == north.Id);
            grant.CanExecute = true;
            await grantDb.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, claimPath,
            new VersionRequest(north.Assignments[0].Version + 1), Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        using var editor = await f.LoginAsync(DemoIds.Editor);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, claimPath,
            new VersionRequest(north.Assignments[0].Version), Guid.NewGuid()), HttpStatusCode.NotFound);
        using var secondSession = await f.LoginAsync(DemoIds.Admin);
        var claimKey = Guid.NewGuid();
        var losingKey = Guid.NewGuid();
        var competingClaims = await Task.WhenAll(
            admin.SendAsync(HttpMethod.Post, claimPath, new VersionRequest(north.Assignments[0].Version), claimKey),
            secondSession.SendAsync(HttpMethod.Post, claimPath,
                new VersionRequest(north.Assignments[0].Version), losingKey));
        Assert.Equal(1, competingClaims.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, competingClaims.Count(x => x.StatusCode == HttpStatusCode.Conflict));
        foreach (var response in competingClaims) response.Dispose();
        var winningKey = competingClaims[0].StatusCode == HttpStatusCode.OK ? claimKey : losingKey;
        var claimed = await admin.PostAsync<ChiefAssignmentDto>(claimPath,
            new VersionRequest(north.Assignments[0].Version), winningKey);
        Assert.Equal(DemoIds.Admin, claimed.OwnerAccountId);
        Assert.Equal(north.Assignments[0].Version + 1, claimed.Version);
        await using (var grantDb = f.Db())
        {
            var grant = await grantDb.ChiefProjectGrants.SingleAsync(x => x.ProjectId == north.Id);
            grant.CanExecute = false;
            await grantDb.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, claimPath,
            new VersionRequest(north.Assignments[0].Version), winningKey), HttpStatusCode.NotFound);
        await using (var grantDb = f.Db())
        {
            var grant = await grantDb.ChiefProjectGrants.SingleAsync(x => x.ProjectId == north.Id);
            grant.CanExecute = true;
            await grantDb.SaveChangesAsync();
        }
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, claimPath,
            new VersionRequest(north.Assignments[0].Version), Guid.NewGuid()),
            HttpStatusCode.Conflict, "assignmentClaimed");
        claimed = await admin.PostAsync<ChiefAssignmentDto>(
            $"{northPath}/assignments/{claimed.Id}/start", new VersionRequest(claimed.Version));
        Assert.Equal("inProgress", claimed.Status);

        var decisionPath = $"{northPath}/decisions/{north.Decision.Id}/resolve";
        var request = new ChiefDecisionResolveRequest(north.Decision.Version, "route-a");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            decisionPath.Replace(north.Id.ToString(), south.Id.ToString()), request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            decisionPath.Replace(DemoIds.Workspace.ToString(), Guid.NewGuid().ToString()), request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, decisionPath,
            request with { ExpectedVersion = request.ExpectedVersion + 1 }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        var key = Guid.NewGuid();
        var resolved = await admin.PostAsync<ChiefDecisionDto>(decisionPath, request, key);
        Assert.Equal("resolved", resolved.Status);
        Assert.Equal("route-a", resolved.ResolvedOptionId);
        var replay = await admin.PostAsync<ChiefDecisionDto>(decisionPath, request, key);
        Assert.Equal(resolved.Id, replay.Id);
        Assert.Equal(resolved.Version, replay.Version);
        Assert.Equal(resolved.ResolvedOptionId, replay.ResolvedOptionId);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, decisionPath,
            request with { OptionId = "route-b" }, key), HttpStatusCode.Conflict, "alreadyResolved");
        Assert.Equal("resolved", (await admin.GetAsync<ChiefProjectDto>(northPath)).Decision!.Status);
        await using var db = f.Db();
        Assert.Single(await db.AuditEvents.Where(x => x.Action == "chief.decision.resolved" &&
            x.ResourceId == north.Decision.Id).ToArrayAsync());
        Assert.Single(await db.AuditEvents.Where(x => x.Action == "chief.assignment.claimed" &&
            x.ResourceId == north.Assignments[0].Id).ToArrayAsync());
        var southGrant = await db.ChiefProjectGrants.SingleAsync(x => x.ProjectId == south.Id);
        southGrant.Revoked = true;
        await db.SaveChangesAsync();
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post,
            $"{ProjectPath(DemoIds.Workspace, south.Id)}/decisions/{south.Decision!.Id}/resolve",
            new ChiefDecisionResolveRequest(south.Decision.Version, "route-a"), Guid.NewGuid()),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Old_proposal_json_commits_with_founder_assignment_and_no_decision()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var proposed = await Proposed(admin);
        await using (var db = f.Db())
        {
            var stored = await db.ChiefProposals.SingleAsync(x => x.ConversationId == proposed.Id &&
                x.Revision == proposed.Proposal!.Revision);
            var root = JsonNode.Parse(stored.Json)!.AsObject();
            foreach (var candidate in root["candidates"]!.AsArray())
            {
                var legacyCandidate = candidate!.AsObject();
                legacyCandidate.Remove("dueAtUtc");
                legacyCandidate.Remove("dueBasis");
                legacyCandidate.Remove("priorityReason");
                legacyCandidate.Remove("firstActionOwner");
                legacyCandidate.Remove("decision");
            }
            stored.Json = root.ToJsonString();
            await db.SaveChangesAsync();
        }
        var old = await admin.GetAsync<ChiefConversationDto>($"/api/chief/conversations/{proposed.Id}");
        Assert.All(old.Proposal!.Candidates, x =>
        {
            Assert.Equal("unset", x.DueBasis);
            Assert.Equal("founder", x.FirstActionOwner);
            Assert.Null(x.Decision);
        });
        var committed = await admin.PostAsync<ChiefCommitDto>($"/api/chief/conversations/{old.Id}/commit",
            new ChiefCommitRequest(old.Version, old.Proposal.Revision,
                old.Proposal.Candidates.Select(x => new ChiefProjectMappingDto(x.Id, DemoIds.Workspace)).ToArray()),
            Guid.NewGuid());
        Assert.All(committed.Projects, x =>
        {
            Assert.Null(x.DueAtUtc);
            Assert.Equal("unset", x.DueBasis);
            Assert.Null(x.Decision);
            Assert.Equal(DemoIds.Admin, Assert.Single(x.Assignments).OwnerAccountId);
        });
    }
}
