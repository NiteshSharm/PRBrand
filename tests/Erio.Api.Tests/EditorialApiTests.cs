using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erio.Application;
using Erio.Application.Persistence;
using Erio.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class EditorialApiTests
{
    private const string E = SqlApiFixture.Scope;
    private const string W = "/api/workspaces/20000000-0000-0000-0000-000000000001";
    private const string Quote = "I believe small measurable experiments improve operational learning.";
    private const string Passage = "The synthetic study describes teams running small measurable experiments.";
    private const string Canary = "PRIVATE-CANARY-never-public";

    private sealed record Materials(InsightDto Insight, ExcerptDto Excerpt, SignalDto Signal, DraftDto Draft);

    private static CreateDraftRequest DraftRequest(ExcerptDto excerpt, SignalDto signal, ContentFormat format = ContentFormat.LinkedIn) =>
        new("Synthetic post", format, "Operations leaders", "Thoughtful", "Measured learning", [excerpt.Id], [signal.Id]);
    private static DraftCommandRequest Command(DraftDto draft) => new(draft.Version, draft.CurrentVersionId, "Synthetic editorial review.");
    private static ExportRequest Export(DraftDto draft) => new(draft.Version, draft.CurrentVersionId, draft.Approval!.Id);

    private static async Task<Materials> CaptureAsync(ApiClient owner, ApiClient editor, bool createDraft = true, ContentFormat format = ContentFormat.LinkedIn)
    {
        var text = $"{Canary} Unannounced numbers. {Quote} Private strategy.";
        var insight = await owner.PostAsync<InsightDto>(E + "/insights",
            new CreateInsightRequest(text, "Avery Morgan", "Private interview", "Synthetic text intake", DateTimeOffset.UtcNow, "Operations"));
        var excerpt = await owner.PostAsync<ExcerptDto>(E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, text.IndexOf(Quote, StringComparison.Ordinal), Quote.Length, "Public learning lesson"));
        Assert.False(excerpt.Cleared);
        Assert.Equal(Quote, excerpt.Text);
        excerpt = await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{excerpt.Id}/clear", new ClearanceRequest(excerpt.Version, "Explicit owner review of this exact excerpt."));
        var signal = await editor.PostAsync<SignalDto>(E + "/signals",
            new CreateSignalRequest("Synthetic source", "A summary is not support", "https://example.com/synthetic", "Synthetic Research",
                DateTimeOffset.UtcNow, Passage, "Operations"));
        var draft = createDraft ? await editor.PostAsync<DraftDto>(E + "/drafts", DraftRequest(excerpt, signal, format)) : null!;
        return new(insight, excerpt, signal, draft);
    }

    private static async Task<DraftDto> CheckAllAsync(ApiClient reviewer, DraftDto draft)
    {
        foreach (var claim in draft.Claims.ToArray())
            draft = await reviewer.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported, claim.EvidenceIds,
                    "I reviewed the exact selected passage and its attribution."));
        return draft;
    }

    private static async Task<DraftDto> ApproveAsync(ApiClient editor, ApiClient approver, DraftDto draft)
    {
        draft = await CheckAllAsync(editor, draft);
        draft = await editor.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit", Command(draft));
        return await approver.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/approve", Command(draft));
    }

    [Fact]
    public async Task Happy_workflow_private_capture_human_checks_exact_export_audit_and_retry()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var profile = Assert.Single(await owner.GetAsync<ExecutiveDto[]>(W + "/executives"));
        Assert.True(profile.Capabilities.ManageKnowledge);
        var update = new UpdateExecutiveRequest(profile.Version, profile.Name, "Chief executive", profile.Audience, profile.Positioning, profile.SensitiveTopics, profile.Examples);
        profile = await owner.PutAsync<ExecutiveDto>(E, update);
        Assert.Equal(2, profile.Version);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Put, E, update), HttpStatusCode.Conflict, "staleVersion");
        var m = await CaptureAsync(owner, editor);
        Assert.Equal("private", m.Insight.Status);
        Assert.Equal(Quote + "\n\n" + Passage, m.Draft.Text);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(m.Draft, ApiClient.Json));
        Assert.All(m.Draft.Claims, c => { Assert.True(c.Required); Assert.Equal(EvidenceCheck.Unreviewed, c.Check); });
        var inReview = await editor.PostAsync<DraftDto>($"{E}/drafts/{m.Draft.Id}/submit", Command(m.Draft));
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, $"{E}/drafts/{inReview.Id}/approve", Command(inReview)),
            HttpStatusCode.Conflict, "unresolvedEvidence");
        var checkedDraft = await CheckAllAsync(approver, inReview);
        Assert.NotEqual(inReview.CurrentVersionId, checkedDraft.CurrentVersionId);
        Assert.True(checkedDraft.Version > inReview.Version);
        var approved = await approver.PostAsync<DraftDto>($"{E}/drafts/{checkedDraft.Id}/approve", Command(checkedDraft));
        Assert.Equal(DraftState.Approved, approved.State);
        Assert.Equal(DemoIds.Approver, approved.Approval!.ApproverId);
        Assert.Equal(approved.CurrentVersionId, approved.Approval.VersionId);
        var key = Guid.NewGuid();
        var export = await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        var replay = await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        Assert.Equal(export, replay);
        Assert.Equal(approved.Text, export.Text);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(export.Text))), export.ContentHash);
        await using var db = f.Db();
        Assert.Equal(1, await db.ExportReceipts.CountAsync());
        Assert.Equal(export.Text, (await db.DraftVersions.SingleAsync(x => x.Id == export.VersionId)).Text);
        var audit = await admin.GetAsync<AuditEventDto[]>(W + "/audit");
        Assert.Contains(audit, a => a.Action == "excerpt.cleared.public");
        Assert.Contains(audit, a => a.Action == "draft.approved.exactVersion" && a.ActorId == DemoIds.Approver);
        Assert.Contains(audit, a => a.Action == "export.completed.externalCopy");
        Assert.Contains(audit, a => a.Action == "export.replayed.reauthorized");
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(audit, ApiClient.Json));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", new
        {
            expectedVersion = approved.Version,
            versionId = approved.CurrentVersionId,
            approvalId = approved.Approval.Id,
            text = "Client substitution"
        }, Guid.NewGuid()), HttpStatusCode.BadRequest, "invalidRequest");
    }

    [Fact]
    public async Task Unauthorized_headers_private_roles_wrong_workspace_and_executive_are_denied()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var anonymous = f.Anonymous();
        anonymous.Http.DefaultRequestHeaders.Add("X-Account-Id", DemoIds.Owner.ToString());
        anonymous.Http.DefaultRequestHeaders.Add("X-Role", "admin,executive,editor,approver");
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Unauthorized, "unauthenticated");
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Post, E + "/drafts", new { }), HttpStatusCode.Unauthorized, "unauthenticated");
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        var m = await CaptureAsync(owner, editor);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.Forbidden, "permissionDenied");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + "/excerpts"), HttpStatusCode.Forbidden, "permissionDenied");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, $"{E}/excerpts/{m.Excerpt.Id}/history"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/excerpts/{m.Excerpt.Id}/revoke",
            new ClearanceRequest(m.Excerpt.Version, "Unauthorized editor clearance action")), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, E + "/signals",
            new CreateSignalRequest("Denied", "", "https://example.com", "Example", DateTimeOffset.UtcNow, "Denied", "")), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{m.Draft.Id}/approve", Command(m.Draft)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, E + "/insights"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, $"{E}/drafts/{m.Draft.Id}"), HttpStatusCode.NotFound);
        var metadata = await admin.GetAsync<ExecutiveDto[]>(W + "/executives");
        Assert.Equal(2, metadata.Length);
        Assert.All(metadata, p =>
        {
            Assert.Empty(p.Audience); Assert.Empty(p.Positioning); Assert.Empty(p.SensitiveTopics); Assert.Empty(p.Examples);
            Assert.Equal(new(false, false, false, false, false, false), p.Capabilities);
        });
        var otherExecutive = W + "/executives/" + DemoIds.OtherExecutive;
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, otherExecutive + "/signals"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, otherExecutive + "/drafts", DraftRequest(m.Excerpt, m.Signal)), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, W + "/executives"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, $"{E}/drafts/{m.Draft.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, "/api/workspaces/" + DemoIds.OtherWorkspace + "/executives"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, W + "/audit"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Uncleared_private_inputs_and_forged_csrf_never_reach_generation()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var insight = await owner.PostAsync<InsightDto>(E + "/insights", new CreateInsightRequest(Canary, "Avery", "", "Private text", DateTimeOffset.UtcNow, ""));
        var excerpt = await owner.PostAsync<ExcerptDto>(E + "/excerpts", new CreateExcerptRequest(insight.Id, insight.Version, 0, Canary.Length, ""));
        Assert.Empty(await editor.GetAsync<PublicExcerptDto[]>(E + "/excerpts/eligible"));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("Denied", ContentFormat.LinkedIn, "", "", "", [excerpt.Id], [])), HttpStatusCode.Conflict, "ineligibleEvidence");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("Denied", ContentFormat.LinkedIn, "", "", "", [insight.Id], [])), HttpStatusCode.Conflict, "ineligibleEvidence");
        var request = new CreateSignalRequest("Denied", "", "https://example.com", "Synthetic", DateTimeOffset.UtcNow, "A passage", "");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/signals", request, csrf: "forged-token"), HttpStatusCode.Forbidden, "invalidCsrf");
        using var otherCookie = f.Anonymous();
        await otherCookie.RefreshAsync();
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/signals", request, csrf: otherCookie.Csrf), HttpStatusCode.Forbidden, "invalidCsrf");
        await using var db = f.Db();
        Assert.Empty(await db.Drafts.ToArrayAsync());
        Assert.Empty(await db.Signals.ToArrayAsync());
    }

    [Fact]
    public async Task Edit_invalidates_signoff_stale_version_and_previous_export_replay()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, approver, m.Draft);
        var key = Guid.NewGuid();
        await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        var edited = await editor.PutAsync<DraftDto>($"{E}/drafts/{approved.Id}",
            new EditDraftRequest(approved.Version, approved.CurrentVersionId, approved.Text! + "\nAn unsupported new claim.", "Add an intentionally unsupported claim."));
        Assert.Null(edited.Approval);
        Assert.Equal(DraftState.Draft, edited.State);
        Assert.NotEqual(approved.CurrentVersionId, edited.CurrentVersionId);
        Assert.All(edited.Claims, c => Assert.Equal(EvidenceCheck.Unreviewed, c.Check));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key), HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/approve", Command(approved)), HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{edited.Id}/export",
            new ExportRequest(edited.Version, edited.CurrentVersionId, approved.Approval!.Id), Guid.NewGuid()), HttpStatusCode.Conflict, "approvalRequired");
        var history = await editor.GetAsync<DraftVersionSummaryDto[]>($"{E}/drafts/{edited.Id}/versions");
        Assert.Contains(history, v => v.Id == approved.CurrentVersionId && !v.Current);
        Assert.Equal(1, history.Count(x => x.Current));
        Assert.DoesNotContain("text", JsonSerializer.SerializeToElement(history, ApiClient.Json)[0].EnumerateObject().Select(x => x.Name));
    }

    [Fact]
    public async Task Revocation_masks_current_and_historical_content_and_blocks_even_replay()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, approver, m.Draft);
        var key = Guid.NewGuid();
        await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{m.Excerpt.Id}/revoke", new ClearanceRequest(m.Excerpt.Version, "Revoke exact excerpt after further review."));
        var masked = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Equal(DraftState.Invalidated, masked.State);
        Assert.Null(masked.Text); Assert.Null(masked.Approval);
        Assert.Empty(masked.Claims); Assert.Empty(masked.Evidence);
        Assert.True(masked.HadExternalTransfer);
        Assert.Contains("external copies", masked.ContentUnavailableReason!);
        Assert.DoesNotContain(Quote, JsonSerializer.Serialize(masked, ApiClient.Json));
        var list = await editor.GetAsync<DraftDto[]>(E + "/drafts");
        Assert.Null(Assert.Single(list).Text);
        var versions = await editor.GetAsync<DraftVersionSummaryDto[]>($"{E}/drafts/{approved.Id}/versions");
        Assert.All(versions, v => Assert.Empty(v.RevisionInstruction));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key), HttpStatusCode.Conflict, "staleVersion");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export",
            new ExportRequest(masked.Version, masked.CurrentVersionId, approved.Approval!.Id), Guid.NewGuid()), HttpStatusCode.Conflict, "ineligibleEvidence");
        await using var db = f.Db();
        Assert.Equal(1, await db.ExportReceipts.CountAsync());
        Assert.Equal(1, await db.Approvals.CountAsync());
        var events = await owner.GetAsync<ClearanceEventDto[]>($"{E}/excerpts/{m.Excerpt.Id}/history");
        Assert.Contains(events, ev => ev.Action == "revoked" && ev.ActorId == DemoIds.Owner);
    }

    [Theory]
    [InlineData("correct")]
    [InlineData("delete")]
    [InlineData("signal")]
    public async Task Material_evidence_mutations_invalidate_dependencies(string action)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, owner, m.Draft);
        if (action == "correct")
        {
            await owner.PutAsync<InsightDto>($"{E}/insights/{m.Insight.Id}", new CorrectInsightRequest(m.Insight.Version, "Corrected private insight", "", ""));
            await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/excerpts/{m.Excerpt.Id}/clear",
                new ClearanceRequest(m.Excerpt.Version + 1, "Cannot clear superseded material.")), HttpStatusCode.Conflict, "supersededExcerpt");
        }
        else if (action == "delete")
        {
            await owner.PostAsync<JsonElement>($"{E}/insights/{m.Insight.Id}/delete", new VersionRequest(m.Insight.Version));
            Assert.Empty(await owner.GetAsync<InsightDto[]>(E + "/insights"));
            Assert.Empty(await owner.GetAsync<ExcerptDto[]>(E + "/excerpts"));
        }
        else
            await editor.PutAsync<SignalDto>($"{E}/signals/{m.Signal.Id}", new UpdateSignalRequest(m.Signal.Version, "Corrected source", "", "Updated source passage", ""));
        var draft = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Equal(DraftState.Invalidated, draft.State);
        Assert.Null(draft.Text); Assert.Empty(draft.Claims); Assert.Empty(draft.Evidence); Assert.Null(draft.Approval);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/export", Export(approved), Guid.NewGuid()), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Unsupported_stale_contradictory_unreviewed_and_arbitrary_support_cannot_be_approved()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var m = await CaptureAsync(owner, editor);
        var draft = m.Draft;
        var claim = draft.Claims.Single(c => c.Kind == ClaimKind.ExternalFact);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/claims/check",
            new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported, [Guid.NewGuid()], "Forged evidence must not be trusted.")), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/claims/check",
            new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported, [m.Excerpt.Id], "This selected item does not support the factual claim.")), HttpStatusCode.Conflict, "unsupportedClaim");
        draft = await editor.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit", Command(draft));
        foreach (var check in new[] { EvidenceCheck.Unsupported, EvidenceCheck.Stale, EvidenceCheck.Contradictory, EvidenceCheck.Unreviewed })
        {
            draft = await editor.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, check, [m.Signal.Id], "This claim still requires appropriate verification."));
            await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/approve", Command(draft)), HttpStatusCode.Conflict, "unresolvedEvidence");
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/claims/check", new
        {
            expectedVersion = draft.Version,
            versionId = draft.CurrentVersionId,
            claimId = claim.Id,
            check = "supported",
            evidenceIds = new[] { m.Signal.Id },
            rationale = "Try to evade evidence with a reclassification.",
            kind = "executiveOpinion",
            required = false
        }), HttpStatusCode.BadRequest, "invalidRequest");
    }

    [Fact]
    public async Task Concurrent_edits_and_repeated_export_are_serialized_and_deduplicated()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, owner, m.Draft);
        var key = Guid.NewGuid();
        var exports = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key)));
        Assert.Single(exports.Select(x => x.ReceiptId).Distinct());
        var edit = new EditDraftRequest(approved.Version, approved.CurrentVersionId, approved.Text!, "Concurrent review revision.");
        var edits = await Task.WhenAll(editor.SendAsync(HttpMethod.Put, $"{E}/drafts/{approved.Id}", edit),
            editor.SendAsync(HttpMethod.Put, $"{E}/drafts/{approved.Id}", edit));
        Assert.Single(edits, x => x.StatusCode == HttpStatusCode.OK);
        await ApiClient.ProblemAsync(Assert.Single(edits, x => x.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict, "staleVersion");
        foreach (var response in edits) response.Dispose();
        await using var db = f.Db();
        Assert.Equal(1, await db.ExportReceipts.CountAsync());
        Assert.Equal(approved.CurrentVersionNumber + 1, await db.DraftVersions.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Current_membership_and_grants_are_reread_even_for_cached_export_receipts(bool revokeGrant)
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, owner, m.Draft);
        var key = Guid.NewGuid();
        await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        await using (var db = f.Db())
        {
            await new WorkspaceGate(db).RunAsync(DemoIds.Admin, DemoIds.Workspace, null, Capability.Admin, async _ =>
            {
                if (revokeGrant)
                {
                    var grant = await db.ExecutiveGrants.SingleAsync(x => x.WorkspaceId == DemoIds.Workspace &&
                        x.ExecutiveId == DemoIds.Executive && x.AccountId == DemoIds.Editor);
                    grant.Editor = false; grant.Version++;
                }
                else
                {
                    var membership = await db.Memberships.SingleAsync(x => x.WorkspaceId == DemoIds.Workspace && x.AccountId == DemoIds.Editor);
                    membership.Active = false; membership.Version++;
                }
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = DemoIds.Workspace,
                    ActorId = DemoIds.Admin,
                    Action = revokeGrant ? "permission.revoked" : "membership.deactivated",
                    ResourceType = "account",
                    ResourceId = DemoIds.Editor,
                    At = DateTimeOffset.UtcNow,
                    CorrelationId = "test-permission-change"
                });
                return true;
            });
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, $"{E}/drafts/{approved.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), key), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Revocation_wins_against_export_using_a_real_two_connection_SQL_barrier()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, owner, m.Draft);
        f.Barrier.Arm();
        var revoke = owner.PostAsync<ExcerptDto>($"{E}/excerpts/{m.Excerpt.Id}/revoke",
            new ClearanceRequest(m.Excerpt.Version, "Deterministic concurrent revocation."));
        var first = await f.Barrier.FirstHeld.WaitAsync(TimeSpan.FromSeconds(15));
        var export = editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{approved.Id}/export", Export(approved), Guid.NewGuid());
        var second = await f.Barrier.SecondExecuting.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.NotEqual(first, second);
        try
        {
            await using var observer = new SqlConnection(f.ConnectionString);
            await observer.OpenAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var blocked = false;
            while (!blocked)
            {
                await using var command = observer.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @second AND blocking_session_id = @first AND wait_type LIKE 'LCK%';";
                command.Parameters.AddWithValue("@second", second); command.Parameters.AddWithValue("@first", first);
                blocked = Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 1;
                if (!blocked) await Task.Yield();
            }
            Assert.False(export.IsCompleted);
        }
        finally { f.Barrier.Release(); }
        await revoke;
        await ApiClient.ProblemAsync(await export, HttpStatusCode.Conflict, "staleVersion");
        var draft = await editor.GetAsync<DraftDto>($"{E}/drafts/{approved.Id}");
        Assert.Null(draft.Text); Assert.Equal(DraftState.Invalidated, draft.State);
        await using var db = f.Db();
        Assert.Equal(0, await db.ExportReceipts.CountAsync());
    }

    [Fact]
    public async Task SQL_persistence_survives_host_restart_and_internal_memos_never_export()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        Guid draftId;
        ExportDto receipt;
        ExportRequest request;
        var key = Guid.NewGuid();
        using (var owner = await f.LoginAsync(DemoIds.Owner))
        using (var editor = await f.LoginAsync(DemoIds.Editor))
        {
            var m = await CaptureAsync(owner, editor);
            var approved = await ApproveAsync(editor, owner, m.Draft);
            draftId = approved.Id; request = Export(approved);
            receipt = await editor.PostAsync<ExportDto>($"{E}/drafts/{draftId}/export", request, key);
            var privateAccess = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access"))
                .Single(x => x.AccountId == DemoIds.Editor);
            await owner.PutAsync<PrivateAccessDto>(E + "/private-access",
                new SetPrivateAccessRequest(DemoIds.Editor, true, privateAccess.Version));
            var memo = await editor.PostAsync<DraftDto>(E + "/drafts", DraftRequest(m.Excerpt, m.Signal, ContentFormat.InternalMemo));
            memo = await ApproveAsync(editor, owner, memo);
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{memo.Id}/export", Export(memo), Guid.NewGuid()), HttpStatusCode.Conflict, "internalExportBlocked");
        }
        await f.RestartAsync();
        using var restartedEditor = await f.LoginAsync(DemoIds.Editor);
        var loaded = await restartedEditor.GetAsync<DraftDto>($"{E}/drafts/{draftId}");
        Assert.Equal(DraftState.Approved, loaded.State);
        Assert.Equal(receipt.Text, loaded.Text);
        var replay = await restartedEditor.PostAsync<ExportDto>($"{E}/drafts/{draftId}/export", request, key);
        Assert.Equal(receipt, replay);
    }

    [Fact]
    public async Task OIDC_unconfigured_is_explicit_and_hosted_marker_disables_demo_without_fallback()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var anonymous = f.Anonymous();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var session = await anonymous.GetAsync<SessionDto>("/api/session");
        Assert.False(session.OidcConfigured); Assert.False(session.Authenticated);
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, "/api/auth/login"), HttpStatusCode.ServiceUnavailable, "notConfigured");
        var previous = Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID");
        try
        {
            Environment.SetEnvironmentVariable("WEBSITE_INSTANCE_ID", "synthetic-hosted-gate-test");
            session = await anonymous.GetAsync<SessionDto>("/api/session");
            Assert.False(session.DemoEnabled); Assert.Empty(session.Personas);
            Assert.False((await owner.GetAsync<SessionDto>("/api/session")).Authenticated);
            await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, W + "/executives"), HttpStatusCode.Unauthorized);
            await anonymous.RefreshAsync();
            await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Post, "/api/auth/demo",
                new DemoLoginRequest(DemoIds.Owner)), HttpStatusCode.NotFound);
        }
        finally { Environment.SetEnvironmentVariable("WEBSITE_INSTANCE_ID", previous); }
    }

    [Fact]
    public async Task Request_changes_requires_fresh_review_and_export_keys_cannot_be_repurposed()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var m = await CaptureAsync(owner, editor);
        var approved = await ApproveAsync(editor, approver, m.Draft);
        var key = Guid.NewGuid();
        await editor.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", Export(approved), key);
        var changes = await approver.PostAsync<DraftDto>($"{E}/drafts/{approved.Id}/request-changes", Command(approved));
        Assert.Equal(DraftState.ChangesRequested, changes.State);
        Assert.Null(changes.Approval);
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, $"{E}/drafts/{changes.Id}/approve", Command(changes)),
            HttpStatusCode.Conflict, "invalidTransition");
        var reviewed = await editor.PostAsync<DraftDto>($"{E}/drafts/{changes.Id}/submit", Command(changes));
        var reapproved = await approver.PostAsync<DraftDto>($"{E}/drafts/{reviewed.Id}/approve", Command(reviewed));
        Assert.NotEqual(approved.Approval!.Id, reapproved.Approval!.Id);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{reapproved.Id}/export", Export(reapproved), key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        var second = await editor.PostAsync<DraftDto>(E + "/drafts", DraftRequest(m.Excerpt, m.Signal));
        second = await ApproveAsync(editor, approver, second);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{second.Id}/export", Export(second), key),
            HttpStatusCode.Conflict, "idempotencyConflict");
    }

    [Fact]
    public async Task Bounds_safe_URLs_exact_UTF16_offsets_and_admin_profile_creation_are_enforced()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var createProfile = new CreateExecutiveRequest("New synthetic executive", "CEO", "Private audience",
            "Private position", "Private topics", "Private examples", DemoIds.Owner);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, W + "/executives", createProfile), HttpStatusCode.Forbidden);
        var profile = await admin.PostAsync<ExecutiveDto>(W + "/executives", createProfile);
        Assert.False(profile.Capabilities.ReadPrivate);
        Assert.Empty(profile.SensitiveTopics); Assert.Empty(profile.Examples);
        var ownerProfiles = await owner.GetAsync<ExecutiveDto[]>(W + "/executives");
        Assert.True(ownerProfiles.Single(p => p.Id == profile.Id).Capabilities.ManageKnowledge);
        var insight = await owner.PostAsync<InsightDto>(E + "/insights", new CreateInsightRequest("A😀B", "Avery", "", "Synthetic", DateTimeOffset.UtcNow, ""));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, -1, 1, "")), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, 1, 1, "")), HttpStatusCode.BadRequest);
        var exact = await owner.PostAsync<ExcerptDto>(E + "/excerpts", new CreateExcerptRequest(insight.Id, insight.Version, 1, 2, ""));
        Assert.Equal("😀", exact.Text);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version + 1, 0, 1, "")), HttpStatusCode.Conflict, "staleVersion");
        foreach (var url in new[] { "file:///C:/private", "/relative", "http://127.0.0.1/a", "http://[::1]/a", "http://169.254.169.254/a", "https://u:p@example.com/a" })
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/signals",
                new CreateSignalRequest("Invalid source", "", url, "Synthetic", DateTimeOffset.UtcNow, "A passage", "")), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/signals",
            new CreateSignalRequest(new string('x', 301), "", "https://example.com", "Synthetic", DateTimeOffset.UtcNow, "A passage", "")), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("Invalid", ContentFormat.LinkedIn, "", "", "", [exact.Id, exact.Id], [])), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Same_workspace_wrong_executive_and_foreign_resource_IDs_are_not_evidence_authority()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        var foreignScope = $"/api/workspaces/{DemoIds.OtherWorkspace}/executives/{DemoIds.ForeignExecutive}";
        var foreignInsight = await outsider.PostAsync<InsightDto>(foreignScope + "/insights",
            new CreateInsightRequest("Foreign private insight", "Casey", "", "Synthetic", DateTimeOffset.UtcNow, ""));
        var foreign = await outsider.PostAsync<ExcerptDto>(foreignScope + "/excerpts",
            new CreateExcerptRequest(foreignInsight.Id, 1, 0, 7, ""));
        foreign = await outsider.PostAsync<ExcerptDto>($"{foreignScope}/excerpts/{foreign.Id}/clear",
            new ClearanceRequest(foreign.Version, "Explicit foreign owner clearance."));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("Denied", ContentFormat.LinkedIn, "", "", "", [foreign.Id], [])), HttpStatusCode.Conflict, "ineligibleEvidence");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/excerpts",
            new CreateExcerptRequest(foreignInsight.Id, 1, 0, 1, "")), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/excerpts/{foreign.Id}/revoke",
            new ClearanceRequest(foreign.Version, "Must not revoke a foreign resource.")), HttpStatusCode.NotFound);
        var m = await CaptureAsync(owner, editor);
        var foreignDraftRequest = new CreateDraftRequest("Foreign post", ContentFormat.LinkedIn, "", "", "", [foreign.Id], []);
        var foreignDraft = await outsider.PostAsync<DraftDto>(foreignScope + "/drafts", foreignDraftRequest);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, $"{E}/drafts/{foreignDraft.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/drafts/{foreignDraft.Id}/export",
            new ExportRequest(foreignDraft.Version, foreignDraft.CurrentVersionId, Guid.NewGuid()), Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, $"{E}/signals/{Guid.NewGuid()}",
            new UpdateSignalRequest(m.Signal.Version, "Wrong ID", "", "Wrong scope", "")), HttpStatusCode.NotFound);
    }
}
