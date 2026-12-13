using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erio.Application;
using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Erio.Worker;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Erio.Api.Tests;

public sealed class CaptureJobTests
{
    private const string E = SqlApiFixture.Scope;
    private const string W = "/api/workspaces/20000000-0000-0000-0000-000000000001";
    private const string Canary = "PRIVATE-CAPTURE-canary-not-public";

    [Fact]
    public async Task Interview_consent_guided_turns_pause_restart_review_correct_accept_once_private()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/interviews", new CreateInterviewRequest(false)),
            HttpStatusCode.BadRequest, "validationFailed");
        var i = await owner.PostAsync<InterviewDto>(E + "/interviews", new CreateInterviewRequest(true));
        Assert.Equal("active", i.Status);
        Assert.Equal(0, i.CurrentQuestionIndex);
        Assert.Equal(5, i.Questions.Count);
        Assert.Empty(i.Turns);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/interviews/{i.Id}/turns",
            new InterviewTurnRequest(i.Version, 1, Canary)), HttpStatusCode.Conflict, "staleQuestion");
        i = await owner.PostAsync<InterviewDto>($"{E}/interviews/{i.Id}/turns", new InterviewTurnRequest(i.Version, 0, Canary));
        Assert.Equal(1, i.CurrentQuestionIndex);
        Assert.Equal(6, i.Questions.Count);
        Assert.Single(i.Turns);
        i = await owner.PostAsync<InterviewDto>($"{E}/interviews/{i.Id}/state", new InterviewStateRequest(i.Version, "pause"));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/interviews/{i.Id}/turns",
            new InterviewTurnRequest(i.Version, 1, "Must resume")), HttpStatusCode.Conflict, "invalidTransition");
        await f.RestartAsync();
        using var resumedOwner = await f.LoginAsync(DemoIds.Owner);
        i = Assert.Single(await resumedOwner.GetAsync<InterviewDto[]>(E + "/interviews"));
        Assert.Equal("paused", i.Status);
        Assert.Contains(Canary, i.Transcript);
        i = await resumedOwner.PostAsync<InterviewDto>($"{E}/interviews/{i.Id}/state", new InterviewStateRequest(i.Version, "resume"));
        i = await resumedOwner.PostAsync<InterviewDto>($"{E}/interviews/{i.Id}/turns", new InterviewTurnRequest(i.Version, 1, "A firsthand synthetic example."));
        i = await resumedOwner.PostAsync<InterviewDto>($"{E}/interviews/{i.Id}/state", new InterviewStateRequest(i.Version, "complete"));
        Assert.Equal("completed", i.Status);
        Assert.False(string.IsNullOrWhiteSpace(i.SuggestedInsight));
        Assert.Empty(await resumedOwner.GetAsync<InsightDto[]>(E + "/insights"));
        const string corrected = "The corrected and explicitly reviewed synthetic text.";
        var accept = new AcceptInterviewRequest(i.Version, corrected, "Operations", "Private intake");
        var insight = await resumedOwner.PostAsync<InsightDto>($"{E}/interviews/{i.Id}/accept", accept);
        Assert.Equal(corrected, insight.Text);
        Assert.Equal("private", insight.Status);
        Assert.Equal("Avery Morgan", insight.Speaker);
        await ApiClient.ProblemAsync(await resumedOwner.SendAsync(HttpMethod.Post, $"{E}/interviews/{i.Id}/accept", accept),
            HttpStatusCode.Conflict, "staleVersion");
        var accepted = Assert.Single(await resumedOwner.GetAsync<InterviewDto[]>(E + "/interviews"));
        await ApiClient.ProblemAsync(await resumedOwner.SendAsync(HttpMethod.Post, $"{E}/interviews/{i.Id}/accept",
            accept with { ExpectedVersion = accepted.Version }), HttpStatusCode.Conflict, "invalidTransition");
        Assert.Empty(await resumedOwner.GetAsync<ExcerptDto[]>(E + "/excerpts"));
        await resumedOwner.PostAsync<JsonElement>($"{E}/insights/{insight.Id}/delete", new VersionRequest(insight.Version));
        Assert.Empty(await resumedOwner.GetAsync<InterviewDto[]>(E + "/interviews"));
        await using var db = f.Db();
        var erased = await db.Interviews.SingleAsync();
        Assert.Equal("", erased.Transcript);
        Assert.Equal("[]", erased.TurnsJson);
        Assert.Null(erased.SuggestionJson);
    }

    [Fact]
    public async Task Capture_owner_only_private_reference_is_not_capture_permission_and_foreign_scope_is_hidden()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var anonymous = f.Anonymous();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        var recording = await UploadAsync(owner, GenericWave());
        var job = await EnqueueAsync(owner, recording);
        var privateGrant = (await owner.GetAsync<PrivateAccessDto[]>(E + "/private-access")).Single(x => x.AccountId == DemoIds.Editor);
        await owner.PutAsync<PrivateAccessDto>(E + "/private-access", new SetPrivateAccessRequest(DemoIds.Editor, true, privateGrant.Version));
        foreach (var path in new[] { "/interviews", "/recordings" })
        {
            await ApiClient.ProblemAsync(await anonymous.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.Unauthorized);
            await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.Forbidden);
            await ApiClient.ProblemAsync(await admin.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.NotFound);
            await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, E + path), HttpStatusCode.NotFound);
        }
        Assert.Empty(await editor.GetAsync<JobDto[]>(E + "/jobs"));
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, $"{E}/jobs/{job.Id}"), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await outsider.SendAsync(HttpMethod.Get, $"{E}/jobs/{job.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, $"{E}/recordings/{recording.Id}/transcribe",
            new VersionRequest(recording.Version), Guid.NewGuid()), HttpStatusCode.Forbidden);
        var wrongExecutive = E.Replace(DemoIds.Executive.ToString(), DemoIds.OtherExecutive.ToString(), StringComparison.Ordinal);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, wrongExecutive + "/recordings"), HttpStatusCode.NotFound);
        var foreign = E.Replace(DemoIds.Workspace.ToString(), DemoIds.OtherWorkspace.ToString(), StringComparison.Ordinal)
            .Replace(DemoIds.Executive.ToString(), DemoIds.ForeignExecutive.ToString(), StringComparison.Ordinal);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, foreign + "/jobs/" + job.Id), HttpStatusCode.NotFound);
        Assert.DoesNotContain("inputPayload", JsonSerializer.Serialize(await owner.GetAsync<JobDto[]>(E + "/jobs"), ApiClient.Json));
    }

    [Fact]
    public async Task Upload_checks_private_scope_and_CSRF_before_reading_any_multipart_body()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var anonymous = f.Anonymous();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        using var outsider = await f.LoginAsync(DemoIds.Outsider);
        foreach (var (client, csrf, status) in new[]
        {
            (anonymous, (string?)null, HttpStatusCode.Unauthorized),
            (owner, "invalid", HttpStatusCode.Forbidden),
            (owner, (string?)null, HttpStatusCode.Forbidden),
            (editor, editor.Csrf, HttpStatusCode.Forbidden),
            (outsider, outsider.Csrf, HttpStatusCode.NotFound)
        })
        {
            f.Capture.BodyProbe.Reset();
            await ApiClient.ProblemAsync(await SendUploadAsync(client, GenericWave(), csrf: csrf, useClientCsrf: false), status);
            Assert.Equal(0, f.Capture.BodyProbe.Reads);
        }
        f.Capture.BodyProbe.Reset();
        await UploadAsync(owner, GenericWave());
        Assert.True(f.Capture.BodyProbe.Reads > 0);
    }

    [Fact]
    public async Task Upload_validates_actual_headers_MIME_consent_size_and_only_upload_exceeds_global_limit()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        await ApiClient.ProblemAsync(await SendUploadAsync(owner, GenericWave(), consent: "false"), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await SendUploadAsync(owner, new byte[11]), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await SendUploadAsync(owner, GenericWave(), "audio/ogg"), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await SendUploadAsync(owner, GenericWave(), "application/octet-stream"), HttpStatusCode.BadRequest);
        await using (var db = f.Db()) Assert.Equal(0, await db.Recordings.CountAsync());
        foreach (var (type, bytes) in AudioSamples())
        {
            var recording = await UploadAsync(owner, bytes, type, "../../private-name.audio");
            Assert.Equal(type, recording.ContentType);
            Assert.Equal(bytes.Length, recording.Size);
            Assert.Equal("private-name.audio", recording.FileName);
            Assert.Equal("uploaded", recording.Status);
            Assert.True(File.Exists(AudioPath(f, recording.Id)));
        }
        var tooLarge = new byte[AudioValidation.MaximumBytes + 1];
        GenericWave().CopyTo(tooLarge, 0);
        await ApiClient.ProblemAsync(await SendUploadAsync(owner, tooLarge), HttpStatusCode.BadRequest);
        var hugeAnswer = new string('a', 280000);
        using var response = await owner.SendAsync(HttpMethod.Post, E + "/interviews", new { consentToProcessing = true, extra = hugeAnswer });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await using (var db = f.Db()) Assert.Equal(6, await db.Recordings.CountAsync());
    }

    [Fact]
    public async Task Exact_synthetic_hash_is_labelled_generic_browser_audio_requires_manual_transcript_and_acceptance_once()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var editor = await f.LoginAsync(DemoIds.Editor);
        var fixture = await UploadAsync(owner, SyntheticAudioFixture.CreateWave());
        var generic = await UploadAsync(owner, GenericWave());
        var key = Guid.NewGuid();
        var request = new VersionRequest(fixture.Version);
        var a = owner.PostAsync<JobDto>($"{E}/recordings/{fixture.Id}/transcribe", request, key);
        var b = owner.PostAsync<JobDto>($"{E}/recordings/{fixture.Id}/transcribe", request, key);
        var jobs = await Task.WhenAll(a, b);
        Assert.Equal(jobs[0].Id, jobs[1].Id);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/recordings/{fixture.Id}/transcribe",
            new VersionRequest(fixture.Version + 1), key), HttpStatusCode.Conflict, "idempotencyConflict");
        var genericJob = await EnqueueAsync(owner, generic);
        Assert.Equal("queued", genericJob.Status);
        Assert.Null(generic.Transcript);
        Assert.True(await ProcessOneAsync(f));
        Assert.True(await ProcessOneAsync(f));
        Assert.False(await ProcessOneAsync(f));
        var recordings = await owner.GetAsync<RecordingDto[]>(E + "/recordings");
        fixture = recordings.Single(x => x.Id == fixture.Id);
        generic = recordings.Single(x => x.Id == generic.Id);
        Assert.Equal("readyForCorrection", fixture.Status);
        Assert.Equal(SyntheticAudioFixture.Transcript, fixture.Transcript);
        Assert.Equal("deterministic-fixture", fixture.Provider);
        Assert.Equal("manualTranscriptRequired", generic.Status);
        Assert.Null(generic.Transcript);
        Assert.Empty(await owner.GetAsync<InsightDto[]>(E + "/insights"));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/recordings/{fixture.Id}/accept",
            new AcceptRecordingRequest(fixture.Version, "Operations", "", DateTimeOffset.UtcNow)),
            HttpStatusCode.Conflict, "transcriptReviewRequired");
        var corrected = await owner.PutAsync<RecordingDto>($"{E}/recordings/{generic.Id}/transcript",
            new CorrectTranscriptRequest(generic.Version, Canary));
        var accept = new AcceptRecordingRequest(corrected.Version, "Operations", "Reviewed manually", DateTimeOffset.UtcNow);
        var insight = await owner.PostAsync<InsightDto>($"{E}/recordings/{generic.Id}/accept", accept);
        Assert.Equal(Canary, insight.Text);
        Assert.Equal("private", insight.Status);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/recordings/{generic.Id}/accept", accept),
            HttpStatusCode.Conflict, "staleVersion");
        Assert.Empty(await editor.GetAsync<PublicExcerptDto[]>(E + "/excerpts/eligible"));
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(await owner.GetAsync<JobDto[]>(E + "/jobs"), ApiClient.Json));
        await using var db = f.Db();
        Assert.Equal(2, await db.BackgroundJobs.CountAsync());
        Assert.All(await db.BackgroundJobs.ToArrayAsync(), j => { Assert.Equal("succeeded", j.Status); Assert.Null(j.InputPayload); });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_SQL_workers_and_duplicate_notifications_produce_exactly_one_result(bool snapshotReads)
    {
        var speech = new TestSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        if (snapshotReads)
        {
            await using var setupDb = f.Db();
            await setupDb.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON");
        }
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var recording = await UploadAsync(owner, GenericWave());
        var job = await EnqueueAsync(owner, recording);
        var notification = new WorkNotification(job.Id, DemoIds.Workspace, DemoIds.Executive, Guid.NewGuid().ToString("N"));
        var wrong = notification with { WorkspaceId = DemoIds.OtherWorkspace };
        Assert.False(await ProcessOneAsync(f, wrong));
        var results = await Task.WhenAll(ProcessOneAsync(f, notification), ProcessOneAsync(f, notification));
        Assert.Single(results, x => x);
        Assert.False(await ProcessOneAsync(f, notification));
        Assert.Equal(1, speech.Calls);
        var finished = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("succeeded", finished.Status);
        Assert.Equal(1, finished.Attempts);
        await using var db = f.Db();
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.Action == "job.succeeded.reviewRequired" && x.ResourceId == job.Id));
    }

    [Fact]
    public async Task Expired_predispatch_lease_is_reclaimed_with_new_epoch_and_old_worker_cannot_complete()
    {
        var speech = new TestSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        JobLease first;
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            first = (await scope.ServiceProvider.GetRequiredService<JobLedger>().ClaimAsync([TranscriptionJobHandler.JobKind]))!;
        await using (var db = f.Db())
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [BackgroundJobs] SET [LeaseExpiresAt]=DATEADD(second,-1,SYSUTCDATETIME()) WHERE [Id]={job.Id}");
        await f.RestartAsync();
        using var restored = await f.LoginAsync(DemoIds.Owner);
        JobLease second;
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            second = (await scope.ServiceProvider.GetRequiredService<JobLedger>().ClaimAsync([TranscriptionJobHandler.JobKind]))!;
        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(first.Epoch + 1, second.Epoch);
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<JobLedger>().RenewAsync(first, default));
            await scope.ServiceProvider.GetRequiredService<JobProcessor>().ProcessLeaseAsync(first);
        }
        Assert.Equal(0, speech.Calls);
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<JobProcessor>().ProcessLeaseAsync(second);
        Assert.Equal(1, speech.Calls);
        var finished = await restored.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("succeeded", finished.Status);
        Assert.Equal(2, finished.Attempts);
    }

    [Fact]
    public async Task Persisted_jobs_survive_API_restart_and_a_separate_Worker_process_health_and_once_batch()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        await f.RestartAsync();
        var health = await WorkerAsync(f, "--health");
        Assert.True(health.Exit == 0, health.Output);
        var once = await WorkerAsync(f, "--once");
        Assert.True(once.Exit == 0, once.Output);
        Assert.Contains("1 job(s)", once.Output);
        using var restored = await f.LoginAsync(DemoIds.Owner);
        Assert.Equal("succeeded", (await restored.GetAsync<JobDto>($"{E}/jobs/{job.Id}")).Status);
        Assert.Equal("manualTranscriptRequired", Assert.Single(await restored.GetAsync<RecordingDto[]>(E + "/recordings")).Status);
        Assert.DoesNotContain(typeof(WorkerAssemblyMarker).Assembly.GetReferencedAssemblies(), a => a.Name == "Erio.Api");
        Assert.True((await WorkerAsync(f, "--health", hostedMarker: true)).Exit != 0);
    }

    [Fact]
    public async Task Recoverable_retry_is_idempotent_stale_safe_and_cannot_repeat_a_completed_result()
    {
        var speech = new TestSpeech((attempt, _, _, _) => attempt == 1
            ? throw new ProviderFailureException("syntheticBusy", retryable: true)
            : Task.FromResult(new TranscriptionResult("manualTranscriptRequired", null, "fake-local-ci", null)));
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        Assert.True(await ProcessOneAsync(f));
        job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("failed", job.Status);
        Assert.Equal(1, job.Attempts);
        Assert.NotNull(job.NextAttemptAt);
        var request = new VersionRequest(job.Version);
        var key = Guid.NewGuid();
        var retry = await owner.PostAsync<JobDto>($"{E}/jobs/{job.Id}/retry", request, key);
        var replay = await owner.PostAsync<JobDto>($"{E}/jobs/{job.Id}/retry", request, key);
        Assert.Equal(retry, replay);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry",
            request with { ExpectedVersion = request.ExpectedVersion + 1 }, key), HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry", request, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        Assert.True(await ProcessOneAsync(f));
        Assert.False(await ProcessOneAsync(f));
        job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("succeeded", job.Status);
        Assert.Equal(2, job.Attempts);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry",
            new VersionRequest(job.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "jobNotRetryable");
        Assert.Equal(2, speech.Calls);
        await using var db = f.Db();
        Assert.Equal(2, await db.JobCommandReceipts.CountAsync());
    }

    [Fact]
    public async Task Automatic_retries_use_persisted_DB_schedule_and_stop_after_three_attempts()
    {
        var speech = new TestSpeech((_, _, _, _) => throw new ProviderFailureException("syntheticBusy", retryable: true));
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            Assert.True(await ProcessOneAsync(f));
            job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
            Assert.Equal("failed", job.Status);
            Assert.Equal(attempt, job.Attempts);
            Assert.False(await ProcessOneAsync(f));
            if (attempt < 3)
            {
                Assert.NotNull(job.NextAttemptAt);
                await using var db = f.Db();
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [BackgroundJobs] SET [NextAttemptAt]=DATEADD(second,-1,SYSUTCDATETIME()) WHERE [Id]={job.Id}");
            }
        }
        Assert.Null(job.NextAttemptAt);
        Assert.Equal(3, speech.Calls);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry",
            new VersionRequest(job.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "jobNotRetryable");
    }

    [Fact]
    public async Task Uncertain_external_outcome_requires_reconciliation_and_is_never_blindly_resent()
    {
        var speech = new TestSpeech((_, _, _, _) => throw new ProviderFailureException("syntheticUnknownOutcome", true, true));
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var recording = await UploadAsync(owner, GenericWave());
        var job = await EnqueueAsync(owner, recording);
        Assert.True(await ProcessOneAsync(f));
        job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("needsReconciliation", job.Status);
        Assert.Null(job.NextAttemptAt);
        Assert.False(await ProcessOneAsync(f));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry",
            new VersionRequest(job.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "reconciliationRequired");
        recording = Assert.Single(await owner.GetAsync<RecordingDto[]>(E + "/recordings"));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/recordings/{recording.Id}/transcribe",
            new VersionRequest(recording.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "jobAlreadyActive");
        Assert.Equal(1, speech.Calls);
    }

    [Fact]
    public async Task Deactivated_actor_is_reauthorized_before_provider_dispatch()
    {
        var speech = new TestSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        await DeactivateOwnerAsync(admin);
        Assert.True(await ProcessOneAsync(f));
        Assert.Equal(0, speech.Calls);
        await using var db = f.Db();
        Assert.Equal("invalidated", (await db.BackgroundJobs.SingleAsync(x => x.Id == job.Id)).Status);
        Assert.Null((await db.Recordings.SingleAsync()).Transcript);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, $"{E}/jobs/{job.Id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Permission_is_rechecked_after_provider_await_and_no_private_result_commits_after_revocation()
    {
        var speech = new BlockingSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        using var admin = await f.LoginAsync(DemoIds.Admin);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        var processing = ProcessOneAsync(f);
        try
        {
            await speech.Started.WaitAsync(TimeSpan.FromSeconds(15));
            // This API command acquiring the same workspace guard completes
            // while Speech is blocked: provider work is OUTSIDE its transaction.
            await DeactivateOwnerAsync(admin).WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally { speech.Release(); await processing.WaitAsync(TimeSpan.FromSeconds(30)); }
        await using var db = f.Db();
        Assert.Equal("invalidated", (await db.BackgroundJobs.SingleAsync(x => x.Id == job.Id)).Status);
        Assert.Null((await db.Recordings.SingleAsync()).Transcript);
        Assert.Empty(await db.Insights.ToArrayAsync());
    }

    [Fact]
    public async Task Delete_while_provider_blocked_purges_audio_transcript_job_payload_and_prevents_late_commit()
    {
        var speech = new BlockingSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var recording = await UploadAsync(owner, GenericWave());
        var job = await EnqueueAsync(owner, recording);
        var processing = ProcessOneAsync(f);
        try
        {
            await speech.Started.WaitAsync(TimeSpan.FromSeconds(15));
            recording = Assert.Single(await owner.GetAsync<RecordingDto[]>(E + "/recordings"));
            Assert.Equal("processing", recording.Status);
            await owner.PostAsync<JsonElement>($"{E}/recordings/{recording.Id}/delete", new VersionRequest(recording.Version))
                .WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(File.Exists(AudioPath(f, recording.Id)));
            Assert.Empty(await owner.GetAsync<RecordingDto[]>(E + "/recordings"));
            Assert.Empty(await owner.GetAsync<JobDto[]>(E + "/jobs"));
            await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, $"{E}/jobs/{job.Id}"), HttpStatusCode.NotFound);
        }
        finally { speech.Release(); await processing.WaitAsync(TimeSpan.FromSeconds(30)); }
        await f.RestartAsync();
        await using var db = f.Db();
        var erased = await db.Recordings.SingleAsync();
        Assert.Equal("deleted", erased.Status);
        Assert.Null(erased.Transcript);
        Assert.False(erased.AudioPurgePending);
        var cancelled = await db.BackgroundJobs.SingleAsync();
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Null(cancelled.InputPayload);
        Assert.Null(cancelled.LeaseToken);
        Assert.NotNull(cancelled.PurgedAt);
        Assert.Empty(await db.Insights.ToArrayAsync());
    }

    [Fact]
    public async Task Lease_expiry_after_dispatch_is_unknown_outcome_and_old_result_is_not_committed()
    {
        var speech = new BlockingSpeech();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        var processing = ProcessOneAsync(f);
        try
        {
            await speech.Started.WaitAsync(TimeSpan.FromSeconds(15));
            await using var db = f.Db();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [BackgroundJobs] SET [LeaseExpiresAt]=DATEADD(second,-1,SYSUTCDATETIME()) WHERE [Id]={job.Id}");
            Assert.False(await ProcessOneAsync(f)); // Recovery sweep, not resend.
        }
        finally { speech.Release(); await processing.WaitAsync(TimeSpan.FromSeconds(30)); }
        job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("needsReconciliation", job.Status);
        Assert.Equal("leaseExpiredAfterDispatch", job.ErrorCode);
        Assert.Equal(1, speech.Calls);
        Assert.Null(Assert.Single(await owner.GetAsync<RecordingDto[]>(E + "/recordings")).Transcript);
    }

    [Fact]
    public async Task Corrected_recording_acceptance_and_insight_deletion_purge_related_capture_across_restart()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var recording = await UploadAsync(owner, GenericWave());
        var job = await EnqueueAsync(owner, recording);
        Assert.True(await ProcessOneAsync(f));
        recording = Assert.Single(await owner.GetAsync<RecordingDto[]>(E + "/recordings"));
        recording = await owner.PutAsync<RecordingDto>($"{E}/recordings/{recording.Id}/transcript",
            new CorrectTranscriptRequest(recording.Version, Canary));
        var insight = await owner.PostAsync<InsightDto>($"{E}/recordings/{recording.Id}/accept",
            new AcceptRecordingRequest(recording.Version, "Operations", "Manual correction", DateTimeOffset.UtcNow));
        await owner.PostAsync<JsonElement>($"{E}/insights/{insight.Id}/delete", new VersionRequest(insight.Version));
        Assert.False(File.Exists(AudioPath(f, recording.Id)));
        await f.RestartAsync();
        using var restored = await f.LoginAsync(DemoIds.Owner);
        Assert.Empty(await restored.GetAsync<RecordingDto[]>(E + "/recordings"));
        Assert.Empty(await restored.GetAsync<InsightDto[]>(E + "/insights"));
        await ApiClient.ProblemAsync(await restored.SendAsync(HttpMethod.Get, $"{E}/jobs/{job.Id}"), HttpStatusCode.NotFound);
        await using var db = f.Db();
        Assert.Null((await db.Recordings.SingleAsync()).Transcript);
        Assert.Equal("", (await db.Insights.SingleAsync()).Text);
        Assert.Null((await db.BackgroundJobs.SingleAsync()).InputPayload);
    }

    [Fact]
    public async Task Concurrent_transcript_edits_are_versioned_and_accept_uses_server_stored_corrected_text()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var recording = await UploadAsync(owner, GenericWave());
        var first = owner.SendAsync(HttpMethod.Put, $"{E}/recordings/{recording.Id}/transcript",
            new CorrectTranscriptRequest(recording.Version, "First reviewed correction"));
        var second = owner.SendAsync(HttpMethod.Put, $"{E}/recordings/{recording.Id}/transcript",
            new CorrectTranscriptRequest(recording.Version, "Second reviewed correction"));
        var responses = await Task.WhenAll(first, second);
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        await ApiClient.ProblemAsync(responses.Single(r => !r.IsSuccessStatusCode), HttpStatusCode.Conflict, "staleVersion");
        var corrected = await ApiClient.ReadAsync<RecordingDto>(responses.Single(r => r.IsSuccessStatusCode));
        var insight = await owner.PostAsync<InsightDto>($"{E}/recordings/{recording.Id}/accept",
            new AcceptRecordingRequest(corrected.Version, "", "", DateTimeOffset.UtcNow));
        Assert.Equal(corrected.Transcript, insight.Text);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Put, $"{E}/recordings/{recording.Id}/transcript",
            new CorrectTranscriptRequest(corrected.Version, "Late client substitution")), HttpStatusCode.Conflict, "staleVersion");
    }

    [Fact]
    public async Task Interview_provider_is_outside_guard_and_pause_during_followup_rejects_stale_turn()
    {
        var assistant = new BlockingInterview();
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Interview = assistant);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var interview = await owner.PostAsync<InterviewDto>(E + "/interviews", new CreateInterviewRequest(true));
        var answering = owner.SendAsync(HttpMethod.Post, $"{E}/interviews/{interview.Id}/turns",
            new InterviewTurnRequest(interview.Version, 0, Canary));
        try
        {
            await assistant.Started.WaitAsync(TimeSpan.FromSeconds(15));
            interview = await owner.PostAsync<InterviewDto>($"{E}/interviews/{interview.Id}/state",
                new InterviewStateRequest(interview.Version, "pause")).WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally { assistant.Release(); }
        await ApiClient.ProblemAsync(await answering, HttpStatusCode.Conflict, "staleVersion");
        interview = Assert.Single(await owner.GetAsync<InterviewDto[]>(E + "/interviews"));
        Assert.Equal("paused", interview.Status);
        Assert.Empty(interview.Turns);
        Assert.Equal("", interview.Transcript);
    }

    [Fact]
    public async Task Unconfigured_selected_providers_are_explicit_503_not_fallback_and_session_is_accurate()
    {
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o =>
        {
            o.Configuration["Capture:InterviewProvider"] = "azureFoundry";
            o.Configuration["Capture:SpeechProvider"] = "azureSpeech";
        });
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var session = await owner.GetAsync<SessionDto>("/api/session");
        Assert.Contains(session.Providers, p => p.Name == "capture" && p.Mode == "azurefoundry" && p.Status == "notConfigured");
        Assert.Contains(session.Providers, p => p.Name == "speech" && p.Mode == "azurespeech" && p.Status == "notConfigured");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/interviews", new CreateInterviewRequest(true)),
            HttpStatusCode.ServiceUnavailable, "interviewNotConfigured");
        var recording = await UploadAsync(owner, GenericWave());
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/recordings/{recording.Id}/transcribe",
            new VersionRequest(recording.Version), Guid.NewGuid()), HttpStatusCode.ServiceUnavailable, "speechNotConfigured");
        await using var db = f.Db();
        Assert.Empty(await db.Interviews.ToArrayAsync());
        Assert.Empty(await db.BackgroundJobs.ToArrayAsync());
        var live = await owner.Http.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        var ready = await owner.Http.GetAsync("/health/readiness");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task Hosted_environment_refuses_synthetic_capture_and_health_does_not_create_schema()
    {
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.EnvironmentName = "Production");
        using var anonymous = f.Anonymous();
        // This fixture's Kestrel listener is HTTP. Production antiforgery rightly
        // requires HTTPS; inspect the SAME session status source without weakening
        // the production secure-cookie policy for a test-only HTTP request.
        var status = f.Factory.Services.GetRequiredService<CaptureRuntime>().Status();
        Assert.All(status.Where(p => p.Name is "capture" or "speech" or "audioStorage" or "workQueue"),
            p => Assert.Equal("notConfigured", p.Status));
        Assert.True((await WorkerAsync(f, "--health", production: true)).Exit != 0);
        await using var db = f.Db();
        Assert.Empty(await db.BackgroundJobs.ToArrayAsync());
    }

    [Fact]
    public async Task Invalid_structured_speech_output_is_visible_nonretryable_and_never_accepted()
    {
        var speech = new TestSpeech((_, _, _, _) =>
            Task.FromResult(new TranscriptionResult("madeUpStatus", Canary, "fake-local-ci", null)));
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        var job = await EnqueueAsync(owner, await UploadAsync(owner, GenericWave()));
        await ProcessOneAsync(f);
        job = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("failed", job.Status);
        Assert.Equal("invalidTranscriptionOutput", job.ErrorCode);
        Assert.Null(job.NextAttemptAt);
        Assert.Null(Assert.Single(await owner.GetAsync<RecordingDto[]>(E + "/recordings")).Transcript);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(job, ApiClient.Json));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/jobs/{job.Id}/retry",
            new VersionRequest(job.Version), Guid.NewGuid()), HttpStatusCode.Conflict, "jobNotRetryable");
        Assert.Empty(await owner.GetAsync<InsightDto[]>(E + "/insights"));
    }

    [Fact]
    public async Task Nondefault_browser_MIME_is_preserved_through_durable_dispatch_not_replaced_with_WAV()
    {
        var observed = new List<string>();
        var speech = new TestSpeech((_, _, type, _) =>
        {
            observed.Add(type);
            return Task.FromResult(new TranscriptionResult("manualTranscriptRequired", null, "fake-local-ci", null));
        });
        await using var f = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var owner = await f.LoginAsync(DemoIds.Owner);
        foreach (var (type, bytes) in AudioSamples().Where(x => x.Type != "audio/wav"))
        {
            var recording = await UploadAsync(owner, bytes, type);
            await EnqueueAsync(owner, recording);
            Assert.True(await ProcessOneAsync(f));
        }
        Assert.Equal(new[] { "audio/webm", "audio/ogg", "audio/mpeg", "audio/mp4", "audio/flac" }, observed);
    }

    [Fact]
    public async Task Readiness_and_worker_health_detect_missing_ledger_without_applying_migrations()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        await using (var db = f.Db())
            await db.GetService<IMigrator>().MigrateAsync("20261130231214_ScopedAccessGrants");
        using var anonymous = f.Anonymous();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.Http.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await anonymous.Http.GetAsync("/health/readiness")).StatusCode);
        Assert.Equal(3, (await WorkerAsync(f, "--health")).Exit);
        await using (var db = f.Db())
        {
            Assert.DoesNotContain("20261201095109_CaptureAndDurableJobs", await db.Database.GetAppliedMigrationsAsync());
            await db.Database.MigrateAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await anonymous.Http.GetAsync("/health/readiness")).StatusCode);
    }

    [Fact]
    public async Task Additive_deployment_script_is_repeatable_on_real_SQL_and_preserves_existing_Access_rows()
    {
        await using var f = await SqlApiFixture.CreateAsync();
        await using var db = f.Db();
        var beforeMembers = await db.Memberships.AsNoTracking().OrderBy(x => x.WorkspaceId).ThenBy(x => x.AccountId).ToArrayAsync();
        var beforeGrants = await db.ExecutiveGrants.AsNoTracking().OrderBy(x => x.WorkspaceId).ThenBy(x => x.AccountId).ThenBy(x => x.ExecutiveId).ToArrayAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261130231214_ScopedAccessGrants");
        var pendingId = Guid.NewGuid();
        var acceptedId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var expiry = now.AddDays(1);
        var pendingHash = new string('a', 64);
        var acceptedHash = new string('b', 64);
        // Old-schema rows intentionally omit the newly introduced floor fields.
        // This exercises a real upgrade, not merely an empty fresh database.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Invitations] ([Id],[WorkspaceId],[Email],[NormalizedEmail],[TokenHash],
              [Admin],[Executive],[Editor],[Approver],[Status],[CreatedAt],[ExpiresAt],[Version])
            VALUES ({pendingId},{DemoIds.Workspace},N'legacy-pending@example.invalid',N'LEGACY-PENDING@EXAMPLE.INVALID',
              {pendingHash},1,0,0,0,N'pending',{now},{expiry},1);
            INSERT INTO [Invitations] ([Id],[WorkspaceId],[Email],[NormalizedEmail],[TokenHash],
              [Admin],[Executive],[Editor],[Approver],[Status],[CreatedAt],[ExpiresAt],
              [AcceptedByAccountId],[AcceptedAt],[Version])
            VALUES ({acceptedId},{DemoIds.Workspace},N'legacy-accepted@example.invalid',N'LEGACY-ACCEPTED@EXAMPLE.INVALID',
              {acceptedHash},1,0,0,0,N'accepted',{now},{expiry},{DemoIds.Owner},{now},1);
            """);
        var script = migrator.GenerateScript("20261130231214_ScopedAccessGrants", null,
            MigrationsSqlGenerationOptions.Idempotent);
        await db.Database.OpenConnectionAsync();
        for (var pass = 0; pass < 2; pass++)
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
                await db.Database.ExecuteSqlRawAsync(batch);
        await db.Database.MigrateAsync();
        Assert.Equal(JsonSerializer.Serialize(beforeMembers),
            JsonSerializer.Serialize(await db.Memberships.AsNoTracking().OrderBy(x => x.WorkspaceId).ThenBy(x => x.AccountId).ToArrayAsync()));
        Assert.Equal(JsonSerializer.Serialize(beforeGrants),
            JsonSerializer.Serialize(await db.ExecutiveGrants.AsNoTracking().OrderBy(x => x.WorkspaceId).ThenBy(x => x.AccountId).ThenBy(x => x.ExecutiveId).ToArrayAsync()));
        Assert.Empty(await db.BackgroundJobs.ToArrayAsync());
        Assert.Empty(await db.Recordings.ToArrayAsync());
        Assert.Equal(db.Database.GetMigrations().Count(), (await db.Database.GetAppliedMigrationsAsync()).Count());
        var revoked = await db.Invitations.SingleAsync(x => x.Id == pendingId);
        Assert.Equal("revoked", revoked.Status);
        Assert.Equal(2, revoked.Version);
        Assert.Equal(0, revoked.IssuedWorkspaceVersion);
        var accepted = await db.Invitations.SingleAsync(x => x.Id == acceptedId);
        Assert.Equal("accepted", accepted.Status);
        Assert.Equal(1, accepted.Version);
        var securityAudit = Assert.Single(await db.AuditEvents.Where(x => x.ResourceId == pendingId &&
            x.Action == "invitation.revoked.securityUpgrade").ToArrayAsync());
        Assert.Equal(Guid.Empty, securityAudit.ActorId);
        Assert.DoesNotContain("example.invalid", JsonSerializer.Serialize(securityAudit));
        var invalidFloor = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Memberships] SET [InvitationFloor]=-1 WHERE [WorkspaceId]={DemoIds.Workspace} AND [AccountId]={DemoIds.Owner}"));
        Assert.Equal(547, invalidFloor.Number);
        var invalidIssue = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE [Invitations] SET [IssuedWorkspaceVersion]=-1 WHERE [Id]={pendingId}"));
        Assert.Equal(547, invalidIssue.Number);
    }

    private static async Task DeactivateOwnerAsync(ApiClient admin)
    {
        var member = (await admin.GetAsync<MemberDto[]>(W + "/members")).Single(m => m.Account.Id == DemoIds.Owner);
        await admin.PutAsync<MemberDto>(W + "/members/" + DemoIds.Owner,
            new UpdateMemberRequest(member.Version, [], []) { ScopedGrants = [], Active = false });
    }

    private static async Task<(int Exit, string Output)> WorkerAsync(SqlApiFixture f, string command, bool hostedMarker = false, bool production = false)
    {
        var assembly = typeof(WorkerAssemblyMarker).Assembly.Location;
        Assert.True(File.Exists(Path.ChangeExtension(assembly, ".runtimeconfig.json")), "Worker runtime configuration must be built/copied with its project reference.");
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = CaptureTestOptions.ProjectRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add(command);
        start.Environment["DOTNET_ENVIRONMENT"] = production ? "Production" : "Development";
        start.Environment["ConnectionStrings__Editorial"] = f.ConnectionString;
        start.Environment["Capture__InterviewProvider"] = "deterministic";
        start.Environment["Capture__SpeechProvider"] = "deterministic";
        start.Environment["Capture__AudioStore"] = "local";
        start.Environment["Capture__Audio__LocalRoot"] = f.Capture.AudioRoot;
        start.Environment["Capture__WorkQueue"] = "sql";
        if (hostedMarker) start.Environment["CONTAINER_APP_NAME"] = "synthetic-hosted-test";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
        catch { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); throw; }
        return (process.ExitCode, await stdout + await stderr);
    }

    private static async Task<JobDto> EnqueueAsync(ApiClient owner, RecordingDto recording, Guid? key = null) =>
        await owner.PostAsync<JobDto>($"{E}/recordings/{recording.Id}/transcribe", new VersionRequest(recording.Version), key ?? Guid.NewGuid());

    private static async Task<bool> ProcessOneAsync(SqlApiFixture f, WorkNotification? notification = null)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<JobProcessor>().ProcessOneAsync(notification);
    }

    private static async Task<RecordingDto> UploadAsync(ApiClient client, byte[] bytes, string type = "audio/wav", string fileName = "recording.wav") =>
        await ApiClient.ReadAsync<RecordingDto>(await SendUploadAsync(client, bytes, type, fileName));

    private static Task<HttpResponseMessage> SendUploadAsync(ApiClient client, byte[] bytes, string type = "audio/wav",
        string fileName = "recording.wav", string consent = "true", string? csrf = null, bool useClientCsrf = true)
    {
        var multipart = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        multipart.Add(file, "file", fileName);
        multipart.Add(new StringContent(consent), "consentToProcessing");
        var request = new HttpRequestMessage(HttpMethod.Post, E + "/recordings") { Content = multipart };
        var token = useClientCsrf ? client.Csrf : csrf;
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        return client.Http.SendAsync(request);
    }

    private static string AudioPath(SqlApiFixture f, Guid id) =>
        Path.Combine(f.Capture.AudioRoot, DemoIds.Workspace.ToString("N"), DemoIds.Executive.ToString("N"), id.ToString("N"));

    private static byte[] GenericWave()
    {
        var bytes = SyntheticAudioFixture.CreateWave();
        bytes[^1] ^= 0x7f; // NOT the known fixture, despite identical container.
        return bytes;
    }

    private static IEnumerable<(string Type, byte[] Bytes)> AudioSamples()
    {
        yield return ("audio/wav", GenericWave());
        var webm = new byte[300000];
        new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }.CopyTo(webm, 0);
        yield return ("audio/webm", webm);
        var ogg = new byte[40]; "OggS"u8.CopyTo(ogg);
        yield return ("audio/ogg", ogg);
        var mp3 = new byte[40]; "ID3"u8.CopyTo(mp3);
        yield return ("audio/mpeg", mp3);
        var mp4 = new byte[40]; BinaryPrimitives.WriteInt32BigEndian(mp4, 24); "ftyp"u8.CopyTo(mp4.AsSpan(4));
        yield return ("audio/mp4", mp4);
        var flac = new byte[40]; "fLaC"u8.CopyTo(flac);
        yield return ("audio/flac", flac);
    }
}

public sealed class CaptureTestOptions
{
    public string AudioRoot { get; } = Path.Combine(ProjectRoot, ".local", "capture-tests", Guid.NewGuid().ToString("N"));
    public string EnvironmentName { get; set; } = "Development";
    public Dictionary<string, string?> Configuration { get; } = [];
    public ISpeechTranscriber? Speech { get; set; }
    public IInterviewAssistant? Interview { get; set; }
    public IChiefPlanner? ChiefPlanner { get; set; }
    public ICuratedFeedReader? FeedReader { get; set; }
    public ISelectedWebsiteReader? SelectedWebsiteReader { get; set; }
    public HttpMessageHandler? GoogleHandler { get; set; }
    public CaptureBodyProbe BodyProbe { get; } = new();
    public static string ProjectRoot
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "Erio.slnx"))) return directory.FullName;
            throw new InvalidOperationException("Synthetic test workspace root not found.");
        }
    }
}

public sealed class CaptureBodyProbe
{
    private long reads;
    public long Reads => Interlocked.Read(ref reads);
    public void Read(int count) => Interlocked.Add(ref reads, count);
    public void Reset() => Interlocked.Exchange(ref reads, 0);
}

internal sealed class CaptureBodyProbeFilter(CaptureBodyProbe probe) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (http, continuation) =>
        {
            if (http.Request.Method == "POST" &&
                (http.Request.Path.Value!.EndsWith("/recordings", StringComparison.Ordinal) ||
                 http.Request.Path.StartsWithSegments("/api/chief") &&
                 (http.Request.Path.Value!.EndsWith("/dictation", StringComparison.Ordinal) ||
                  http.Request.Path.Value!.EndsWith("/sources", StringComparison.Ordinal))))
                http.Request.Body = new ProbedReadStream(http.Request.Body, probe);
            await continuation(http);
        });
        next(app);
    };
}

internal sealed class ProbedReadStream(Stream inner, CaptureBodyProbe probe) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) { var n = inner.Read(buffer, offset, count); probe.Read(n); return n; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    { var n = await inner.ReadAsync(buffer, cancellationToken); probe.Read(n); return n; }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal sealed class TestSpeech(
    Func<int, Stream, string, CancellationToken, Task<TranscriptionResult>>? callback = null) : ISpeechTranscriber
{
    private int calls;
    public int Calls => Volatile.Read(ref calls);
    public Task<TranscriptionResult> TranscribeAsync(Stream audio, string contentType, string locale, CancellationToken cancellationToken)
    {
        var n = Interlocked.Increment(ref calls);
        return callback?.Invoke(n, audio, contentType, cancellationToken) ??
            Task.FromResult(new TranscriptionResult("manualTranscriptRequired", null, "fake-local-ci", null));
    }
}

internal sealed class BlockingSpeech : ISpeechTranscriber
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int calls;
    public int Calls => Volatile.Read(ref calls);
    public Task Started => started.Task;
    public void Release() => released.TrySetResult();
    public async Task<TranscriptionResult> TranscribeAsync(Stream audio, string contentType, string locale, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        started.TrySetResult();
        await released.Task.WaitAsync(cancellationToken);
        return new("readyForCorrection", "PRIVATE-CAPTURE-canary-not-public", "fake-local-ci", null);
    }
}

internal sealed class BlockingInterview : IInterviewAssistant
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Started => started.Task;
    public void Release() => released.TrySetResult();
    public async Task<string> FollowUpAsync(string question, string answer, CancellationToken cancellationToken)
    {
        started.TrySetResult();
        await released.Task.WaitAsync(cancellationToken);
        return "What is a useful firsthand example?";
    }
    public Task<ProfileSuggestion> ExtractAsync(string correctedTranscript, CancellationToken cancellationToken) =>
        Task.FromResult(new ProfileSuggestion("", "", "", "", [correctedTranscript]));
}
