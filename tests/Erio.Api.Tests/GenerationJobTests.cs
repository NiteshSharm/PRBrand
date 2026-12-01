using System.Net;
using Erio.Application;
using Erio.Application.Generation;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Erio.Api.Tests;

public sealed class GenerationJobTests
{
    private const string E = SqlApiFixture.Scope;
    private const string PrivateCanary = "PRIVATE_SYNTHETIC_GENERATION_PARENT";
    private const string Quote = "I learned to begin with small measurable experiments.";

    [Fact]
    public async Task Durable_generation_replays_one_job_and_commits_only_selected_public_context()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        var (insight, excerpt, signal) = await Evidence(owner);
        var request = Request(excerpt.Id, signal.Id);
        var key = Guid.NewGuid();
        var job = await owner.PostAsync<JobDto>(E + "/generation-jobs", request, key);
        Assert.Equal(job.Id, (await owner.PostAsync<JobDto>(E + "/generation-jobs", request, key)).Id);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, E + "/generation-jobs",
            request with { Title = "Changed parameters" }, key), HttpStatusCode.Conflict, "idempotencyConflict");
        var generator = new InspectingGenerator();
        Assert.True(await Process(fixture, generator));
        Assert.False(await Process(fixture, generator));
        Assert.Equal(1, generator.Calls);
        Assert.NotNull(generator.PublicInput);
        Assert.DoesNotContain(PrivateCanary, string.Join(" ", generator.PublicInput.Evidence.Select(e => e.Text)), StringComparison.Ordinal);
        var done = await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}");
        Assert.Equal("succeeded", done.Status);
        var draft = await owner.GetAsync<DraftDto>($"{E}/drafts/{job.ResourceId}");
        Assert.Equal(draft.CurrentVersionId, done.ResultVersionId);
        Assert.Contains(Quote, draft.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateCanary, draft.Text!, StringComparison.Ordinal);
        Assert.Null(draft.Approval);
        Assert.All(draft.Claims, claim => Assert.Equal(EvidenceCheck.Unreviewed, claim.Check));
        Assert.NotEqual(insight.Id, draft.Evidence[0].Id);
        await using var db = fixture.Db();
        Assert.Single(await db.Drafts.ToArrayAsync());
        Assert.Null((await db.BackgroundJobs.SingleAsync()).InputPayload);
    }

    [Fact]
    public async Task Revocation_is_not_blocked_by_provider_work_and_stale_generated_output_cannot_commit()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        var (_, excerpt, signal) = await Evidence(owner);
        var job = await owner.PostAsync<JobDto>(E + "/generation-jobs", Request(excerpt.Id, signal.Id), Guid.NewGuid());
        var generator = new InspectingGenerator(block: true);
        var processing = Process(fixture, generator);
        await generator.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{excerpt.Id}/revoke",
                new ClearanceRequest(excerpt.Version, "Revoked while the model is outside SQL."));
        }
        finally { generator.Release.TrySetResult(); }
        Assert.True(await processing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("invalidated", (await owner.GetAsync<JobDto>($"{E}/jobs/{job.Id}")).Status);
        await using var db = fixture.Db();
        Assert.Empty(await db.Drafts.ToArrayAsync());
    }

    [Fact]
    public async Task Internal_memos_require_private_access_and_never_use_public_export_or_history()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var (insight, _, _) = await Evidence(owner);
        var request = new CreateInternalDraftRequest("Private podcast memo", "Internal only", "Direct", "Prepare privately",
            [insight.Id], [], []);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, E + "/internal/generation-jobs", request, Guid.NewGuid()),
            HttpStatusCode.Forbidden);
        var job = await owner.PostAsync<JobDto>(E + "/internal/generation-jobs", request, Guid.NewGuid());
        await Process(fixture, new InspectingGenerator());
        var draft = await owner.GetAsync<DraftDto>($"{E}/drafts/{job.ResourceId}");
        Assert.Contains(PrivateCanary, draft.Text, StringComparison.Ordinal);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, $"{E}/drafts/{draft.Id}"), HttpStatusCode.NotFound);
        Assert.DoesNotContain(await editor.GetAsync<DraftDto[]>(E + "/drafts"), d => d.Id == draft.Id);
        draft = await Approve(owner, draft);
        var export = new ExportRequest(draft.Version, draft.CurrentVersionId, draft.Approval!.Id);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post,
            $"{E}/drafts/{draft.Id}/export", export, Guid.NewGuid()), HttpStatusCode.Conflict, "internalExportBlocked");
        var internalExport = await owner.PostAsync<ExportDto>($"{E}/internal/drafts/{draft.Id}/export", export, Guid.NewGuid());
        Assert.Equal(draft.Text, internalExport.Text);
        Assert.StartsWith("internal-", internalExport.FileName, StringComparison.Ordinal);
        await owner.PostAsync<object>($"{E}/insights/{insight.Id}/delete", new VersionRequest(insight.Version));
        await using var db = fixture.Db();
        Assert.All(await db.DraftVersions.Where(v => v.DraftId == draft.Id).ToArrayAsync(), v =>
        {
            Assert.Empty(v.Text); Assert.Equal("[]", v.ClaimsJson); Assert.Equal("[]", v.EvidenceJson);
        });
        Assert.Single(await db.Approvals.ToArrayAsync());
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post,
            $"{E}/internal/drafts/{draft.Id}/export", export, Guid.NewGuid()), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Paraphrase_review_requires_exact_support_and_revision_jobs_invalidate_existing_signoff()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        var (_, excerpt, signal) = await Evidence(owner);
        var job = await owner.PostAsync<JobDto>(E + "/generation-jobs", Request(excerpt.Id, signal.Id), Guid.NewGuid());
        await Process(fixture, new InspectingGenerator(paraphrase: true));
        var draft = await owner.GetAsync<DraftDto>($"{E}/drafts/{job.ResourceId}");
        var claim = Assert.Single(draft.Claims);
        var source = draft.Evidence.Single(e => e.Id == excerpt.Id);
        var unsupported = new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id,
            EvidenceCheck.Supported, [source.Id], "A human must identify the actual support passage.");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post,
            $"{E}/drafts/{draft.Id}/claims/check", unsupported), HttpStatusCode.Conflict, "unsupportedClaim");
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post,
            $"{E}/drafts/{draft.Id}/claims/check", unsupported with
            {
                Supports = [new(source.Id, source.Revision, 0, 5, "false")]
            }), HttpStatusCode.Conflict, "invalidSupportPassage");
        draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check", unsupported with
        {
            Supports = [new(source.Id, source.Revision, 0, source.Text.Length, source.Text)]
        });
        Assert.Equal(DemoIds.Owner, Assert.Single(draft.Claims).ReviewedBy);
        draft = await Approve(owner, draft);
        var previous = draft;
        var revision = new ReviseDraftRequest(draft.Version, draft.CurrentVersionId, "Shorten this.");
        var revisionKey = Guid.NewGuid();
        var revisionJob = await owner.PostAsync<JobDto>($"{E}/drafts/{draft.Id}/revision-jobs", revision, revisionKey);
        Assert.Equal(revisionJob.Id, (await owner.PostAsync<JobDto>(
            $"{E}/drafts/{draft.Id}/revision-jobs", revision, revisionKey)).Id);
        draft = await owner.GetAsync<DraftDto>($"{E}/drafts/{draft.Id}");
        Assert.Null(draft.Approval);
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Post, $"{E}/drafts/{draft.Id}/approve",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Cannot approve before revision finishes.")),
            HttpStatusCode.Conflict, "generationPending");
        await Process(fixture, new InspectingGenerator());
        draft = await owner.GetAsync<DraftDto>($"{E}/drafts/{draft.Id}");
        Assert.NotEqual(previous.CurrentVersionId, draft.CurrentVersionId);
        Assert.All(draft.Claims, c => Assert.Equal(EvidenceCheck.Unreviewed, c.Check));
    }

    private static CreateDraftRequest Request(Guid excerpt, Guid signal) =>
        new("Synthetic generated post", ContentFormat.LinkedIn, "Operations leaders", "Thoughtful",
            "An original view on operational learning", [excerpt], [signal]);

    private static async Task<(InsightDto Insight, ExcerptDto Excerpt, SignalDto Signal)> Evidence(ApiClient owner)
    {
        var text = PrivateCanary + "\n" + Quote;
        var insight = await owner.PostAsync<InsightDto>(E + "/insights",
            new CreateInsightRequest(text, "Synthetic executive", "Private context", "Synthetic interview",
                DateTimeOffset.UtcNow, "Operations"));
        var excerpt = await owner.PostAsync<ExcerptDto>(E + "/excerpts",
            new CreateExcerptRequest(insight.Id, insight.Version, text.IndexOf(Quote, StringComparison.Ordinal), Quote.Length, ""));
        excerpt = await owner.PostAsync<ExcerptDto>($"{E}/excerpts/{excerpt.Id}/clear",
            new ClearanceRequest(excerpt.Version, "Explicitly reviewed exact synthetic quote."));
        var signal = await owner.PostAsync<SignalDto>(E + "/signals",
            new CreateSignalRequest("Synthetic operational study", "", "https://example.com/operations/" + Guid.NewGuid().ToString("N"),
                "Synthetic research", DateTimeOffset.UtcNow, "A synthetic study describes operational experiments.", "Operations"));
        return (insight, excerpt, signal);
    }

    private static async Task<DraftDto> Approve(ApiClient owner, DraftDto draft)
    {
        foreach (var claim in draft.Claims.Where(c => c.Check != EvidenceCheck.Supported).ToArray())
            draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/claims/check",
                new ResolveClaimRequest(draft.Version, draft.CurrentVersionId, claim.Id, EvidenceCheck.Supported,
                    claim.EvidenceIds, "Reviewed exact source support and attribution."));
        draft = await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/submit",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Ready for review."));
        return await owner.PostAsync<DraftDto>($"{E}/drafts/{draft.Id}/approve",
            new DraftCommandRequest(draft.Version, draft.CurrentVersionId, "Exact version reviewed."));
    }

    private static async Task<bool> Process(SqlApiFixture fixture, IEditorialGenerator generator)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EditorialDbContext>();
        var handler = new GenerationJobHandler(
            scope.ServiceProvider.GetRequiredService<EditorialService>(), generator,
            scope.ServiceProvider.GetRequiredService<GenerationRuntime>());
        var registry = new JobHandlerRegistry([handler]);
        var ledger = new JobLedger(db, registry);
        var processor = new JobProcessor(db, scope.ServiceProvider.GetRequiredService<WorkspaceGate>(), ledger, registry,
            fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>());
        return await processor.ProcessOneAsync();
    }

    private sealed class InspectingGenerator(bool block = false, bool paraphrase = false) : IEditorialGenerator
    {
        private readonly DeterministicEditorialGenerator implementation = new();
        public int Calls { get; private set; }
        public PublicDraftInput? PublicInput { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<GeneratedDraft> GeneratePublicAsync(PublicDraftInput input, CancellationToken ct)
        {
            Calls++; PublicInput = input; Started.TrySetResult();
            if (block) await Release.Task.WaitAsync(ct);
            return paraphrase
                ? new([new("Small trials help me learn.", ClaimKind.ExecutiveOpinion,
                    [input.Evidence.Single(e => e.Kind == "excerpt").Id])], "deterministic-test", "test-v1", "test-prompt-v1", 0, 0)
                : await implementation.GeneratePublicAsync(input, ct);
        }
        public Task<GeneratedDraft> GenerateInternalAsync(InternalDraftInput input, CancellationToken ct) =>
            implementation.GenerateInternalAsync(input, ct);
        public Task<GeneratedDraft> RevisePublicAsync(PublicRevisionInput input, CancellationToken ct) =>
            implementation.RevisePublicAsync(input, ct);
        public Task<GeneratedDraft> ReviseInternalAsync(InternalRevisionInput input, CancellationToken ct) =>
            implementation.ReviseInternalAsync(input, ct);
    }
}
