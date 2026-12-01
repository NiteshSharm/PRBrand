using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erio.Api.Auth;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Erio.Api.Tests;

public sealed class AccessApiTests
{
    private const string W = "/api/workspaces/20000000-0000-0000-0000-000000000001";
    private const string E = SqlApiFixture.Scope;
    private const string Quote = "I believe careful experiments improve operational learning.";

    private static DraftCommandRequest Command(DraftDto d) => new(d.Version, d.CurrentVersionId, "Reviewed exact synthetic evidence.");
    private static ExportRequest Export(DraftDto d) => new(d.Version, d.CurrentVersionId, d.Approval!.Id);
    private static UpdateMemberRequest ScopedUpdate(int version, ScopedRoleGrantRequest[] scopes, bool? active = null, bool admin = false) =>
        new(version, admin ? [WorkspaceRole.Admin] : [], []) { ScopedGrants = scopes, Active = active };
    private static Task<MemberDto[]> Members(ApiClient admin, string w = W) => admin.GetAsync<MemberDto[]>(w + "/members");
    private static Task<CreatedInvitationDto> Invite(SqlApiFixture f, ApiClient admin, string email,
        WorkspaceRole[]? roles = null, Guid[]? executives = null, string w = W) =>
        admin.PostAsync<CreatedInvitationDto>(w + "/invitations", new CreateInvitationRequest(email,
            roles ?? [WorkspaceRole.Editor], executives ?? [DemoIds.Executive], f.Clock.GetUtcNow().AddHours(2)));

