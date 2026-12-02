using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Erio.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Erio.Api.Tests;

public sealed class IntelligenceOperationsTests
{
    private const string E = SqlApiFixture.Scope;
    private const string Foreign = "/api/workspaces/20000000-0000-0000-0000-000000000002/executives/30000000-0000-0000-0000-000000000003";
    private const string Canary = "PRIVATE-INTELLIGENCE-never-public";

    [Fact]
    public async Task Source_creation_never_fetches_explicit_run_is_durable_idempotent_and_duplicate_poll_preserves_unknown_dates()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var source = await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest());
        Assert.False(source.Enabled); Assert.True(source.Approved);
        Assert.Null(source.LastRunAt); Assert.Null(source.LastSuccessAt);
        Assert.Empty(await editor.GetAsync<SignalDto[]>(E + "/signals"));
        Assert.Empty(await editor.GetAsync<JobDto[]>(E + "/jobs"));
        source = await EnableAsync(editor, source);
        var key = Guid.NewGuid();
        var request = new VersionRequest(source.Version);
        var results = await Task.WhenAll(
            editor.PostAsync<JobDto>($"{E}/sources/{source.Id}/run", request, key),
            editor.PostAsync<JobDto>($"{E}/sources/{source.Id}/run", request, key));
        Assert.Equal(results[0].Id, results[1].Id);
        Assert.Equal(FeedIngestionJobHandler.JobKind, results[0].Kind);
        Assert.Equal("queued", results[0].Status);
        Assert.Empty(await editor.GetAsync<SignalDto[]>(E + "/signals"));
        Assert.True(await ProcessAsync(f.Factory)); Assert.False(await ProcessAsync(f.Factory));
        var signals = await editor.GetAsync<SignalDto[]>(E + "/signals");
        Assert.Equal(3, signals.Length);
        Assert.Single(signals, s => s.PublishedAt is null);
        Assert.All(signals, s => Assert.False(string.IsNullOrWhiteSpace(s.Publisher)));
        var finished = Assert.Single(await editor.GetAsync<SourceDto[]>(E + "/sources"));
        Assert.NotNull(finished.LastRunAt); Assert.NotNull(finished.LastSuccessAt); Assert.Null(finished.LastErrorCode);
        await RunAsync(editor, finished);
        Assert.True(await ProcessAsync(f.Factory)); Assert.False(await ProcessAsync(f.Factory));
        var duplicate = await editor.GetAsync<SignalDto[]>(E + "/signals");
        Assert.Equal(signals.OrderBy(s => s.Id), duplicate.OrderBy(s => s.Id));
        await f.RestartAsync();
        using var restored = await f.LoginAsync(DemoIds.Editor);
        Assert.Equal(3, (await restored.GetAsync<SignalDto[]>(E + "/signals")).Length);
        await using var db = f.Db();
        Assert.All(await db.Signals.ToArrayAsync(), s => Assert.Equal(SignalUrls.Hash(s.SourceUrl), s.CanonicalUrlHash));
        Assert.Equal(2, await db.BackgroundJobs.CountAsync());
    }

    [Fact]
    public async Task Sources_validate_configuration_and_editor_role_and_foreign_resource_ids_do_not_authorize()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        using var anonymous = f.Anonymous();
        foreach (var request in new[]
        {
            SourceRequest() with { Quality = 0 }, SourceRequest() with { Quality = 6 },
            SourceRequest() with { FrequencyMinutes = 14 }, SourceRequest() with { FrequencyMinutes = 10081 },
            SourceRequest() with { Topics = ["Operations", "operations"] },
            SourceRequest() with { Url = "https://127.0.0.1/feed.xml" },
            SourceRequest() with { Url = "https://fixtures.example.test/industry.xml?token=secret" }
        })
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/sources", request), HttpStatusCode.BadRequest);
        var source = await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest() with { Url = "https://never-fetched.example.test/feed.xml" });
        Assert.False(source.Enabled); Assert.False(source.Approved);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, $"{E}/sources/{source.Id}",
            Update(source, true)), HttpStatusCode.Conflict, "sourceNotApproved");
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/sources/{source.Id}/run",
            new VersionRequest(source.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "sourceNotEligible");
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, E + "/sources", SourceRequest()), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Post, E + "/sources", SourceRequest()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, E + "/sources"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, E + "/sources"), HttpStatusCode.Unauthorized);
        var foreign = await outsider.PostAsync<SourceDto>(Foreign + "/sources", SourceRequest());
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, $"{E}/sources/{foreign.Id}", Update(foreign, true)), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/sources/{foreign.Id}/run",
            new VersionRequest(foreign.Version), Guid.NewGuid()), HttpStatusCode.NotFound);
        Assert.Empty(await editor.GetAsync<JobDto[]>(E + "/jobs"));
        Assert.Empty(await editor.GetAsync<SignalDto[]>(E + "/signals"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transient_feed_failure_is_visible_then_retry_is_deduplicated(bool automatic)
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var source = await EnableAsync(editor, await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        var job = await RunAsync(editor, source);
        var reader = new TestFeed((call, ct) => call == 1
            ? throw new ProviderFailureException("fixtureBusy", retryable: true) : FeedAsync(ct));
        using var workers = Workers(f, reader);
        Assert.True(await ProcessAsync(workers));
        job = await editor.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("failed", job.Status); Assert.Equal("fixtureBusy", job.ErrorCode); Assert.NotNull(job.NextAttemptAt);
        Assert.Equal("fixtureBusy", Assert.Single(await editor.GetAsync<SourceDto[]>(E + "/sources")).LastErrorCode);
        Assert.False(await ProcessAsync(workers));
        if (automatic)
        {
            await using var db = f.Db();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [BackgroundJobs] SET [NextAttemptAt]=DATEADD(second,-1,SYSUTCDATETIME()) WHERE [Id]={job.Id}");
        }
        else
        {
            var request = new VersionRequest(job.Version);
            var key = Guid.NewGuid();
            var retry = await editor.PostAsync<JobDto>($"{E}/jobs/{job.Id}/retry", request, key);
            Assert.Equal(retry, await editor.PostAsync<JobDto>($"{E}/jobs/{job.Id}/retry", request, key));
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry", request, Guid.NewGuid()),
                HttpStatusCode.Conflict, "staleVersion");
        }
        Assert.True(await ProcessAsync(workers)); Assert.False(await ProcessAsync(workers));
        job = await editor.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("succeeded", job.Status); Assert.Equal(2, job.Attempts); Assert.Equal(2, reader.Calls);
        Assert.Equal(3, (await editor.GetAsync<SignalDto[]>(E + "/signals")).Length);
        Assert.Null(Assert.Single(await editor.GetAsync<SourceDto[]>(E + "/sources")).LastErrorCode);
    }

    [Fact]
    public async Task Feed_retries_are_bounded_and_settings_changes_during_HTTP_invalidate_commit()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var source = await EnableAsync(editor, await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        var job = await RunAsync(editor, source);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new TestFeed(async (_, ct) =>
        {
            entered.TrySetResult(); await release.Task.WaitAsync(ct); return await FeedAsync(ct);
        });
        using var workers = Workers(f, reader);
        var processing = ProcessAsync(workers);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            source = Assert.Single(await editor.GetAsync<SourceDto[]>(E + "/sources"));
            await editor.PutAsync<SourceDto>($"{E}/sources/{source.Id}", Update(source, false));
        }
        finally { release.TrySetResult(); }
        Assert.True(await processing);
        Assert.Equal("invalidated", (await editor.GetAsync<JobDto>($"{E}/jobs/{job.Id}")).Status);
        Assert.Empty(await editor.GetAsync<SignalDto[]>(E + "/signals"));
        source = await EnableAsync(editor, Assert.Single(await editor.GetAsync<SourceDto[]>(E + "/sources")));
        job = await RunAsync(editor, source);
        var failing = new TestFeed((_, _) => throw new ProviderFailureException("fixtureBusy", retryable: true));
        using var failingWorkers = Workers(f, failing);
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.True(await ProcessAsync(failingWorkers));
            job = await editor.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
            Assert.Equal(attempt, job.Attempts); Assert.Equal("failed", job.Status);
            if (attempt < 3)
            {
                await using var db = f.Db();
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [BackgroundJobs] SET [NextAttemptAt]=DATEADD(second,-1,SYSUTCDATETIME()) WHERE [Id]={job.Id}");
            }
        }
        Assert.Null(job.NextAttemptAt); Assert.False(await ProcessAsync(failingWorkers)); Assert.Equal(3, failing.Calls);
    }

    [Fact]
    public async Task Scheduler_competing_ticks_enqueue_one_due_slot_and_recheck_editor_authority()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        await EnableAsync(editor, await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        var counts = await Task.WhenAll(ScheduleAsync(f), ScheduleAsync(f));
        Assert.Equal(1, counts.Sum());
        Assert.Equal(0, await ScheduleAsync(f));
        Assert.True(await ProcessAsync(f.Factory));
        f.Clock.Advance(TimeSpan.FromMinutes(16));
        counts = await Task.WhenAll(ScheduleAsync(f), ScheduleAsync(f));
        Assert.Equal(1, counts.Sum());
        Assert.True(await ProcessAsync(f.Factory));
        await using (var db = f.Db())
        {
            var grant = await db.ExecutiveGrants.SingleAsync(x => x.AccountId == DemoIds.Editor && x.ExecutiveId == DemoIds.Executive);
            grant.Editor = false; grant.Version++; await db.SaveChangesAsync();
        }
        f.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(0, await ScheduleAsync(f));
        await using (var db = f.Db())
        {
            Assert.Equal(2, await db.BackgroundJobs.CountAsync());
            Assert.Equal(3, await db.Signals.CountAsync());
        }
    }

    [Fact]
    public async Task Matches_explain_only_current_cleared_scope_and_actions_are_versioned_and_revocation_hides_them()
    {
        await using var f = await FixtureAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        var cleared = await ExcerptAsync(owner, "Operations are improved by small measurable experiments.", clear: true);
        var privateExcerpt = await ExcerptAsync(owner, Canary, clear: false);
        await ExcerptAsync(outsider, "Operations in the other workspace are private to it.", clear: true, scope: Foreign);
        var source = await EnableAsync(editor, await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        await RunAsync(editor, source); await ProcessAsync(f.Factory);
        var matches = await editor.PostAsync<OpportunityDto[]>(E + "/opportunities/match", new { });
        Assert.Equal(3, matches.Length);
        Assert.All(matches, match =>
        {
            Assert.Equal(cleared.Id, match.ExcerptId); Assert.NotEmpty(match.Connection); Assert.NotEmpty(match.Stakeholder);
            Assert.NotEmpty(match.VerificationQuestions);
        });
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(matches, ApiClient.Json));
        Assert.Contains(matches, match => match.VerificationQuestions.Any(q => q.Contains("unknown", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(3, (await editor.PostAsync<OpportunityDto[]>(E + "/opportunities/match", new { })).Length);
        var match = matches[0];
        await ApiClient.ProblemAsync(await approver.SendAsync(HttpMethod.Post, $"{E}/opportunities/{match.Id}/action",
            new OpportunityActionRequest(match.Version, "accept", null)), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/opportunities/{match.Id}/action",
            new OpportunityActionRequest(match.Version, "defer", DateTimeOffset.UtcNow.AddMinutes(-1))), HttpStatusCode.BadRequest);
        var deferred = await editor.PostAsync<OpportunityDto>($"{E}/opportunities/{match.Id}/action",
            new OpportunityActionRequest(match.Version, "defer", f.Clock.GetUtcNow().AddDays(1)));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/opportunities/{match.Id}/action",
            new OpportunityActionRequest(match.Version, "accept", null)), HttpStatusCode.Conflict, "staleVersion");
        var accepted = await editor.PostAsync<OpportunityDto>($"{E}/opportunities/{match.Id}/action",
            new OpportunityActionRequest(deferred.Version, "accept", null));
        Assert.Equal("accepted", accepted.Status);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/opportunities/{match.Id}/generation-jobs",
            new OpportunityDraftRequest(accepted.Version, "Honest unavailable", ContentFormat.LinkedIn, "Leaders", "Clear"), Guid.NewGuid()),
            HttpStatusCode.ServiceUnavailable, "opportunityGenerationNotConfigured");
        var other = matches[1];
        Assert.Equal("dismissed", (await editor.PostAsync<OpportunityDto>($"{E}/opportunities/{other.Id}/action",
            new OpportunityActionRequest(other.Version, "dismiss", null))).Status);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/drafts",
            new CreateDraftRequest("No private bypass", ContentFormat.LinkedIn, "", "", "", [privateExcerpt.Id], [])),
            HttpStatusCode.Conflict, "ineligibleEvidence");
        await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{cleared.Id}/revoke", new ClearanceRequest(cleared.Version, "Synthetic revocation"));
        Assert.Empty(await editor.GetAsync<OpportunityDto[]>(E + "/opportunities"));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/opportunities/{accepted.Id}/action",
            new OpportunityActionRequest(accepted.Version, "accept", null)), HttpStatusCode.NotFound);
        await using var db = f.Db();
        Assert.Equal(3, await db.Opportunities.CountAsync());
    }

    [Fact]
    public async Task Changed_ingested_passage_invalidates_approved_draft_and_preserves_earlier_export_receipt()
    {
        await using var f = await FixtureAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var source = await EnableAsync(owner, await owner.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        await RunAsync(owner, source); await ProcessAsync(f.Factory);
        var signal = (await owner.GetAsync<SignalDto[]>(E + "/signals")).First(s => s.PublishedAt is not null);
        var draft = await owner.PostAsync<DraftDto>(E + "/drafts",
            new CreateDraftRequest("Exact approved source", ContentFormat.LinkedIn, "", "", "", [], [signal.Id]));
        draft = await ApproveAsync(owner, draft);
        var export = await owner.PostAsync<ExportDto>($"{E}/drafts/{draft.Id}/export",
            new ExportRequest(draft.Version, draft.CurrentVersionId, draft.Approval!.Id), Guid.NewGuid());
        Assert.Equal(draft.Text, export.Text);
        source = Assert.Single(await owner.GetAsync<SourceDto[]>(E + "/sources"));
        await RunAsync(owner, source);
        var reader = new TestFeed(async (_, ct) =>
        {
            var feed = await FeedAsync(ct);
            return feed with
            {
                Articles = feed.Articles.Select(a => a.CanonicalUrl == signal.SourceUrl
                ? a with { Summary = "&lt;b&gt;Corrected synthetic source passage.&lt;/b&gt;" } : a).ToArray()
            };
        });
        using var workers = Workers(f, reader);
        Assert.True(await ProcessAsync(workers));
        var invalidated = await owner.GetAsync<DraftDto>($"{E}/drafts/{draft.Id}");
        Assert.Equal(DraftState.Invalidated, invalidated.State); Assert.Null(invalidated.Approval); Assert.Null(invalidated.Text);
        var updated = (await owner.GetAsync<SignalDto[]>(E + "/signals")).Single(s => s.Id == signal.Id);
        Assert.Equal(signal.Version + 1, updated.Version);
        Assert.Equal("Corrected synthetic source passage.", updated.SupportingPassage);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/export",
            new ExportRequest(invalidated.Version, invalidated.CurrentVersionId, export.ApprovalId), Guid.NewGuid()),
            HttpStatusCode.Conflict, "ineligibleEvidence");
        await using var db = f.Db();
        Assert.Single(await db.ExportReceipts.ToArrayAsync());
    }

    [Fact]
    public async Task Metrics_compute_real_synthetic_counts_coverage_versions_and_separate_active_from_capture_elapsed()
    {
        await using var f = await FixtureAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var empty = await owner.GetAsync<MetricsDto>(E + "/metrics");
        Assert.Equal(0, empty.Captures); Assert.Equal(0, empty.Drafts); Assert.Equal(0, empty.Handoffs);
        Assert.Null(empty.MedianActiveMinutes); Assert.Null(empty.MedianElapsedHours);
        Assert.Null(empty.AcceptancePercent); Assert.Null(empty.EvidenceCoveragePercent); Assert.True(empty.Synthetic);
        var excerpt = await ExcerptAsync(owner, "Small operational experiments create useful firsthand learning.", clear: true);
        var request = new CreateDraftRequest("Synthetic metric fixture", ContentFormat.LinkedIn, "", "", "", [excerpt.Id], []);
        var approved = await ApproveAsync(owner, await owner.PostAsync<DraftDto>(E + "/drafts", request));
        var unreviewed = await owner.PostAsync<DraftDto>(E + "/drafts", request with { Title = "Not yet accepted" });
        var exportRequest = new ExportRequest(approved.Version, approved.CurrentVersionId, approved.Approval!.Id);
        var key = Guid.NewGuid();
        await owner.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", exportRequest, key);
        await owner.PostAsync<ExportDto>($"{E}/drafts/{approved.Id}/export", exportRequest, key);
        await owner.PostAsync<JsonElement>(E + "/active-time", new ActiveTimeRequest(approved.Id, 15));
        await owner.PostAsync<JsonElement>(E + "/active-time", new ActiveTimeRequest(approved.Id, 45));
        await owner.PostAsync<JsonElement>(E + "/active-time", new ActiveTimeRequest(unreviewed.Id, 30));
        await using (var db = f.Db())
        {
            // Known synthetic timing, not an invented customer observation.
            var insight = await db.Insights.SingleAsync(x => x.Id == excerpt.InsightId);
            insight.CreatedAt = approved.Approval.ApprovedAt.AddHours(-4);
            await db.SaveChangesAsync();
        }
        var metrics = await owner.GetAsync<MetricsDto>(E + "/metrics");
        Assert.Equal(1, metrics.Captures); Assert.Equal(2, metrics.Drafts); Assert.Equal(1, metrics.Approved);
        Assert.Equal(1, metrics.Exports); Assert.Equal(0, metrics.Handoffs); Assert.Equal(0, metrics.ChangesRequested);
        Assert.Equal(45m, metrics.MedianActiveMinutes); Assert.Equal(4m, metrics.MedianElapsedHours);
        Assert.Equal(50m, metrics.AcceptancePercent); Assert.Equal(50m, metrics.EvidenceCoveragePercent);
        await using (var db = f.Db())
        {
            Assert.Equal(decimal.Round((decimal)await db.DraftVersions.CountAsync() / 2, 2), metrics.VersionsPerDraft);
            Assert.Equal(3, await db.ActiveTimes.CountAsync());
            Assert.Empty(await db.PilotMetrics.ToArrayAsync());
        }
        await f.RestartAsync();
        using var restored = await f.LoginAsync(DemoIds.Owner);
        Assert.Equal(metrics, await restored.GetAsync<MetricsDto>(E + "/metrics"));
    }

    [Fact]
    public async Task Operations_role_boundaries_private_job_filtering_queue_counts_and_newest_hundred_are_server_enforced()
    {
        await using var f = await FixtureAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        using var anonymous = f.Anonymous();
        var excerpt = await ExcerptAsync(owner, "Synthetic operational learning is useful.", clear: true);
        var request = new CreateDraftRequest("Public queue title", ContentFormat.LinkedIn, "", "", "", [excerpt.Id], []);
        var approved = await ApproveAsync(owner, await owner.PostAsync<DraftDto>(E + "/drafts", request));
        var review = await owner.PostAsync<DraftDto>(E + "/drafts", request with { Title = "Awaiting review" });
        await owner.PostAsync<DraftDto>($"{E}/drafts/{review.Id}/submit", new DraftCommandRequest(review.Version, review.CurrentVersionId, ""));
        var privateDraft = await owner.PostAsync<DraftDto>(E + "/drafts", request with { Title = Canary, Format = ContentFormat.InternalMemo });
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/active-time",
            new ActiveTimeRequest(privateDraft.Id, 1)), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/active-time",
            new ActiveTimeRequest(Guid.NewGuid(), 1)), HttpStatusCode.NotFound);
        foreach (var minutes in new[] { 0, 1441 })
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/active-time",
                new ActiveTimeRequest(approved.Id, minutes)), HttpStatusCode.BadRequest);
        await approver.PostAsync<JsonElement>(E + "/active-time", new ActiveTimeRequest(approved.Id, 5));
        foreach (var path in new[] { "/queue", "/metrics", "/scorecard" })
        {
            await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.Unauthorized);
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.NotFound);
            await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.NotFound);
        }
        var privateResourceId = Guid.NewGuid();
        await using (var db = f.Db())
        {
            db.BackgroundJobs.Add(new BackgroundJob
            {
                Id = Guid.NewGuid(),
                WorkspaceId = DemoIds.Workspace,
                ExecutiveId = DemoIds.Executive,
                ActorId = DemoIds.Owner,
                ResourceId = privateResourceId,
                ResourceVersion = 1,
                Kind = "capture.transcription",
                Provider = "deterministic",
                Status = "failed",
                ErrorCode = "syntheticPrivateFailure",
                InputPayload = Canary,
                CreatedAt = DateTimeOffset.UtcNow
            });
            for (var i = 0; i < 105; i++)
                db.BackgroundJobs.Add(new BackgroundJob
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = DemoIds.Workspace,
                    ExecutiveId = DemoIds.Executive,
                    ActorId = DemoIds.Editor,
                    ResourceId = Guid.NewGuid(),
                    ResourceVersion = 1,
                    Kind = FeedIngestionJobHandler.JobKind,
                    Provider = "fixture-feed",
                    Status = i == 0 ? "needsReconciliation" : "failed",
                    ErrorCode = "syntheticFailure",
                    CreatedAt = DateTimeOffset.UtcNow.AddMinutes(i)
                });
            await db.SaveChangesAsync();
        }
        var editorQueue = await editor.GetAsync<EditorialQueueDto>(E + "/queue");
        Assert.Equal(1, editorQueue.Approved); Assert.Equal(1, editorQueue.AwaitingReview);
        Assert.Equal(105, editorQueue.FailedJobs); Assert.Equal(100, editorQueue.Items.Count);
        Assert.Equal(editorQueue.Items.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id), editorQueue.Items);
        var serialized = JsonSerializer.Serialize(editorQueue, ApiClient.Json);
        Assert.DoesNotContain(Canary, serialized); Assert.DoesNotContain(privateResourceId.ToString(), serialized);
        Assert.Equal(0, (await approver.GetAsync<EditorialQueueDto>(E + "/queue")).FailedJobs);
        Assert.Equal(106, (await owner.GetAsync<EditorialQueueDto>(E + "/queue")).FailedJobs);
        Assert.DoesNotContain((await editor.GetAsync<JobDto[]>(E + "/jobs")), x => x.Kind == "capture.transcription");
    }

    [Fact]
    public async Task Scorecard_is_blank_until_manual_values_targets_are_not_observations_and_concurrent_writes_are_stale_safe()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var approver = await f.LoginAsync(DemoIds.Approver);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var scorecard = await editor.GetAsync<PilotMetricDto[]>(E + "/scorecard");
        Assert.Equal(5, scorecard.Length);
        Assert.All(scorecard, m => { Assert.Null(m.Target); Assert.Null(m.Observed); Assert.Equal("notObserved", m.ObservationSource); });
        var request = new UpdatePilotMetricRequest(1, 45, null, "Synthetic target only; no customer result has been observed.");
        var effort = await editor.PutAsync<PilotMetricDto>(E + "/scorecard/effort", request);
        Assert.Equal(45m, effort.Target); Assert.Null(effort.Observed);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, E + "/scorecard/effort", request),
            HttpStatusCode.Conflict, "staleVersion");
        var writes = await Task.WhenAll(
            editor.SendAsync(HttpMethod.Put, E + "/scorecard/effort", new UpdatePilotMetricRequest(effort.Version, 40, 0, "Synthetic measured zero.")),
            approver.SendAsync(HttpMethod.Put, E + "/scorecard/effort", new UpdatePilotMetricRequest(effort.Version, 35, 10, "Synthetic manually entered observation.")));
        Assert.Single(writes, x => x.IsSuccessStatusCode);
        Assert.Single(writes, x => x.StatusCode == HttpStatusCode.Conflict);
        foreach (var response in writes) response.Dispose();
        var observed = (await editor.GetAsync<PilotMetricDto[]>(E + "/scorecard")).Single(x => x.Key == "effort");
        Assert.NotNull(observed.Observed); Assert.Equal("manualSyntheticLocal", observed.ObservationSource);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, E + "/scorecard/acceptance",
            new UpdatePilotMetricRequest(1, 101, null, "")), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Put, E + "/scorecard/unknown", request), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Put, E + "/scorecard/effort", request), HttpStatusCode.NotFound);
        await f.RestartAsync();
        using var restored = await f.LoginAsync(DemoIds.Editor);
        Assert.Equal(observed, (await restored.GetAsync<PilotMetricDto[]>(E + "/scorecard")).Single(x => x.Key == "effort"));
        await using var db = f.Db();
        Assert.Single(await db.PilotMetrics.ToArrayAsync());
        Assert.DoesNotContain(await db.AuditEvents.Where(x => x.Action == "operations.scorecard.updated").ToArrayAsync(),
            a => a.Action.Contains("45", StringComparison.Ordinal) || a.Action.Contains("Synthetic", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Separate_finite_worker_schedules_and_ingests_without_speech_audio_or_generation_and_hosted_fixture_fails_closed()
    {
        await using var f = await FixtureAsync();
        using var editor = await f.LoginAsync(DemoIds.Editor);
        await EnableAsync(editor, await editor.PostAsync<SourceDto>(E + "/sources", SourceRequest()));
        var health = await WorkerAsync(f, "--health");
        Assert.True(health.Exit == 0, health.Output);
        Assert.Contains("speech=notConfigured", health.Output); Assert.Contains("generation=notConfigured", health.Output);
        var once = await WorkerAsync(f, "--once");
        Assert.True(once.Exit == 0, once.Output); Assert.Contains("1 job(s)", once.Output);
        Assert.Equal(3, (await editor.GetAsync<SignalDto[]>(E + "/signals")).Length);
        once = await WorkerAsync(f, "--once");
        Assert.True(once.Exit == 0, once.Output); Assert.Contains("0 job(s)", once.Output);
        Assert.Equal(2, (await WorkerAsync(f, "--health", hosted: true)).Exit);
        Assert.False(IntelligenceRuntime.Select("deterministic", [], local: false).Configured);
    }

    [Fact]
    public async Task Migration_is_repeatable_preserves_legacy_duplicates_and_enforces_composite_scope_and_unique_canonical_keys()
    {
        await using var f = await FixtureAsync();
        await using var db = f.Db();
        var members = await db.Memberships.CountAsync();
        var migrator = db.GetService<IMigrator>();
        const string previous = "20261201103042_InvitationAuthorityFloor";
        await migrator.MigrateAsync(previous);
        var id = Guid.NewGuid(); var duplicateId = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        const string url = "https://legacy.example.test/article?utm_source=old";
        foreach (var signalId in new[] { id, duplicateId })
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [Signals] ([Id],[WorkspaceId],[ExecutiveId],[Title],[Summary],[SourceUrl],[Publisher],
                    [PublishedAt],[SupportingPassage],[Topic],[Version],[CreatedAt])
                VALUES ({signalId},{DemoIds.Workspace},{DemoIds.Executive},N'Legacy',N'Legacy text',{url},N'Legacy publisher',
                    {now},N'Legacy text',N'Operations',1,{now});
                """);
        var script = migrator.GenerateScript(previous, null, MigrationsSqlGenerationOptions.Idempotent);
        await db.Database.OpenConnectionAsync();
        for (var pass = 0; pass < 2; pass++)
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
                await db.Database.ExecuteSqlRawAsync(batch);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(members, await db.Memberships.CountAsync()); Assert.Equal(2, await db.Signals.CountAsync());
        Assert.All(await db.Signals.ToArrayAsync(), s => Assert.Equal(url, s.OriginalUrl));
        using var editor = await f.LoginAsync(DemoIds.Editor);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/signals",
            new CreateSignalRequest("Canonical duplicate", "", "https://legacy.example.test/article", "Legacy publisher", null, "Passage", "Operations")),
            HttpStatusCode.Conflict, "duplicateSignal");
        var signal = await editor.PostAsync<SignalDto>(E + "/signals",
            new CreateSignalRequest("Unknown date", "", "https://legacy.example.test/new", "Legacy publisher", null, "Passage", "Operations"));
        Assert.Null(signal.PublishedAt);
        var hash = SignalUrls.Hash("https://legacy.example.test/new");
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Signals] SET [CanonicalUrlHash]={hash} WHERE [Id]={id}"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [ActiveTimes] ([Id],[WorkspaceId],[ExecutiveId],[DraftId],[ActorId],[Minutes],[CreatedAt],[Version]) VALUES ({Guid.NewGuid()},{DemoIds.Workspace},{DemoIds.Executive},{Guid.NewGuid()},{DemoIds.Outsider},1,{now},1)"));
        // A rollback must not manufacture a date for the unknown publication.
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("20261201105051_IntelligenceAndOperations", await db.Database.GetAppliedMigrationsAsync());
    }

    private static Task<SqlApiFixture> FixtureAsync() => SqlApiFixture.CreateAsync(configureCapture: o =>
        o.Configuration["Intelligence:SourceMode"] = "deterministic");
    private static CreateSourceRequest SourceRequest() =>
        new("Synthetic industry", IntelligenceRuntime.FixtureUrl, 4, ["Operations"], 15);
    private static UpdateSourceRequest Update(SourceDto s, bool enabled) =>
        new(s.Version, s.Name, s.Quality, s.Topics, s.FrequencyMinutes, enabled);
    private static Task<SourceDto> EnableAsync(ApiClient client, SourceDto s) =>
        client.PutAsync<SourceDto>($"{E}/sources/{s.Id}", Update(s, true));
    private static Task<JobDto> RunAsync(ApiClient client, SourceDto source) =>
        client.PostAsync<JobDto>($"{E}/sources/{source.Id}/run", new VersionRequest(source.Version), Guid.NewGuid());
    private static Task<FeedResult> FeedAsync(CancellationToken ct) =>
        new FixtureFeedReader().ReadAsync(new Uri(IntelligenceRuntime.FixtureUrl), "Synthetic industry", ct);

    private static WebApplicationFactory<Program> Workers(SqlApiFixture f, ICuratedFeedReader reader) =>
        f.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICuratedFeedReader>(); services.AddSingleton(reader);
        }));

    private static async Task<bool> ProcessAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<JobProcessor>().ProcessOneAsync();
    }

    private static async Task<int> ScheduleAsync(SqlApiFixture f)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FeedScheduler>().ScheduleDueAsync();
    }

    private static async Task<ExcerptDto> ExcerptAsync(ApiClient client, string text, bool clear, string scope = E)
    {
        var insight = await client.PostAsync<InsightDto>(scope + "/insights",
            new CreateInsightRequest(text, "Synthetic executive", "Synthetic fixture", "Synthetic interview", DateTimeOffset.UtcNow, "Operations"));
        var excerpt = await client.PostAsync<ExcerptDto>(scope + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, 0, text.Length, "Synthetic public context"));
        return clear ? await client.PostAsync<ExcerptDto>($"{scope}/excerpts/{excerpt.Id}/clear",
            new ClearanceRequest(excerpt.Version, "Explicit synthetic excerpt clearance")) : excerpt;
    }

    private static async Task<DraftDto> ApproveAsync(ApiClient owner, DraftDto draft)
    {
        foreach (var claimId in draft.Claims.Where(x => x.Required).Select(x => x.Id).ToArray())
        {
            var claim = draft.Claims.Single(c => c.Id == claimId);
            draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported,
                    claim.EvidenceIds, "The selected exact synthetic passage supports this claim."));
        }
        draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, ""));
        return await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/approve",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Exact synthetic version approved"));
    }

    private static async Task<(int Exit, string Output)> WorkerAsync(SqlApiFixture f, string command, bool hosted = false)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = CaptureTestOptions.ProjectRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(typeof(WorkerAssemblyMarker).Assembly.Location); start.ArgumentList.Add(command);
        start.Environment["DOTNET_ENVIRONMENT"] = "Development";
        start.Environment["ConnectionStrings__Editorial"] = f.ConnectionString;
        start.Environment["Capture__InterviewProvider"] = "none"; start.Environment["Capture__SpeechProvider"] = "none";
        start.Environment["Capture__AudioStore"] = "none"; start.Environment["Capture__WorkQueue"] = "sql";
        start.Environment["Generation__Provider"] = "none"; start.Environment["Intelligence__SourceMode"] = "deterministic";
        if (hosted) start.Environment["CONTAINER_APP_NAME"] = "synthetic-hosted-test";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
        catch { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); throw; }
        return (process.ExitCode, await stdout + await stderr);
    }

    private sealed class TestFeed(Func<int, CancellationToken, Task<FeedResult>> execute) : ICuratedFeedReader
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken cancellationToken)
        {
            Assert.Equal(IntelligenceRuntime.FixtureUrl, source.AbsoluteUri);
            return execute(Interlocked.Increment(ref calls), cancellationToken);
        }
    }
}
