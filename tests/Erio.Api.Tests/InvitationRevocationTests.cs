using System.Net;
using Erio.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class InvitationRevocationTests
{
    private const string W = "/api/workspaces/20000000-0000-0000-0000-000000000001";
    private const string E = SqlApiFixture.Scope;
    private const string Email = "revocation-recipient@example.invalid";

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Earlier_pending_invitation_cannot_undo_role_withdrawal_or_deactivation(
        bool deactivate, bool adminInvitation)
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var recipient = await fixture.LoginOidcAsync("revocation-recipient", Email);
        var member = await EstablishEditor(fixture, admin, recipient);
        var old = await Invite(fixture, admin, adminInvitation ? [WorkspaceRole.Admin] : [WorkspaceRole.Editor]);
        var removed = await admin.PutAsync<MemberDto>($"{W}/members/{member.Account.Id}",
            Withdraw(member.Version, deactivate));

        await ApiClient.ProblemAsync(await recipient.SendAsync(
            HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(old.Token)),
            HttpStatusCode.Conflict, "invitationUnavailable");
        var current = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == member.Account.Id);
        Assert.Equal(removed.Version, current.Version);
        Assert.Equal(!deactivate, current.Active);
        Assert.Empty(current.Roles);
        Assert.Empty(current.ScopedGrants);
        var oldState = (await admin.GetAsync<InvitationDto[]>(W + "/invitations"))
            .Single(invitation => invitation.Id == old.Invitation.Id);
        Assert.Equal("revoked", oldState.Status);

        var fresh = await Invite(fixture, admin, [WorkspaceRole.Approver]);
        await recipient.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(fresh.Token));
        current = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == member.Account.Id);
        Assert.True(current.Active);
        Assert.Equal([WorkspaceRole.Approver], current.Roles);
        Assert.Equal([WorkspaceRole.Approver], Assert.Single(current.ScopedGrants).Roles);
        await using var db = fixture.Db();
        Assert.Single(await db.AuditEvents.Where(a =>
            a.ResourceId == old.Invitation.Id && a.Action == "invitation.revoked.permissionWithdrawal").ToArrayAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Acceptance_and_deactivation_obey_both_real_SQL_guard_orders(bool deactivateFirst)
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var recipient = await fixture.LoginOidcAsync("revocation-recipient", Email);
        var member = await EstablishEditor(fixture, admin, recipient);
        var invitation = await Invite(fixture, admin, [WorkspaceRole.Editor]);
        Task<HttpResponseMessage> Accept() => recipient.SendAsync(
            HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(invitation.Token));
        Task<HttpResponseMessage> Deactivate() => admin.SendAsync(
            HttpMethod.Put, $"{W}/members/{member.Account.Id}", Withdraw(member.Version, true));

        fixture.Barrier.Arm();
        var first = deactivateFirst ? Deactivate() : Accept();
        var holding = await fixture.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(15));
        var second = deactivateFirst ? Accept() : Deactivate();
        var blocked = await fixture.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(15));
        try { await AssertSqlBlocked(fixture, holding, blocked, second); }
        finally { fixture.Barrier.Release(); }
        if (deactivateFirst)
        {
            Assert.False((await ApiClient.ReadAsync<MemberDto>(await first)).Active);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "invitationUnavailable");
        }
        else
        {
            await ApiClient.ReadAsync<WorkspaceDto>(await first);
            Assert.False((await ApiClient.ReadAsync<MemberDto>(await second)).Active);
        }
        var after = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == member.Account.Id);
        Assert.False(after.Active);
        Assert.Empty(after.Roles);
        await ApiClient.ProblemAsync(await recipient.SendAsync(
            HttpMethod.Get, W + "/executives"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Earlier_pending_admin_invitation_cannot_undo_actual_admin_demotion()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var recipient = await fixture.LoginOidcAsync("revocation-recipient", Email);
        var initial = await Invite(fixture, admin, [WorkspaceRole.Admin]);
        await recipient.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(initial.Token));
        var member = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Email == Email);
        Assert.Contains(WorkspaceRole.Admin, member.Roles);
        var old = await Invite(fixture, admin, [WorkspaceRole.Admin]);
        await admin.PutAsync<MemberDto>($"{W}/members/{member.Account.Id}",
            new UpdateMemberRequest(member.Version, [], []) { ScopedGrants = [], Active = true });
        await ApiClient.ProblemAsync(await recipient.SendAsync(
            HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(old.Token)),
            HttpStatusCode.Conflict, "invitationUnavailable");
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Get, W + "/members"), HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("changed-recipient@example.invalid")]
    public async Task Changing_the_same_OIDC_accounts_email_cannot_evade_an_invitation_withdrawal(string changedEmail)
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var original = await fixture.LoginOidcAsync("revocation-recipient", Email);
        var member = await EstablishEditor(fixture, admin, original);
        var old = await Invite(fixture, admin, [WorkspaceRole.Admin]);
        using var changed = await fixture.LoginOidcAsync("revocation-recipient", changedEmail);
        await admin.PutAsync<MemberDto>($"{W}/members/{member.Account.Id}", Withdraw(member.Version, true));
        using var restoredEmail = await fixture.LoginOidcAsync("revocation-recipient", Email);
        await ApiClient.ProblemAsync(await restoredEmail.SendAsync(
            HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(old.Token)),
            HttpStatusCode.Conflict, "invitationUnavailable");
        var withdrawn = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == member.Account.Id);
        Assert.False(withdrawn.Active);
        Assert.Empty(withdrawn.Roles);
        var fresh = await Invite(fixture, admin, [WorkspaceRole.Approver]);
        await restoredEmail.PostAsync<WorkspaceDto>(
            "/api/invitations/accept", new AcceptInvitationRequest(fresh.Token));
        var current = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == member.Account.Id);
        Assert.True(current.Active);
        Assert.Equal([WorkspaceRole.Approver], current.Roles);
    }

    [Fact]
    public async Task Old_invitation_cannot_restore_an_editor_to_replay_an_approved_export()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        using var recipient = await fixture.LoginOidcAsync("revocation-recipient", Email);
        var member = await EstablishEditor(fixture, admin, recipient);
        const string quote = "I favor small operational experiments.";
        var insight = await owner.PostAsync<InsightDto>(E + "/insights",
            new CreateInsightRequest(quote, "Synthetic executive", "Private context", "Synthetic interview",
                DateTimeOffset.UtcNow, "Operations"));
        var excerpt = await owner.PostAsync<ExcerptDto>(E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, 0, quote.Length, "Reviewed public context"));
        await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{excerpt.Id}/clear",
            new ClearanceRequest(excerpt.Version, "Explicitly cleared synthetic excerpt."));
        var draft = await recipient.PostAsync<DraftDto>(E + "/drafts",
            new CreateDraftRequest("Synthetic approval", ContentFormat.LinkedIn, "Operations leaders",
                "Thoughtful", "A firsthand perspective", [excerpt.Id], []));
        foreach (var claim in draft.Claims.ToArray())
            draft = await recipient.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id,
                    EvidenceCheck.Supported, claim.EvidenceIds, "Reviewed the exact cleared synthetic statement."));
        draft = await recipient.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Please review."));
        draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/approve",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Exact version reviewed."));
        var export = new ExportRequest(draft.Version, draft.CurrentVersionId, draft.Approval!.Id);
        var key = Guid.NewGuid();
        var receipt = await recipient.PostAsync<ExportDto>($"{E}/drafts/{draft.Id}/export", export, key);
        Assert.Equal(quote, receipt.Text);
        var old = await Invite(fixture, admin, [WorkspaceRole.Editor]);
        await admin.PutAsync<MemberDto>($"{W}/members/{member.Account.Id}", Withdraw(member.Version, false));
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post,
            "/api/invitations/accept", new AcceptInvitationRequest(old.Token)),
            HttpStatusCode.Conflict, "invitationUnavailable");
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post,
            $"{E}/drafts/{draft.Id}/export", export, key), HttpStatusCode.NotFound);
        await using var db = fixture.Db();
        Assert.Single(await db.ExportReceipts.ToArrayAsync());
    }

    private static UpdateMemberRequest Withdraw(int version, bool deactivate) =>
        new(version, [], []) { ScopedGrants = [], Active = !deactivate };

    private static Task<CreatedInvitationDto> Invite(
        SqlApiFixture fixture, ApiClient admin, IReadOnlyList<WorkspaceRole> roles) =>
        admin.PostAsync<CreatedInvitationDto>(W + "/invitations",
            new CreateInvitationRequest(Email,
                roles.Contains(WorkspaceRole.Admin) ? [WorkspaceRole.Admin] : [], [],
                fixture.Clock.GetUtcNow().AddHours(2))
            {
                ScopedGrants = roles.Contains(WorkspaceRole.Admin)
                    ? [] : [new(DemoIds.Executive, roles)]
            });

    private static async Task<MemberDto> EstablishEditor(
        SqlApiFixture fixture, ApiClient admin, ApiClient recipient)
    {
        var initial = await Invite(fixture, admin, [WorkspaceRole.Editor]);
        await recipient.PostAsync<WorkspaceDto>(
            "/api/invitations/accept", new AcceptInvitationRequest(initial.Token));
        return (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Email == Email);
    }

    private static async Task AssertSqlBlocked(SqlApiFixture fixture, int holding, int blocked, Task waiting)
    {
        Assert.NotEqual(holding, blocked);
        await using var observer = new SqlConnection(fixture.ConnectionString);
        await observer.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            await using var command = observer.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*) FROM sys.dm_exec_requests
                WHERE session_id = @blocked AND blocking_session_id = @holding AND wait_type LIKE 'LCK%';
                """;
            command.Parameters.AddWithValue("@blocked", blocked);
            command.Parameters.AddWithValue("@holding", holding);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 1) break;
            await Task.Yield();
        }
        Assert.False(waiting.IsCompleted);
    }
}