    [Fact]
    public async Task Scoped_editor_A_approver_B_has_cross_denials_and_legacy_summaries_cannot_broaden_authority()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var target = await f.LoginAsync(DemoIds.Editor);
        var b = $"{W}/executives/{DemoIds.OtherExecutive}";
        var member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}", ScopedUpdate(1,
            [new(DemoIds.Executive, [WorkspaceRole.Editor]), new(DemoIds.OtherExecutive, [WorkspaceRole.Approver])]));
        Assert.True(member.Active);
        Assert.Equal(2, member.Version);
        Assert.Equal([WorkspaceRole.Editor], member.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.Executive).Roles);
        Assert.Equal([WorkspaceRole.Approver], member.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.OtherExecutive).Roles);
        await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Owner}", ScopedUpdate(1,
            [new(DemoIds.Executive, [WorkspaceRole.Executive, WorkspaceRole.Editor, WorkspaceRole.Approver]),
             new(DemoIds.OtherExecutive, [WorkspaceRole.Executive, WorkspaceRole.Editor, WorkspaceRole.Approver])]));
        var aDraft = await CaptureDraft(owner, target);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Post, $"{E}/drafts/{aDraft.Id}/approve", Command(aDraft)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Post, b + "/drafts",
            new CreateDraftRequest("Denied in B", ContentFormat.LinkedIn, "", "", "", [], [])), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Post, b + "/signals",
            new CreateSignalRequest("Denied in B", "", "https://example.com", "", DateTimeOffset.UtcNow, "Denied", "")), HttpStatusCode.Forbidden);
        var bDraft = await Approve(owner, target, await CaptureDraft(owner, owner, b), b);
        Assert.Equal(DemoIds.Editor, bDraft.Approval!.ApproverId);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Post, $"{b}/drafts/{bDraft.Id}/export", Export(bDraft), Guid.NewGuid()), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await target.SendAsync(HttpMethod.Get, b + "/insights"), HttpStatusCode.Forbidden);
        var summary = (await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(summary.Version, summary.Roles, summary.ExecutiveIds)), HttpStatusCode.Conflict, "scopedGrantsRequired");
        Assert.Equal(summary.Version, (await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor).Version);
        foreach (var invalid in new[]
        {
            new UpdateMemberRequest(member.Version, [WorkspaceRole.Editor], []) { ScopedGrants = [] },
            new UpdateMemberRequest(member.Version, [WorkspaceRole.Admin], [DemoIds.Executive]) { ScopedGrants = [] },
            ScopedUpdate(member.Version, [new(DemoIds.Executive, [WorkspaceRole.Admin])]),
            ScopedUpdate(member.Version, [new(DemoIds.Executive, [WorkspaceRole.Executive])]),
            ScopedUpdate(member.Version, [new(DemoIds.Executive, [WorkspaceRole.Editor]), new(DemoIds.Executive, [WorkspaceRole.Approver])])
        })
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", invalid), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            ScopedUpdate(member.Version, [new(DemoIds.ForeignExecutive, [WorkspaceRole.Editor])])), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", new
        {
            expectedVersion = member.Version,
            roles = Array.Empty<string>(),
            executiveIds = Array.Empty<Guid>(),
            scopedGrants = new[] { new { executiveId = DemoIds.Executive, roles = new[] { "editor" }, privateReference = true } }
        }), HttpStatusCode.BadRequest, "invalidRequest");
    }

    [Fact]
    public async Task Scoped_empty_clears_only_delegation_and_preserves_ownership_private_reference_and_active_state()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var owned = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Owner}", ScopedUpdate(1, []));
        Assert.True(owned.Active);
        Assert.Equal([WorkspaceRole.Executive], Assert.Single(owned.ScopedGrants).Roles);
        var profile = Assert.Single(await owner.GetAsync<ExecutiveDto[]>(W + "/executives"));
        Assert.True(profile.Capabilities.ManageKnowledge);
        Assert.False(profile.Capabilities.Draft || profile.Capabilities.Approve);
        var privateGrant = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == DemoIds.Editor);
        await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Editor, true, privateGrant.Version));
        var member = (await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor);
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}", ScopedUpdate(member.Version, []));
        Assert.True(member.Active);
        var preserved = Assert.Single(member.ScopedGrants);
        Assert.True(preserved.PrivateReference); Assert.Empty(preserved.Roles);
        await editor.GetAsync<InsightDto[]>(E + "/insights");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("No editorial authority", ContentFormat.LinkedIn, "", "", "", [], [])), HttpStatusCode.Forbidden);
        owned = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Owner}", new UpdateMemberRequest(owned.Version, [], []));
        Assert.True(owned.Active); // A legacy empty assignment is not explicit deactivation.
        Assert.Equal([WorkspaceRole.Executive], Assert.Single(owned.ScopedGrants).Roles);
        owned = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Owner}", ScopedUpdate(owned.Version, [], active: false));
        Assert.False(owned.Active);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.NotFound);
        owned = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Owner}", ScopedUpdate(owned.Version, [], active: true));
        Assert.True(owned.Active);
        profile = Assert.Single(await owner.GetAsync<ExecutiveDto[]>(W + "/executives"));
        Assert.True(profile.Capabilities.ReadPrivate);
        Assert.False(profile.Capabilities.Draft || profile.Capabilities.Approve);
        Assert.Equal(DemoIds.Owner, profile.OwnerAccountId);
        Assert.True((await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor).ScopedGrants.Single().PrivateReference);
    }

    [Fact]
    public async Task Scoped_explicit_deactivation_clears_private_and_editorial_authority_and_restore_never_restores_signoff()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Approver}", ScopedUpdate(1,
            [new(DemoIds.Executive, [WorkspaceRole.Approver]), new(DemoIds.OtherExecutive, [WorkspaceRole.Editor])]));
        var access = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == DemoIds.Approver);
        await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Approver, true, access.Version));
        var approved = await Approve(editor, approver, await CaptureDraft(owner, editor));
        var key = Guid.NewGuid();
        await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        member = (await Members(admin)).Single(m => m.Account.Id == DemoIds.Approver);
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Approver}", ScopedUpdate(member.Version, [], active: false));
        Assert.False(member.Active); Assert.Empty(member.ScopedGrants);
        Assert.False((await Members(admin)).Single(m => m.Account.Id == DemoIds.Approver).Active);
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.NotFound);
        Assert.DoesNotContain(await owner.GetAsync<AccountDto[]>(E + "/private-access/candidates"), a => a.Id == DemoIds.Approver);
        var current = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Equal(DraftState.InReview, current.State);
        Assert.Equal(approved.Text, current.Text); Assert.Null(current.Approval);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key),
            HttpStatusCode.Conflict, "staleVersion");
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Approver}", ScopedUpdate(member.Version, [], active: true));
        Assert.True(member.Active); Assert.Empty(member.ScopedGrants);
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Get, E + "/drafts"), HttpStatusCode.NotFound);
        Assert.Null((await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}")).Approval);
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Approver}", ScopedUpdate(member.Version,
            [new(DemoIds.Executive, [WorkspaceRole.Approver])]));
        Assert.False(Assert.Single(member.ScopedGrants).PrivateReference);
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden);
        var reapproved = await approver.PostAsync<DraftDto>($"{E}/drafts/{current.Id}/approve", Command(current));
        Assert.NotEqual(approved.Approval!.Id, reapproved.Approval!.Id);
        Assert.Equal(approved.Text, (await editor.PostAsync<ExportDto>($"{E}/drafts/{current.Id}/export", Export(reapproved), Guid.NewGuid())).Text);
        await using var db = f.Db();
        Assert.Equal(2, await db.Approvals.CountAsync());
        Assert.Equal(2, await db.ExportReceipts.CountAsync());
    }

    [Fact]
    public async Task Scoped_invitations_persist_exact_assignments_and_revalidate_verified_recipient_and_actual_owner()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        CreatedInvitationDto invitation;
        using (var admin = await f.LoginAsync(DemoIds.Admin))
        using (var recipient = await f.LoginOidcAsync("scoped-recipient", "scoped@example.invalid"))
        using (var wrong = await f.LoginOidcAsync("scoped-wrong", "wrong-scoped@example.invalid"))
        {
            invitation = await admin.PostAsync<CreatedInvitationDto>(W + "/invitations",
                new CreateInvitationRequest("scoped@example.invalid", [], [], f.Clock.GetUtcNow().AddHours(2))
                {
                    ScopedGrants = [new(DemoIds.Executive, [WorkspaceRole.Editor]), new(DemoIds.OtherExecutive, [WorkspaceRole.Approver])]
                });
            Assert.Equal(2, invitation.Invitation.ScopedGrants.Count);
            await ApiClient.ProblemAsync(await wrong.SendAsync(HttpMethod.Post, "/api/invitations/accept",
                new AcceptInvitationRequest(invitation.Token)), HttpStatusCode.Forbidden);
        }
        await f.RestartAsync();
        using var restartedAdmin = await f.LoginAsync(DemoIds.Admin);
        using var restarted = await f.LoginOidcAsync("scoped-recipient", "scoped@example.invalid");
        await restarted.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(invitation.Token));
        var id = (await restarted.GetAsync<SessionDto>("/api/session")).User!.Id;
        var member = (await Members(restartedAdmin)).Single(m => m.Account.Id == id);
        Assert.Equal([WorkspaceRole.Editor], member.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.Executive).Roles);
        Assert.Equal([WorkspaceRole.Approver], member.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.OtherExecutive).Roles);
        await ApiClient.ProblemAsync(await restarted.SendAsync(HttpMethod.Post, $"{E}/drafts/{Guid.NewGuid()}/approve",
            new DraftCommandRequest(1, Guid.NewGuid(), "")), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await restarted.SendAsync(HttpMethod.Post, $"{W}/executives/{DemoIds.OtherExecutive}/drafts",
            new CreateDraftRequest("Denied", ContentFormat.LinkedIn, "", "", "", [], [])), HttpStatusCode.Forbidden);
        var profile = await restartedAdmin.PostAsync<ExecutiveDto>(W + "/executives",
            new CreateExecutiveRequest("Scoped actual owner", "CEO", "", "", "", "", id));
        var ownedInvite = await restartedAdmin.PostAsync<CreatedInvitationDto>(W + "/invitations",
            new CreateInvitationRequest("scoped@example.invalid", [], [], f.Clock.GetUtcNow().AddHours(2))
            {
                ScopedGrants = [new(profile.Id, [WorkspaceRole.Executive])]
            });
        using var sameEmailDifferentSubject = await f.LoginOidcAsync("scoped-same-email-different-sub", "scoped@example.invalid");
        await ApiClient.ProblemAsync(await sameEmailDifferentSubject.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(ownedInvite.Token)), HttpStatusCode.BadRequest, "validationFailed");
        Assert.Empty(await sameEmailDifferentSubject.GetAsync<WorkspaceDto[]>("/api/workspaces"));
        await restarted.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(ownedInvite.Token));
        Assert.True((await restarted.GetAsync<ExecutiveDto[]>(W + "/executives")).Single(e => e.Id == profile.Id).Capabilities.ManageKnowledge);
        var actual = (await Members(restartedAdmin)).Single(m => m.Account.Id == id);
        Assert.Equal([WorkspaceRole.Editor], actual.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.Executive).Roles);
        Assert.Equal([WorkspaceRole.Approver], actual.ScopedGrants.Single(s => s.ExecutiveId == DemoIds.OtherExecutive).Roles);
    }

    [Fact]
    public async Task Scoped_migration_backfills_legacy_invitation_assignments_repeatably_and_blocks_lossy_rollback()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var recipient = await f.LoginOidcAsync("legacy-scoped-migration", "legacy-scoped@example.invalid");
        var invitation = await Invite(f, admin, "legacy-scoped@example.invalid",
            [WorkspaceRole.Editor, WorkspaceRole.Approver], [DemoIds.Executive, DemoIds.OtherExecutive]);
        await using (var db = f.Db())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261130222818_AccessModule");
            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            var stored = await db.InvitationExecutives.ToArrayAsync();
            Assert.Equal(2, stored.Length);
            Assert.All(stored, s => { Assert.True(s.Editor && s.Approver); Assert.False(s.Executive); });
            Assert.Equal(db.Database.GetMigrations().Count(),
                (await db.Database.GetAppliedMigrationsAsync()).Count());
        }
        // The later invitation-floor migration deliberately revokes legacy
        // pending tokens; authority must be reissued after the upgrade.
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(invitation.Token)), HttpStatusCode.Conflict, "invitationUnavailable");
        var reissued = await Invite(f, admin, "legacy-scoped@example.invalid",
            [WorkspaceRole.Editor, WorkspaceRole.Approver], [DemoIds.Executive, DemoIds.OtherExecutive]);
        await recipient.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(reissued.Token));
        var token = await admin.PostAsync<CreatedInvitationDto>(W + "/invitations",
            new CreateInvitationRequest("rollback-scoped@example.invalid", [], [], f.Clock.GetUtcNow().AddHours(2))
            {
                ScopedGrants = [new(DemoIds.Executive, [WorkspaceRole.Editor]), new(DemoIds.OtherExecutive, [WorkspaceRole.Approver])]
            });
        await using var guarded = f.Db();
        await Assert.ThrowsAsync<SqlException>(() => guarded.GetService<IMigrator>().MigrateAsync("20261130222818_AccessModule"));
        Assert.Equal(3, (await guarded.Database.GetAppliedMigrationsAsync()).Count());
        var rows = await guarded.InvitationExecutives.Where(s => s.InvitationId == token.Invitation.Id).ToArrayAsync();
        Assert.True(rows.Single(s => s.ExecutiveId == DemoIds.Executive).Editor);
        Assert.False(rows.Single(s => s.ExecutiveId == DemoIds.Executive).Approver);
        Assert.True(rows.Single(s => s.ExecutiveId == DemoIds.OtherExecutive).Approver);
        Assert.False(rows.Single(s => s.ExecutiveId == DemoIds.OtherExecutive).Editor);
    }

    private static async Task<DraftDto> CaptureDraft(ApiClient owner, ApiClient editor, string e = E)
    {
        var text = "PRIVATE-ACCESS-CANARY. " + Quote + " Private strategy.";
        var insight = await owner.PostAsync<InsightDto>(e + "/insights",
            new CreateInsightRequest(text, "Synthetic owner", "Private interview", "Synthetic intake", DateTimeOffset.UtcNow, "Operations"));
        var excerpt = await owner.PostAsync<ExcerptDto>(e + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, text.IndexOf(Quote, StringComparison.Ordinal), Quote.Length, "Exact public context"));
        excerpt = await owner.PostAsync<ExcerptDto>($"{e}/excerpts/{excerpt.Id}/clear",
            new ClearanceRequest(excerpt.Version, "Owner clears only this exact excerpt."));
        var signal = await editor.PostAsync<SignalDto>(e + "/signals",
            new CreateSignalRequest("Synthetic study", "", "https://example.com/access-study", "Synthetic research",
                DateTimeOffset.UtcNow, "The synthetic study describes careful experiments.", "Operations"));
        return await editor.PostAsync<DraftDto>(e + "/drafts",
            new CreateDraftRequest("Access test post", ContentFormat.LinkedIn, "Leaders", "Measured", "Learning", [excerpt.Id], [signal.Id]));
    }

    [Fact]
    public async Task Invitations_require_the_verified_recipient_store_only_hash_and_reject_body_overrides_and_replay()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var wrongSubject = await f.LoginOidcAsync("wrong-subject", "wrong@example.invalid");
        using var unverified = await f.LoginOidcAsync("unverified-recipient", "recipient@example.invalid", "false");
        using var recipient = await f.LoginOidcAsync("verified-recipient", "recipient@example.invalid");
        var invitation = await Invite(f, admin, " Recipient@Example.Invalid ");
        Assert.Equal(43, invitation.Token.Length);
        Assert.Equal("Recipient@Example.Invalid", invitation.Invitation.Email);
        Assert.Equal("pending", invitation.Invitation.Status);
        await using (var db = f.Db())
        {
            var stored = await db.Invitations.SingleAsync();
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invitation.Token))), stored.TokenHash);
            Assert.DoesNotContain(invitation.Token, JsonSerializer.Serialize(stored, ApiClient.Json));
        }
        await ApiClient.ProblemAsync(await wrongSubject.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(invitation.Token)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await unverified.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(invitation.Token)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept", new
        {
            token = invitation.Token,
            roles = new[] { "admin" },
            executiveIds = new[] { DemoIds.ForeignExecutive }
        }), HttpStatusCode.BadRequest, "invalidRequest");
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(new string('x', 43))), HttpStatusCode.NotFound);
        var workspace = await recipient.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(invitation.Token));
        Assert.Equal([WorkspaceRole.Editor], workspace.Roles);
        Assert.Equal([DemoIds.Executive], workspace.ExecutiveIds);
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(invitation.Token)), HttpStatusCode.Conflict, "invitationUnavailable");
        var listed = Assert.Single(await admin.GetAsync<InvitationDto[]>(W + "/invitations"));
        Assert.Equal("accepted", listed.Status); Assert.Equal(2, listed.Version);
        Assert.DoesNotContain(invitation.Token, JsonSerializer.Serialize(listed, ApiClient.Json));
        var audit = await admin.GetAsync<AuditEventDto[]>(W + "/audit");
        Assert.Single(audit, a => a.Action == "invitation.accepted");
        var auditJson = JsonSerializer.Serialize(audit, ApiClient.Json);
        Assert.DoesNotContain(invitation.Token, auditJson);
        Assert.DoesNotContain("recipient@", auditJson, StringComparison.OrdinalIgnoreCase);
        var recipientId = (await recipient.GetAsync<SessionDto>("/api/session")).User!.Id;
        var unverifiedId = (await unverified.GetAsync<SessionDto>("/api/session")).User!.Id;
        Assert.NotEqual(recipientId, unverifiedId); // Email never merged two subjects.
        Assert.DoesNotContain(await Members(admin), m => m.Account.Id == unverifiedId);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, $"{W}/invitations/{listed.Id}/revoke",
            new VersionRequest(listed.Version)), HttpStatusCode.Conflict, "invitationUnavailable");
    }

    [Fact]
    public async Task Invitation_reissue_revocation_expiry_and_bounded_role_scopes_are_enforced()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var recipient = await f.LoginOidcAsync("expiring-recipient", "expiry@example.invalid");
        foreach (var expiry in new[] { f.Clock.GetUtcNow().AddMinutes(59), f.Clock.GetUtcNow().AddDays(8) })
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, W + "/invitations",
                new CreateInvitationRequest("expiry@example.invalid", [WorkspaceRole.Editor], [DemoIds.Executive], expiry)), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, W + "/invitations",
            new CreateInvitationRequest("Display Name <expiry@example.invalid>", [WorkspaceRole.Admin], [], f.Clock.GetUtcNow().AddHours(2))), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, W + "/invitations",
            new CreateInvitationRequest("expiry@example.invalid", [WorkspaceRole.Executive], [DemoIds.Executive], f.Clock.GetUtcNow().AddHours(2))), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, W + "/invitations",
            new CreateInvitationRequest("expiry@example.invalid", [WorkspaceRole.Editor], [DemoIds.ForeignExecutive], f.Clock.GetUtcNow().AddHours(2))), HttpStatusCode.NotFound);
        var first = await Invite(f, admin, "expiry@example.invalid");
        var second = await Invite(f, admin, "EXPIRY@example.invalid");
        Assert.NotEqual(first.Token, second.Token);
        var list = await admin.GetAsync<InvitationDto[]>(W + "/invitations");
        Assert.Equal("revoked", list.Single(i => i.Id == first.Invitation.Id).Status);
        Assert.Equal(2, list.Single(i => i.Id == first.Invitation.Id).Version);
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(first.Token)), HttpStatusCode.Conflict, "invitationUnavailable");
        var revoked = await admin.PostAsync<InvitationDto>($"{W}/invitations/{second.Invitation.Id}/revoke", new VersionRequest(second.Invitation.Version));
        Assert.Equal("revoked", revoked.Status);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, $"{W}/invitations/{revoked.Id}/revoke",
            new VersionRequest(second.Invitation.Version)), HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(second.Token)), HttpStatusCode.Conflict, "invitationUnavailable");
        var expiring = await Invite(f, admin, "expiry@example.invalid");
        f.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal("expired", (await admin.GetAsync<InvitationDto[]>(W + "/invitations")).Single(i => i.Id == expiring.Invitation.Id).Status);
        await ApiClient.ProblemAsync(await recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept",
            new AcceptInvitationRequest(expiring.Token)), HttpStatusCode.Conflict, "invitationUnavailable");
        Assert.Empty(await recipient.GetAsync<WorkspaceDto[]>("/api/workspaces"));
    }

    [Fact]
    public async Task Concurrent_invitation_acceptance_is_single_use_and_later_invitation_adds_only_stored_roles()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var recipient = await f.LoginOidcAsync("concurrent-recipient", "concurrent@example.invalid");
        var invitation = await Invite(f, admin, "concurrent@example.invalid");
        var attempts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(invitation.Token))));
        await ApiClient.ReadAsync<WorkspaceDto>(Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.OK));
        foreach (var rejected in attempts.Where(r => r.StatusCode != HttpStatusCode.OK))
            await ApiClient.ProblemAsync(rejected, HttpStatusCode.Conflict, "invitationUnavailable");
        var id = (await recipient.GetAsync<SessionDto>("/api/session")).User!.Id;
        var member = (await Members(admin)).Single(m => m.Account.Id == id);
        Assert.Equal([WorkspaceRole.Editor], member.Roles);
        Assert.Equal(1, member.Version);
        var next = await Invite(f, admin, "concurrent@example.invalid", [WorkspaceRole.Approver]);
        var accepted = await recipient.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(next.Token));
        Assert.Equal([WorkspaceRole.Editor, WorkspaceRole.Approver], accepted.Roles);
        member = (await Members(admin)).Single(m => m.Account.Id == id);
        Assert.Equal(2, member.Version);
        await using var db = f.Db();
        Assert.Single(await db.Memberships.Where(m => m.WorkspaceId == DemoIds.Workspace && m.AccountId == id).ToArrayAsync());
        var grant = Assert.Single(await db.ExecutiveGrants.Where(g => g.WorkspaceId == DemoIds.Workspace && g.AccountId == id).ToArrayAsync());
        Assert.True(grant.Editor && grant.Approver);
        Assert.False(grant.Executive || grant.InternalReference);
        Assert.Equal(2, await db.AuditEvents.CountAsync(a => a.Action == "invitation.accepted"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Invitation_accept_and_revoke_obey_the_workspace_guard_in_both_lock_orders(bool acceptanceFirst)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var recipient = await f.LoginOidcAsync("racing-recipient", "race@example.invalid");
        var invitation = await Invite(f, admin, "race@example.invalid");
        Task<HttpResponseMessage> Accept() => recipient.SendAsync(HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest(invitation.Token));
        Task<HttpResponseMessage> Revoke() => admin.SendAsync(HttpMethod.Post,
            $"{W}/invitations/{invitation.Invitation.Id}/revoke", new VersionRequest(invitation.Invitation.Version));
        f.Barrier.Arm();
        var first = acceptanceFirst ? Accept() : Revoke();
        var held = await f.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(15));
        var second = acceptanceFirst ? Revoke() : Accept();
        var executing = await f.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(15));
        try { await AssertSqlBlocked(f, held, executing, second); }
        finally { f.Barrier.Release(); }
        if (acceptanceFirst)
        {
            await ApiClient.ReadAsync<WorkspaceDto>(await first);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "staleVersion");
        }
        else
        {
            await ApiClient.ReadAsync<InvitationDto>(await first);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "invitationUnavailable");
        }
        var listed = Assert.Single(await admin.GetAsync<InvitationDto[]>(W + "/invitations"));
        Assert.Equal(acceptanceFirst ? "accepted" : "revoked", listed.Status);
        Assert.Equal(acceptanceFirst ? 1 : 0, (await recipient.GetAsync<WorkspaceDto[]>("/api/workspaces")).Length);
    }

    [Theory]
    [InlineData("membership")]
    [InlineData("editor")]
    [InlineData("approver")]
    [InlineData("private")]
    public async Task Removed_signer_authority_invalidates_approval_for_a_different_remaining_editor_without_masking_eligible_text(string removed)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var target = DemoIds.Approver;
        if (target == DemoIds.Approver)
            await admin.PutAsync<MemberDto>($"{W}/members/{target}",
                new UpdateMemberRequest(1, [WorkspaceRole.Editor, WorkspaceRole.Approver], [DemoIds.Executive]));
        PrivateAccessDto? privateGrant = null;
        if (removed == "private")
        {
            var grant = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == target);
            privateGrant = await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(target, true, grant.Version));
            await approver.GetAsync<InsightDto[]>(E + "/insights");
        }
        var approved = await Approve(editor, target == DemoIds.Owner ? owner : approver, await CaptureDraft(owner, editor));
        var key = Guid.NewGuid();
        var earlier = await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        var member = (await Members(admin)).Single(m => m.Account.Id == target);
        if (removed == "private")
            await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(target, false, privateGrant!.Version));
        else
        {
            WorkspaceRole[] roles = removed switch
            {
                "membership" => [],
                "editor" => [WorkspaceRole.Approver],
                "approver" => [WorkspaceRole.Editor],
                _ => [WorkspaceRole.Editor, WorkspaceRole.Approver]
            };
            await admin.PutAsync<MemberDto>($"{W}/members/{target}",
                new UpdateMemberRequest(member.Version, roles, roles.Length == 0 ? [] : [DemoIds.Executive])
                {
                    Active = removed == "membership" ? false : null
                });
        }
        // This is intentionally a DIFFERENT still-authorized editor, not merely
        // the signer trying to export after losing their own permission.
        var reviewable = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Equal(DraftState.InReview, reviewable.State);
        Assert.Equal(approved.Text, reviewable.Text);
        Assert.Equal(approved.CurrentVersionId, reviewable.CurrentVersionId);
        Assert.Equal(approved.Version + 1, reviewable.Version);
        Assert.Null(reviewable.Approval);
        Assert.NotEmpty(reviewable.Claims); Assert.NotEmpty(reviewable.Evidence);
        Assert.True(reviewable.HadExternalTransfer);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key),
            HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export",
            new ExportRequest(reviewable.Version, reviewable.CurrentVersionId, approved.Approval!.Id), Guid.NewGuid()),
            HttpStatusCode.Conflict, "approvalRequired");
        if (removed == "private")
            await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden);
        if (removed == "membership")
            await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Get, E + "/drafts"), HttpStatusCode.NotFound);
        if (removed is "membership" or "approver")
            await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/approve", Command(reviewable)),
                removed == "membership" ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden);
        var reapproved = await owner.PostAsync<DraftDto>($"{E}/drafts/{approved.Id}/approve", Command(reviewable));
        Assert.NotEqual(approved.Approval.Id, reapproved.Approval!.Id);
        var current = await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(reapproved), Guid.NewGuid());
        Assert.Equal(earlier.Text, current.Text);
        await using var db = f.Db();
        Assert.Equal(2, await db.Approvals.CountAsync());
        Assert.Equal(2, await db.ExportReceipts.CountAsync());
        Assert.Equal(approved.CurrentVersionNumber, await db.DraftVersions.CountAsync());
        Assert.Contains(await admin.GetAsync<AuditEventDto[]>(W + "/audit"), a => a.Action == "draft.signoffInvalidated.permission");
    }

    [Fact]
    public async Task Concurrent_member_writes_reject_stale_versions_and_reread_the_calling_admin()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var second = await f.LoginAsync(DemoIds.Editor);
        var attempts = await Task.WhenAll(
            admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Approver}",
                new UpdateMemberRequest(1, [WorkspaceRole.Editor], [DemoIds.Executive])),
            admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Approver}",
                new UpdateMemberRequest(1, [WorkspaceRole.Editor, WorkspaceRole.Approver], [DemoIds.Executive])));
        await ApiClient.ReadAsync<MemberDto>(Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.OK));
        await ApiClient.ProblemAsync(Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict, "staleVersion");
        var editor = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(1, [WorkspaceRole.Admin, WorkspaceRole.Editor], [DemoIds.Executive]));
        var crossRemoval = await Task.WhenAll(
            admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", new UpdateMemberRequest(editor.Version, [WorkspaceRole.Editor], [DemoIds.Executive])),
            second.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Admin}", ScopedUpdate(1, [], active: false)));
        await ApiClient.ReadAsync<MemberDto>(Assert.Single(crossRemoval, r => r.StatusCode == HttpStatusCode.OK));
        var failure = Assert.Single(crossRemoval, r => r.StatusCode != HttpStatusCode.OK);
        Assert.True(failure.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(failure, failure.StatusCode);
        await using var db = f.Db();
        Assert.Single(await db.Memberships.Where(m => m.WorkspaceId == DemoIds.Workspace && m.Admin && m.Active).ToArrayAsync());
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("True", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Validated_claim_mapping_trusts_only_exact_email_verified_and_validated_issuer(string? verified, bool expected)
    {
        var claims = new List<Claim>
            {
                new("sub", "ExactSubject"), new("name", "Synthetic user"), new("email", "mapped@example.invalid"),
                new("iss", "https://not-the-validated-issuer.example.invalid"),
                new(ClaimTypes.NameIdentifier, DemoIds.Owner.ToString()),
                new("roles", "admin"), new("workspaceId", DemoIds.Workspace.ToString())
            };
        if (verified is not null) claims.Add(new("email_verified", verified));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "validated-test-token"));
        var mapped = OidcIdentityMapper.FromValidatedPrincipal(principal, "https://trusted.example.invalid");
        Assert.Equal("https://trusted.example.invalid", mapped.Issuer);
        Assert.Equal("ExactSubject", mapped.Subject);
        Assert.Equal(expected, mapped.EmailVerified);
        claims.Add(new("email_verified", "true"));
        claims.Add(new("email_verified", "true"));
        Assert.False(OidcIdentityMapper.FromValidatedPrincipal(new(new ClaimsIdentity(claims)),
            "https://trusted.example.invalid").EmailVerified);
        Assert.Throws<EditorialException>(() => OidcIdentityMapper.FromValidatedPrincipal(new(new ClaimsIdentity()),
            "https://trusted.example.invalid"));
    }

    [Fact]
    public async Task Actual_OIDC_binding_helper_is_ordinal_on_explicitly_case_insensitive_SQL_including_trailing_spaces()
    {
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var original = await f.LoginOidcAsync("UserA", "shared@example.invalid");
        using var exact = await f.LoginOidcAsync("UserA", "shared@example.invalid");
        using var lower = await f.LoginOidcAsync("usera", "shared@example.invalid");
        using var padded = await f.LoginOidcAsync("UserA ", "shared@example.invalid");
        using var otherIssuer = await f.LoginOidcAsync("UserA", "shared@example.invalid", issuer: "https://other.example.invalid");
        using var unicode = await f.LoginOidcAsync("User😀A", "unicode@example.invalid");
        static async Task<Guid> Id(ApiClient c) => (await c.GetAsync<SessionDto>("/api/session")).User!.Id;
        var oldId = await Id(original);
        Assert.Equal(oldId, await Id(exact));
        var ids = new[] { oldId, await Id(lower), await Id(padded), await Id(otherIssuer), await Id(unicode) };
        Assert.Equal(5, ids.Distinct().Count());
        await using var db = f.Db();
        await db.Database.OpenConnectionAsync();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Collation'));";
            Assert.Equal("Latin1_General_100_CI_AS", await command.ExecuteScalarAsync());
            command.CommandText = "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('Accounts') AND name = 'OidcSubject';";
            Assert.Equal("Latin1_General_100_CI_AS", await command.ExecuteScalarAsync());
        }
        // Ordinary SQL equality really WOULD bind these three identities together.
        Assert.Equal(3, await db.Accounts.CountAsync(a =>
            a.OidcIssuer == "https://identity.example.invalid" && a.OidcSubject == "UserA"));
        var accounts = await db.Accounts.ToArrayAsync();
        Assert.All(accounts, a => Assert.Equal(32, a.OidcIdentityKey!.Length));
        Assert.Equal(5, accounts.Select(a => Convert.ToHexString(a.OidcIdentityKey!)).Distinct().Count());
        Assert.Empty(await db.Memberships.ToArrayAsync());
        Assert.Empty(await db.Organizations.ToArrayAsync());
        Assert.Empty(await db.ExecutiveGrants.ToArrayAsync());
        Assert.All(await lower.GetAsync<WorkspaceDto[]>("/api/workspaces"), _ => Assert.Fail("Case-only subject inherited workspace authority."));
    }

    [Fact]
    public async Task Concurrent_first_login_creates_one_identity_and_binary_unique_constraint_blocks_duplicate()
    {
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var anonymous = f.Anonymous(); // Start only this short-lived fixture host.
        async Task<Guid> Bind()
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<OidcAccountService>();
            return (await service.OnboardAsync(new("https://identity.example.invalid", "concurrent-subject",
                "Synthetic user", "same@example.invalid", true))).Id;
        }
        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Bind()));
        Assert.Single(ids.Distinct());
        await using var db = f.Db();
        Assert.Single(await db.Accounts.ToArrayAsync());
        db.Accounts.Add(new Account
        {
            Id = Guid.NewGuid(),
            Name = "Duplicate",
            Email = "different@example.invalid",
            OidcIssuer = "https://identity.example.invalid",
            OidcSubject = "concurrent-subject"
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Access_migration_backfills_exact_legacy_identity_repeatably_without_losing_the_working_slice()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var draft = await CaptureDraft(owner, editor);
        await using (var db = f.Db())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261130212844_InitialEditorialSlice");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE [Accounts] SET [OidcIssuer] = {"https://identity.example.invalid"},
                        [OidcSubject] = {"LegacyUserA"} WHERE [Id] = {DemoIds.Owner};
                    """);
            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            Assert.Equal(db.Database.GetMigrations().Count(),
                (await db.Database.GetAppliedMigrationsAsync()).Count());
            Assert.Single(await db.Drafts.ToArrayAsync());
            Assert.Single(await db.Insights.ToArrayAsync());
        }
        using var bound = await f.LoginOidcAsync("LegacyUserA", "legacy@example.invalid");
        using var distinct = await f.LoginOidcAsync("legacyusera", "legacy@example.invalid");
        Assert.Equal(DemoIds.Owner, (await bound.GetAsync<SessionDto>("/api/session")).User!.Id);
        Assert.NotEqual(DemoIds.Owner, (await distinct.GetAsync<SessionDto>("/api/session")).User!.Id);
        Assert.Empty(await distinct.GetAsync<WorkspaceDto[]>("/api/workspaces"));
        var loaded = await bound.GetAsync<ExecutiveDto[]>(W + "/executives");
        Assert.Contains(loaded, p => p.Id == DemoIds.Executive && p.Capabilities.ManageKnowledge);
        Assert.Equal(draft.Text, (await editor.GetAsync<DraftDto>($"{E}/drafts/{draft.Id}")).Text);
    }

    [Fact]
    public async Task SQL_composite_invitation_scope_constraint_rejects_another_workspaces_executive()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var invitation = await Invite(f, admin, "scope@example.invalid");
        await using var db = f.Db();
        db.InvitationExecutives.Add(new()
        {
            WorkspaceId = DemoIds.Workspace,
            InvitationId = invitation.Invitation.Id,
            ExecutiveId = DemoIds.ForeignExecutive,
            Editor = true
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Test_SQL_override_uses_only_project_LocalDB_integrated_auth_unique_test_catalog_and_no_pooling()
    {
        var first = new SqlConnectionStringBuilder(SqlApiFixture.TestConnection(
            "Server=(localdb)\\ERIOS-CI-12345-2;Database=Real_DoNotTouch;Integrated Security=true;Pooling=true"));
        var second = new SqlConnectionStringBuilder(SqlApiFixture.TestConnection(
            "Server=(localdb)\\ERIOS-CI-12345-2;Database=Erio_Development;Integrated Security=true"));
        Assert.Equal("(localdb)\\ERIOS-CI-12345-2", first.DataSource);
        Assert.StartsWith("Erio_Test_", first.InitialCatalog);
        Assert.NotEqual(first.InitialCatalog, second.InitialCatalog);
        Assert.False(first.Pooling); Assert.True(first.IntegratedSecurity);
        Assert.Equal("(localdb)\\ERIOS-Development", new SqlConnectionStringBuilder(SqlApiFixture.TestConnection(null)).DataSource);
    }

    [Theory]
    [InlineData("Server=localhost;Integrated Security=true")]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Integrated Security=true")]
    [InlineData("Server=(localdb)\\ERIOS-;Integrated Security=true")]
    [InlineData("Server=(localdb)\\ERIOS-Other\\Instance;Integrated Security=true")]
    [InlineData("Server=(localdb)\\ERIOS-CI-1-2;User ID=synthetic")]
    [InlineData("Server=(localdb)\\ERIOS-CI-1-2;Integrated Security=true;User ID=synthetic")]
    [InlineData("Server=(localdb)\\ERIOS-CI-1-2;Integrated Security=true;AttachDbFilename=C:\\synthetic.mdf")]
    [InlineData("Server=(localdb)\\ERIOS-CI-1-2;Integrated Security=true;Failover Partner=other.invalid")]
    [InlineData("not a connection string")]
    public void Test_SQL_override_rejects_nonproject_or_nonintegrated_destinations(string value) =>
        Assert.Throws<InvalidOperationException>(() => SqlApiFixture.TestConnection(value));

    [Theory]
    [InlineData("approve", true)]
    [InlineData("approve", false)]
    [InlineData("export", true)]
    [InlineData("export", false)]
    public async Task Edit_approve_and_export_use_real_SQL_barriers_in_both_lock_orders(string operation, bool editFirst)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var draft = await CaptureDraft(owner, editor);
        foreach (var claim in draft.Claims.ToArray())
            draft = await editor.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported,
                    claim.EvidenceIds, "Reviewed this exact synthetic source passage."));
        draft = await editor.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit", Command(draft));
        if (operation == "export")
            draft = await approver.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/approve", Command(draft));
        var original = draft;
        var key = Guid.NewGuid();
        Task<HttpResponseMessage> Edit() => editor.SendAsync(HttpMethod.Put, $"{E}/drafts/{original.Id}",
            new EditDraftRequest(original.Version, original.CurrentVersionId, original.Text!, "Concurrent version edit."));
        Task<HttpResponseMessage> Other() => operation == "approve"
            ? approver.SendAsync(HttpMethod.Post, $"{E}/drafts/{original.Id}/approve", Command(original))
            : editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{original.Id}/export", Export(original), key);
        f.Barrier.Arm();
        var first = editFirst ? Edit() : Other();
        var held = await f.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(15));
        var second = editFirst ? Other() : Edit();
        var executing = await f.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(15));
        try { await AssertSqlBlocked(f, held, executing, second); }
        finally { f.Barrier.Release(); }
        if (editFirst)
        {
            await ApiClient.ReadAsync<DraftDto>(await first);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "staleVersion");
        }
        else if (operation == "approve")
        {
            await ApiClient.ReadAsync<DraftDto>(await first);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "staleVersion");
        }
        else
        {
            // Export authorized first is an earlier external copy. The later
            // edit succeeds, clears signoff, and cannot change exported bytes.
            var exported = await ApiClient.ReadAsync<ExportDto>(await first);
            Assert.Equal(original.Text, exported.Text);
            await ApiClient.ReadAsync<DraftDto>(await second);
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{original.Id}/export", Export(original), key),
                HttpStatusCode.Conflict, "staleVersion");
        }
        var current = await editor.GetAsync<DraftDto>($"{E}/drafts/{original.Id}");
        Assert.Equal(!editFirst && operation == "approve" ? DraftState.Approved : DraftState.Draft, current.State);
        await using var db = f.Db();
        Assert.Equal(!editFirst && operation == "export" ? 1 : 0, await db.ExportReceipts.CountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Signer_role_removal_and_different_editors_export_are_serialized_in_both_lock_orders(bool removalFirst)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var approved = await Approve(editor, approver, await CaptureDraft(owner, editor));
        var key = Guid.NewGuid();
        Task<HttpResponseMessage> Remove() => admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Approver}",
            new UpdateMemberRequest(1, [WorkspaceRole.Editor], [DemoIds.Executive]));
        Task<HttpResponseMessage> Transfer() => editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key);
        f.Barrier.Arm();
        var first = removalFirst ? Remove() : Transfer();
        var held = await f.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(15));
        var second = removalFirst ? Transfer() : Remove();
        var executing = await f.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(15));
        try { await AssertSqlBlocked(f, held, executing, second); }
        finally { f.Barrier.Release(); }
        if (removalFirst)
        {
            await ApiClient.ReadAsync<MemberDto>(await first);
            await ApiClient.ProblemAsync(await second, HttpStatusCode.Conflict, "staleVersion");
        }
        else
        {
            Assert.Equal(approved.Text, (await ApiClient.ReadAsync<ExportDto>(await first)).Text);
            await ApiClient.ReadAsync<MemberDto>(await second);
        }
        var current = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Equal(DraftState.InReview, current.State);
        Assert.Equal(approved.Text, current.Text);
        Assert.Null(current.Approval);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key),
            HttpStatusCode.Conflict, "staleVersion");
        await using var db = f.Db();
        Assert.Equal(removalFirst ? 0 : 1, await db.ExportReceipts.CountAsync());
    }

    [Theory]
    [InlineData("Production", true, "127.0.0.1", "127.0.0.1", "http://localhost:5180", false)]
    [InlineData("Development", false, "127.0.0.1", "127.0.0.1", "http://localhost:5180", false)]
    [InlineData("Development", true, "192.0.2.1", "127.0.0.1", "http://localhost:5180", false)]
    [InlineData("Development", true, "127.0.0.1", "192.0.2.2", "http://localhost:5180", false)]
    [InlineData("Development", true, "127.0.0.1", "127.0.0.1", "http://0.0.0.0:5180", false)]
    [InlineData("Development", true, "127.0.0.1", "127.0.0.1", "http://localhost:5180;http://0.0.0.0:5181", false)]
    [InlineData("Development", true, "127.0.0.1", "127.0.0.1", "", false)]
    [InlineData("Development", true, "127.0.0.1", "127.0.0.1", "http://localhost:5180", true)]
    [InlineData("Development", true, "::1", "::1", "http://[::1]:5180", true)]
    public void Local_demo_gate_fails_closed_for_environment_config_connections_and_all_listeners(
        string environment, bool enabled, string local, string remote, string listeners, bool expected)
    {
        using var services = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestHostEnvironment(environment))
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["LocalDemo:Enabled"] = enabled.ToString() }).Build())
            .AddSingleton<IServer>(new TestListenerServer(listeners.Split(';', StringSplitOptions.RemoveEmptyEntries)))
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Connection.LocalIpAddress = IPAddress.Parse(local);
        http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        Assert.Equal(expected, LocalDemoGate.AllowsRequest(http));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Existing_local_demo_cookie_is_rejected_when_Production_or_configuration_disables_it(bool production)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var anonymous = f.Anonymous();
        if (production)
            f.Factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName = "Production";
        else
            f.Factory.Services.GetRequiredService<IConfiguration>()["LocalDemo:Enabled"] = "false";
        var session = await owner.GetAsync<SessionDto>("/api/session");
        Assert.False(session.Authenticated);
        Assert.False(session.DemoEnabled);
        Assert.Empty(session.Personas);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, W + "/executives"), HttpStatusCode.Unauthorized);
        await anonymous.RefreshAsync();
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Post, "/api/auth/demo", new DemoLoginRequest(DemoIds.Owner)), HttpStatusCode.NotFound);
    }

    private sealed class TestHostEnvironment(string environment) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environment;
        public string ApplicationName { get; set; } = "Erio.Api.Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestListenerServer : IServer
    {
        public IFeatureCollection Features { get; } = new FeatureCollection();
        public TestListenerServer(string[] listeners)
        {
            var addresses = new ServerAddressesFeature();
            foreach (var address in listeners) addresses.Addresses.Add(address);
            Features.Set<IServerAddressesFeature>(addresses);
        }
        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }
    }

    private static async Task AssertSqlBlocked(SqlApiFixture f, int first, int second, Task waiting)
    {
        Assert.NotEqual(first, second);
        await using var observer = new SqlConnection(f.ConnectionString);
        await observer.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            await using var command = observer.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @second AND blocking_session_id = @first AND wait_type LIKE 'LCK%';";
            command.Parameters.AddWithValue("@second", second);
            command.Parameters.AddWithValue("@first", first);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 1) break;
            await Task.Yield();
        }
        Assert.False(waiting.IsCompleted);
    }

    private static async Task<DraftDto> Approve(ApiClient editor, ApiClient approver, DraftDto draft, string e = E)
    {
        foreach (var claim in draft.Claims.ToArray())
            draft = await editor.PostAsync<DraftDto>($"{e}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported,
                    claim.EvidenceIds, "Reviewed the exact selected synthetic passage."));
        draft = await editor.PostAsync<DraftDto>($"{e}/drafts/{draft.Id}/submit", Command(draft));
        return await approver.PostAsync<DraftDto>($"{e}/drafts/{draft.Id}/approve", Command(draft));
    }

    [Fact]
    public async Task Clean_account_org_workspace_admin_profile_then_explicit_owner_editor_approver_completes_exact_export()
    {
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false);
        Guid accountId;
        WorkspaceDto workspace;
        DraftDto approved;
        using (var account = await f.LoginOidcAsync("clean-owner", "clean-owner@example.invalid",
            extraClaims: [new("roles", "admin,executive,editor,approver"), new("workspaceId", DemoIds.Workspace.ToString())]))
        {
            var session = await account.GetAsync<SessionDto>("/api/session");
            accountId = session.User!.Id;
            Assert.Empty(session.Workspaces);
            Assert.Empty(await account.GetAsync<OrganizationDto[]>("/api/organizations"));
            await using (var db = f.Db())
            {
                Assert.Single(await db.Accounts.ToArrayAsync());
                Assert.Empty(await db.Memberships.ToArrayAsync());
                Assert.Empty(await db.ExecutiveGrants.ToArrayAsync());
            }
            var org = await account.PostAsync<OrganizationDto>("/api/organizations", new CreateOrganizationRequest("Clean synthetic agency"));
            workspace = await account.PostAsync<WorkspaceDto>("/api/workspaces", new CreateWorkspaceRequest(org.Id, "Clean synthetic client"));
            Assert.Equal([WorkspaceRole.Admin], workspace.Roles);
            Assert.Empty(workspace.ExecutiveIds);
            var w = $"/api/workspaces/{workspace.Id}";
            var member = Assert.Single(await Members(account, w));
            Assert.Equal(1, member.Version);
            Assert.Empty(await account.GetAsync<ExecutiveDto[]>(w + "/executives"));
            var profile = await account.PostAsync<ExecutiveDto>(w + "/executives",
                new CreateExecutiveRequest("New synthetic executive", "CEO", "Private audience",
                    "Private position", "Private topics", "Private voice", accountId));
            var e = $"{w}/executives/{profile.Id}";
            Assert.Equal(new(true, true, true, false, false, false), profile.Capabilities);
            await ApiClient.ProblemAsync(await account.SendAsync(HttpMethod.Post, e + "/signals",
                new CreateSignalRequest("Denied", "", "https://example.com", "", DateTimeOffset.UtcNow, "Denied", "")),
                HttpStatusCode.Forbidden, "permissionDenied");
            await ApiClient.ProblemAsync(await account.SendAsync(HttpMethod.Post, $"{e}/drafts/{Guid.NewGuid()}/approve",
                new DraftCommandRequest(1, Guid.NewGuid(), "")), HttpStatusCode.Forbidden);
            await ApiClient.ProblemAsync(await account.SendAsync(HttpMethod.Put, $"{w}/members/{accountId}",
                new UpdateMemberRequest(member.Version, [WorkspaceRole.Admin, WorkspaceRole.Executive, WorkspaceRole.Editor, WorkspaceRole.Approver], [profile.Id])),
                HttpStatusCode.Conflict, "staleVersion");
            member = Assert.Single(await Members(account, w));
            Assert.Equal(2, member.Version); // Profile creation added an executive grant.
            member = await account.PutAsync<MemberDto>($"{w}/members/{accountId}",
                ScopedUpdate(member.Version, [new(profile.Id, [WorkspaceRole.Executive, WorkspaceRole.Editor, WorkspaceRole.Approver])], admin: true));
            Assert.Equal(3, member.Version);
            profile = Assert.Single(await account.GetAsync<ExecutiveDto[]>(w + "/executives"));
            Assert.Equal(new(true, true, true, true, true, false), profile.Capabilities);
            approved = await Approve(account, account, await CaptureDraft(account, account, e), e);
            var export = await account.PostAsync<ExportDto>($"{e}/drafts/{approved.Id}/export", Export(approved), Guid.NewGuid());
            Assert.Equal(approved.Text, export.Text);
            Assert.DoesNotContain("PRIVATE-ACCESS-CANARY", export.Text);
        }
        await f.RestartAsync();
        using var restarted = await f.LoginOidcAsync("clean-owner", "clean-owner@example.invalid");
        Assert.Equal(accountId, (await restarted.GetAsync<SessionDto>("/api/session")).User!.Id);
        var loaded = await restarted.GetAsync<DraftDto>($"/api/workspaces/{workspace.Id}/executives/{approved.ExecutiveId}/drafts/{approved.Id}");
        Assert.Equal(DraftState.Approved, loaded.State);
        Assert.Equal(approved.Text, loaded.Text);
        await using var persisted = f.Db();
        Assert.Single(await persisted.ExportReceipts.ToArrayAsync());
        Assert.Single(await persisted.Accounts.ToArrayAsync());
    }

    [Fact]
    public async Task Organization_ownership_can_create_workspaces_but_never_restores_removed_workspace_access()
    {
        await using var f = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var owner = await f.LoginOidcAsync("agency-owner", "agency@example.invalid");
        using var admin = await f.LoginOidcAsync("client-admin", "client@example.invalid");
        var org = await owner.PostAsync<OrganizationDto>("/api/organizations", new CreateOrganizationRequest("Agency"));
        var workspace = await owner.PostAsync<WorkspaceDto>("/api/workspaces", new CreateWorkspaceRequest(org.Id, "Client one"));
        var w = $"/api/workspaces/{workspace.Id}";
        var invitation = await Invite(f, owner, "client@example.invalid", [WorkspaceRole.Admin], [], w);
        var accepted = await admin.PostAsync<WorkspaceDto>("/api/invitations/accept", new AcceptInvitationRequest(invitation.Token));
        Assert.Equal([WorkspaceRole.Admin], accepted.Roles);
        Assert.Empty(accepted.ExecutiveIds);
        var ownerId = (await owner.GetAsync<SessionDto>("/api/session")).User!.Id;
        var member = (await Members(admin, w)).Single(m => m.Account.Id == ownerId);
        await admin.PutAsync<MemberDto>($"{w}/members/{ownerId}", ScopedUpdate(member.Version, [], active: false));
        Assert.Empty(await owner.GetAsync<WorkspaceDto[]>("/api/workspaces"));
        Assert.Contains(await owner.GetAsync<OrganizationDto[]>("/api/organizations"), o => o.Id == org.Id);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, w + "/executives"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, w + "/members"), HttpStatusCode.NotFound);
        var second = await owner.PostAsync<WorkspaceDto>("/api/workspaces", new CreateWorkspaceRequest(org.Id, "Client two"));
        Assert.Equal([WorkspaceRole.Admin], second.Roles);
        Assert.Empty(second.ExecutiveIds);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, "/api/workspaces", new CreateWorkspaceRequest(org.Id, "Not owned")),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Access_routes_enforce_authentication_workspace_admin_and_owner_only_private_authority()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var anonymous = f.Anonymous();
        anonymous.Http.DefaultRequestHeaders.Add("X-Account-Id", DemoIds.Admin.ToString());
        foreach (var path in new[] { "/api/organizations", W + "/members", W + "/invitations", E + "/private-access", E + "/private-access/candidates" })
            await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, path), HttpStatusCode.Unauthorized);
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Post, "/api/organizations", new CreateOrganizationRequest("Denied")), HttpStatusCode.Unauthorized);
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Post, "/api/invitations/accept", new AcceptInvitationRequest("forged")), HttpStatusCode.Unauthorized);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        foreach (var path in new[] { W + "/members", W + "/invitations" })
        {
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.Forbidden);
            await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(1, [WorkspaceRole.Admin], [])), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, W + "/invitations",
            new CreateInvitationRequest("denied@example.invalid", [WorkspaceRole.Admin], [], f.Clock.GetUtcNow().AddHours(2))), HttpStatusCode.Forbidden);
        foreach (var path in new[] { E + "/insights", E + "/excerpts", E + "/drafts", E + "/private-access", E + "/private-access/candidates" })
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, E + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Admin, true, 0)), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, E + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Editor, true, 1)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + "/private-access/candidates"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, E + "/private-access/candidates"), HttpStatusCode.NotFound);
        var profiles = await admin.GetAsync<ExecutiveDto[]>(W + "/executives");
        Assert.Equal(2, profiles.Length);
        Assert.All(profiles, p =>
        {
            Assert.False(string.IsNullOrEmpty(p.Name));
            Assert.Equal(DemoIds.Owner, p.OwnerAccountId);
            Assert.Empty(p.Audience); Assert.Empty(p.Positioning); Assert.Empty(p.SensitiveTopics); Assert.Empty(p.Examples);
            Assert.Equal(new(false, false, false, false, false, false), p.Capabilities);
        });
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, E,
            new UpdateExecutiveRequest(1, "Denied", "", "", "", "", "")), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("Denied", ContentFormat.LinkedIn, "", "", "", [], [])), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", new
        {
            expectedVersion = 1,
            roles = new[] { "editor" },
            executiveIds = new[] { DemoIds.Executive },
            internalReference = true
        }), HttpStatusCode.BadRequest, "invalidRequest");
    }

    [Fact]
    public async Task Membership_assignments_reject_foreign_scopes_false_ownership_invalid_roles_and_last_admin_removal()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var editor = (await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", new
        {
            expectedVersion = "1",
            roles = new[] { "editor" },
            executiveIds = new[] { DemoIds.Executive }
        }), HttpStatusCode.BadRequest, "invalidRequest");
        foreach (var request in new[]
        {
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Executive], [DemoIds.Executive]),
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Admin], [DemoIds.Executive]),
            new UpdateMemberRequest(editor.Version, [], [DemoIds.Executive]),
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Editor, WorkspaceRole.Editor], [DemoIds.Executive]),
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Editor], []),
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Editor], [DemoIds.Executive, DemoIds.Executive])
        })
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}", request), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Editor], [DemoIds.ForeignExecutive])), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Outsider}",
            new UpdateMemberRequest(1, [WorkspaceRole.Admin], [])), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Admin}",
            ScopedUpdate(1, [], active: false)), HttpStatusCode.Conflict, "lastAdmin");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Admin}",
            new UpdateMemberRequest(1, [WorkspaceRole.Editor], [DemoIds.Executive])), HttpStatusCode.Conflict, "lastAdmin");
        var changed = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(editor.Version, [WorkspaceRole.Admin, WorkspaceRole.Editor], [DemoIds.Executive]));
        Assert.Equal(editor.Version + 1, changed.Version);
        using var secondAdmin = await f.LoginAsync(DemoIds.Editor);
        var removed = await secondAdmin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Admin}", ScopedUpdate(1, [], active: false));
        Assert.Empty(removed.Roles); Assert.Empty(removed.ExecutiveIds);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, W + "/members"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await secondAdmin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            ScopedUpdate(changed.Version, [], active: false)), HttpStatusCode.Conflict, "lastAdmin");
    }

    [Fact]
    public async Task Private_grants_are_owner_only_versioned_preserved_on_unrelated_roles_and_erased_on_membership_removal()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var candidates = await owner.GetAsync<AccountDto[]>(E + "/private-access/candidates");
        Assert.Equal(4, candidates.Length);
        Assert.Contains(candidates, a => a.Id == DemoIds.Editor);
        Assert.Contains(candidates, a => a.Id == DemoIds.Admin);
        Assert.DoesNotContain(candidates, a => a.Id == DemoIds.Outsider);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get,
            $"/api/workspaces/{DemoIds.OtherWorkspace}/executives/{DemoIds.ForeignExecutive}/private-access/candidates"), HttpStatusCode.NotFound);
        var access = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == DemoIds.Editor);
        access = await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Editor, true, access.Version));
        Assert.True(access.Granted);
        Assert.Equal(2, (await Members(admin)).Single(m => m.Account.Id == DemoIds.Editor).Version);
        await editor.GetAsync<InsightDto[]>(E + "/insights");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, $"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(1, [WorkspaceRole.Approver], [DemoIds.OtherExecutive])), HttpStatusCode.Conflict, "staleVersion");
        var member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}",
            new UpdateMemberRequest(2, [WorkspaceRole.Approver], [DemoIds.OtherExecutive]));
        Assert.Equal(3, member.Version);
        Assert.Contains(DemoIds.Executive, member.ExecutiveIds); // Private reference survived a public-role change.
        Assert.Contains(DemoIds.OtherExecutive, member.ExecutiveIds);
        await editor.GetAsync<InsightDto[]>(E + "/insights");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Put, E + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Editor, false, access.Version)), HttpStatusCode.Conflict, "staleVersion");
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}", ScopedUpdate(member.Version, [], active: false));
        Assert.Equal(4, member.Version);
        Assert.DoesNotContain(await owner.GetAsync<AccountDto[]>(E + "/private-access/candidates"), a => a.Id == DemoIds.Editor);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.NotFound);
        member = await admin.PutAsync<MemberDto>($"{W}/members/{DemoIds.Editor}",
            ScopedUpdate(member.Version, [new(DemoIds.Executive, [WorkspaceRole.Editor])], active: true));
        Assert.Equal(5, member.Version);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden);
        Assert.False((await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == DemoIds.Editor).Granted);
        // A member with no executive grant uses absent revision zero.
        var noGrant = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(p => p.AccountId == DemoIds.Admin);
        Assert.Equal(0, noGrant.Version);
        noGrant = await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Admin, true, 0));
        await admin.GetAsync<InsightDto[]>(E + "/insights");
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, E + "/private-access/candidates"), HttpStatusCode.Forbidden);
        Assert.False((await admin.GetAsync<ExecutiveDto[]>(W + "/executives")).Single(p => p.Id == DemoIds.Executive).Capabilities.Draft);
        await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Admin, false, noGrant.Version));
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Put, E + "/private-access",
            new SetPrivateAccessRequest(DemoIds.Outsider, true, 0)), HttpStatusCode.NotFound);
    }
}
