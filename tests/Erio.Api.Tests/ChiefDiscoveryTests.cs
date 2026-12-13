using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Erio.Application;
using Erio.Application.Intelligence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefDiscoveryTests
{
    [Fact]
    public async Task Starting_selected_team_queues_only_the_exact_approved_research()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        const string goal = "I want to find investors for a waste-to-energy and compressed biogas plant. Bring me a shortlist with sources and do not contact anyone.";
        var proposed = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest(goal, true), Guid.NewGuid());
        var plan = Assert.IsType<ChiefProposalDto>(proposed.Proposal);
        var candidate = Assert.Single(plan.Candidates);
        var query = Assert.IsType<string>(candidate.PublicSearchQuery);
        Assert.DoesNotContain("do not contact", query);
        var other = candidate with { Id = Guid.NewGuid(), Title = "Deferred research" };
        var revised = await founder.PutAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{proposed.Id}/proposal",
            new ChiefProposalCorrectionRequest(proposed.Version, plan.Revision,
                plan with { Candidates = [candidate, other] }));
        var path = $"/api/chief/conversations/{proposed.Id}/commit";
        var mapping = new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace, PublicSearchQuery: query);
        var request = new ChiefCommitRequest(revised.Version, revised.Proposal!.Revision, [mapping],
            AllowPartialSelection: true);
        var key = Guid.NewGuid();
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Projects = [mapping with { PublicSearchQuery = "A different query with private details" }] }, key),
            HttpStatusCode.BadRequest);

        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(path, request, key)).Projects);
        Assert.Equal(project.Id,
            Assert.Single((await founder.PostAsync<ChiefCommitDto>(path, request, key)).Projects).Id);
        var runs = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        var queued = Assert.Single(await founder.GetAsync<ChiefDiscoveryRunDto[]>(runs));
        Assert.Equal(query, queued.Query);
        Assert.Equal("queued", queued.Status);
        var queuedToday = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).DiscoveryRuns);
        Assert.Equal("queued", queuedToday.Status);
        Assert.Equal(0, queuedToday.OptionsFound);

        await using (var db = fixture.Db())
        {
            var worker = new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), new DeterministicDiscovery(), fixture.Clock);
            Assert.True(await worker.ProcessOneAsync(CancellationToken.None));
        }
        var done = Assert.Single((await founder.GetAsync<ChiefTodayDto>("/api/today")).DiscoveryRuns);
        Assert.Equal("completed", done.Status);
        Assert.Equal(1, done.OptionsFound);
    }

    [Fact]
    public async Task Committing_a_proposed_research_project_without_approval_does_not_dispatch()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var proposed = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("I want to find investors for a large compressed biogas project. Give me a sourced shortlist of suitable funding options before any further work.", true),
            Guid.NewGuid());
        var plan = Assert.IsType<ChiefProposalDto>(proposed.Proposal);
        var candidate = Assert.Single(plan.Candidates);
        Assert.NotNull(candidate.PublicSearchQuery);
        var project = Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{proposed.Id}/commit",
            new ChiefCommitRequest(proposed.Version, plan.Revision,
                [new ChiefProjectMappingDto(candidate.Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
        Assert.Empty(await founder.GetAsync<ChiefDiscoveryRunDto[]>(
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs"));
    }

    [Fact]
    public async Task Founder_selected_public_host_can_be_reviewed_with_network_guard()
    {
        var reader = new FakeSelectedWebsiteReader();
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
        {
            x.Configuration["Intelligence:SourceMode"] = "http";
            x.Configuration["Intelligence:CuratedHosts:0"] = "approved.example.test";
            x.SelectedWebsiteReader = reader;
        });
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            new ChiefProjectWebsiteRequest("https://localhost/private", true), Guid.NewGuid()),
            HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            new ChiefProjectWebsiteRequest("https://public.example.test/file#section", true), Guid.NewGuid()),
            HttpStatusCode.BadRequest);
        Assert.Equal(0, reader.Calls);
        var fetched = await founder.PostAsync<ChiefProjectWebsiteDto>(path,
            new ChiefProjectWebsiteRequest("https://public.example.test/mandate", true), Guid.NewGuid());
        Assert.Equal("pendingReview", fetched.Status);
        Assert.Equal(1, reader.Calls);
        var accepted = await founder.PostAsync<ChiefProjectWebsiteDto>($"{path}/{fetched.Id}/review",
            new ChiefProjectWebsiteReviewRequest(fetched.Version, true), Guid.NewGuid());
        Assert.Equal("accepted", accepted.Status);
    }

    [Fact]
    public async Task Discovery_requires_project_access_and_review_before_research()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        Assert.Empty(await founder.GetAsync<ChiefDiscoveryRunDto[]>(path));
        var request = new ChiefDiscoveryRequest(project.Version,
            "Find synthetic investors in clean energy infrastructure", 5, true);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{DemoIds.OtherWorkspace}/projects/{project.Id}/discovery-runs",
            request, Guid.NewGuid()), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { SearchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        var key = Guid.NewGuid();
        var queued = await founder.PostAsync<ChiefDiscoveryRunDto>(path, request, key);
        Assert.Equal(queued.Id, (await founder.PostAsync<ChiefDiscoveryRunDto>(path, request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Query = "Different search question for investors" }, key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        await using (var db = fixture.Db())
        {
            var worker = new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true),
                new DeterministicDiscovery(), fixture.Clock);
            Assert.True(await worker.ProcessOneAsync(CancellationToken.None));
        }
        var result = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("completed", result.Status);
        var candidate = Assert.Single(result.Candidates);
        Assert.True(candidate.FetchAvailable);
        Assert.Equal(IntelligenceRuntime.FixtureWebsiteUrl, candidate.Url);
        Assert.Empty(await founder.GetAsync<ChiefProjectWebsiteDto[]>(
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites"));
        var websites = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/websites";
        var fetched = await founder.PostAsync<ChiefProjectWebsiteDto>(websites,
            new ChiefProjectWebsiteRequest(candidate.Url, true), Guid.NewGuid());
        Assert.Equal("pendingReview", fetched.Status);
        var accepted = await founder.PostAsync<ChiefProjectWebsiteDto>($"{websites}/{fetched.Id}/review",
            new ChiefProjectWebsiteReviewRequest(fetched.Version, true), Guid.NewGuid());
        Assert.Equal("accepted", accepted.Status);
        using var deleted = await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{queued.Id}?expectedVersion={result.Version}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, $"{path}/{queued.Id}"),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path, request, key),
            HttpStatusCode.Conflict, "discoveryDeleted");
        await using var verificationDb = fixture.Db();
        Assert.False(await verificationDb.ChiefDiscoveryRuns.AnyAsync(x => x.Id == queued.Id));
    }

    [Fact]
    public async Task Funding_diligence_uses_the_consented_saved_option_and_preserves_cited_findings()
    {
        await using var fixture = await SqlApiFixture.CreateAsync();
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        using var editor = await fixture.LoginAsync(DemoIds.Editor);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        var readinessPath = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/funding-readiness";
        var provider = new FundingDiscovery();
        var pdf = new FundingChecklistPdf();
        async Task ProcessAsync()
        {
            await using var db = fixture.Db();
            Assert.True(await new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), provider, fixture.Clock, pdf)
                .ProcessOneAsync(CancellationToken.None));
        }
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Get, readinessPath), HttpStatusCode.NotFound);
        var initial = await founder.GetAsync<ChiefFundingReadinessDto>(readinessPath);
        Assert.Equal("publishedSummary", initial.Checklist.Status);
        Assert.Equal(18, initial.Checklist.Items.Length);
        Assert.All(initial.Checklist.Items, x => Assert.Equal("noEvidence", x.Status));

        var search = await founder.PostAsync<ChiefDiscoveryRunDto>(path, new ChiefDiscoveryRequest(
            project.Version, "Find clean energy project financing", 5, true), Guid.NewGuid());
        await ProcessAsync();
        var source = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{search.Id}");
        Assert.False(Assert.Single(source.Candidates).FetchAvailable);
        var selection = new ChiefFundingSelectionRequest(source.Id, source.Version, FundingDiscovery.Lender,
            "India, planning stage");
        var request = new ChiefDiscoveryRequest(project.Version, "Financing diligence", 1, true, selection);
        await ApiClient.ProblemAsync(await editor.SendAsync(HttpMethod.Post, path, request, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { SearchConsent = false }, Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Funding = selection with { Url = "https://other.example.test/forged.pdf" } }, Guid.NewGuid()),
            HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Funding = selection with { ExpectedSourceRunVersion = source.Version - 1 } }, Guid.NewGuid()),
            HttpStatusCode.Conflict, "staleVersion");
        var other = await CreateProjectAsync(founder);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{other.WorkspaceId}/projects/{other.Id}/discovery-runs",
            request with { ExpectedProjectVersion = other.Version }, Guid.NewGuid()), HttpStatusCode.NotFound);

        var key = Guid.NewGuid();
        var queued = await founder.PostAsync<ChiefDiscoveryRunDto>(path, request, key);
        Assert.Equal(queued.Id, (await founder.PostAsync<ChiefDiscoveryRunDto>(path, request, key)).Id);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post, path,
            request with { Funding = selection with { PublicProjectFacts = "Changed consented text" } }, key),
            HttpStatusCode.Conflict, "idempotencyConflict");
        await ProcessAsync();
        Assert.Equal(new FundingResearchInput("Synthetic lender", FundingDiscovery.Lender, "India, planning stage"),
            provider.Input);
        var completed = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("completed", completed.Status);
        var report = Assert.IsType<ChiefFundingDiligenceDto>(completed.Funding);
        Assert.Equal(FundingDiscovery.Lender, report.TargetUrl);
        Assert.Equal(new[] { "eligibility", "application", "documents", "equity", "debt" },
            report.Findings.Select(x => x.Section));
        Assert.Equal(FundingDiscovery.Lender + "#page=89", report.Findings[0].SourceUrl);
        Assert.Contains(report.Findings, x => x.Section == "equity" &&
            x.SourceUrl == "https://investor.example.test/strategy");
        var checklist = Assert.IsType<ChiefFundingChecklistDto>(report.Checklist);
        Assert.Equal("retrieved", checklist.Status);
        Assert.Equal(0, checklist.PassagesChecked);
        Assert.Equal(Enumerable.Range(1, 18), checklist.Items.Select(x => x.Number));
        Assert.All(checklist.Items, x => Assert.Equal("noEvidence", x.Status));
        Assert.Equal(2, report.InvestorRoutes?.Length);
        Assert.Equal(1, pdf.Calls);

        const string privateText = "The feedstock agreement was signed for the synthetic site.";
        var sourcePath = $"/api/chief/conversations/{project.SourceConversationId}/sources";
        using var upload = new HttpRequestMessage(HttpMethod.Post, sourcePath);
        upload.Headers.Add("X-CSRF-TOKEN", founder.Csrf);
        upload.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(privateText));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(content, "file", "feedstock.txt");
        upload.Content = form;
        var reference = await ApiClient.ReadAsync<ChiefSourceDto>(await founder.Http.SendAsync(upload));
        var selectionRequest = new ChiefProjectSourcePassageRequest(project.SourceConversationId,
            reference.Id, 0, privateText.Length, reference.Sha256);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"/api/workspaces/{other.WorkspaceId}/projects/{other.Id}/source-passages", selectionRequest, Guid.NewGuid()),
            HttpStatusCode.NotFound);
        var beforeSharing = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal(0, beforeSharing.Funding?.Checklist?.PassagesChecked);
        var passage = await founder.PostAsync<ChiefProjectSourcePassageDto>(
            $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/source-passages", selectionRequest, Guid.NewGuid());
        var afterSharing = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        var match = Assert.Single(afterSharing.Funding!.Checklist!.Items, x => x.Status == "possibleEvidence");
        Assert.Equal(3, match.Number);
        Assert.Equal(passage.Id, match.PassageId);
        Assert.Equal(privateText, match.EvidencePreview);
        var projectReadiness = await founder.GetAsync<ChiefFundingReadinessDto>(readinessPath);
        Assert.Equal(match, Assert.Single(projectReadiness.Checklist.Items, x => x.Status == "possibleEvidence"));
        await ApiClient.ReadAsync<object>(await founder.SendAsync(HttpMethod.Delete, $"{sourcePath}/{reference.Id}"));
        var afterRemoval = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.All(afterRemoval.Funding!.Checklist!.Items, x => Assert.Null(x.EvidencePreview));

        using var deleted = await founder.SendAsync(HttpMethod.Delete,
            $"{path}/{source.Id}?expectedVersion={source.Version}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var invalidated = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("invalidated", invalidated.Status);
        Assert.Null(invalidated.Funding);
        await using var verification = fixture.Db();
        var stored = await verification.ChiefDiscoveryRuns.SingleAsync(x => x.Id == queued.Id);
        Assert.Null(stored.FundingInputJson);
        Assert.Null(stored.FundingFindingsJson);
    }

    [Fact]
    public async Task Cancellation_fences_late_search_output()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        var queued = await founder.PostAsync<ChiefDiscoveryRunDto>(path,
            new ChiefDiscoveryRequest(project.Version, "Find clean energy investors", 5, true), Guid.NewGuid());
        var provider = new BlockingDiscovery();
        var work = Task.Run(async () =>
        {
            await using var db = fixture.Db();
            return await new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), provider, fixture.Clock)
                .ProcessOneAsync(CancellationToken.None);
        });
        await provider.Entered;
        var running = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("running", running.Status);
        var cancelled = await founder.PostAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}/cancel",
            new ChiefDiscoveryVersionRequest(running.Version), Guid.NewGuid());
        provider.Release();
        Assert.True(await work);
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Empty((await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}")).Candidates);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/retry", new ChiefDiscoveryVersionRequest(cancelled.Version)),
            HttpStatusCode.Conflict, "discoveryRetryUnavailable");
    }

    [Fact]
    public async Task Revocation_fences_late_search_output()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        var queued = await founder.PostAsync<ChiefDiscoveryRunDto>(path,
            new ChiefDiscoveryRequest(project.Version, "Find clean energy investors", 5, true), Guid.NewGuid());
        var provider = new BlockingDiscovery();
        var work = Task.Run(async () =>
        {
            await using var db = fixture.Db();
            return await new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), provider, fixture.Clock)
                .ProcessOneAsync(CancellationToken.None);
        });
        await provider.Entered;
        await using (var db = fixture.Db())
        {
            var grant = await db.ChiefProjectGrants.SingleAsync(x => x.WorkspaceId == project.WorkspaceId &&
                x.ProjectId == project.Id && x.AccountId == DemoIds.Admin);
            grant.Revoked = true;
            grant.Version++;
            await db.SaveChangesAsync();
        }
        provider.Release();
        Assert.True(await work);
        await using (var db = fixture.Db())
        {
            var stored = await db.ChiefDiscoveryRuns.SingleAsync(x => x.Id == queued.Id);
            Assert.Equal("invalidated", stored.Status);
            Assert.Equal("[]", stored.CandidatesJson);
        }
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Get, $"{path}/{queued.Id}"),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Failed_search_requires_explicit_versioned_retry()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: x =>
            x.Configuration["Intelligence:SourceMode"] = "deterministic");
        using var founder = await fixture.LoginAsync(DemoIds.Admin);
        var project = await CreateProjectAsync(founder);
        var path = $"/api/workspaces/{project.WorkspaceId}/projects/{project.Id}/discovery-runs";
        var queued = await founder.PostAsync<ChiefDiscoveryRunDto>(path,
            new ChiefDiscoveryRequest(project.Version, "Find clean energy investors", 5, true), Guid.NewGuid());
        var provider = new FailOnceDiscovery();
        async Task ProcessAsync()
        {
            await using var db = fixture.Db();
            Assert.True(await new ChiefDiscoveryService(db, new WorkspaceGate(db),
                IntelligenceRuntime.Select("deterministic", [], true), provider, fixture.Clock)
                .ProcessOneAsync(CancellationToken.None));
        }
        await ProcessAsync();
        var failed = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("failed", failed.Status);
        Assert.Empty(failed.Candidates);
        var retried = await founder.PostAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}/retry",
            new ChiefDiscoveryVersionRequest(failed.Version), Guid.NewGuid());
        Assert.Equal("queued", retried.Status);
        await ApiClient.ProblemAsync(await founder.SendAsync(HttpMethod.Post,
            $"{path}/{queued.Id}/retry", new ChiefDiscoveryVersionRequest(failed.Version)),
            HttpStatusCode.Conflict, "staleVersion");
        await ProcessAsync();
        var complete = await founder.GetAsync<ChiefDiscoveryRunDto>($"{path}/{queued.Id}");
        Assert.Equal("completed", complete.Status);
        Assert.Single(complete.Candidates);
        Assert.Equal(2, complete.Attempts);
    }

    private static async Task<ChiefProjectDto> CreateProjectAsync(ApiClient founder)
    {
        var started = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Find funding for a synthetic clean energy venture.", true), Guid.NewGuid());
        var proposed = await founder.PostAsync<ChiefConversationDto>(
            $"/api/chief/conversations/{started.Id}/turns",
            new ChiefTurnRequest(started.Version, "Synthetic venture"), Guid.NewGuid());
        return Assert.Single((await founder.PostAsync<ChiefCommitDto>(
            $"/api/chief/conversations/{started.Id}/commit",
            new ChiefCommitRequest(proposed.Version, proposed.Proposal!.Revision,
                [new ChiefProjectMappingDto(proposed.Proposal.Candidates[0].Id, DemoIds.Workspace)]),
            Guid.NewGuid())).Projects);
    }

    private sealed class DeterministicDiscovery : IPublicDiscovery
    {
        public Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
            CancellationToken cancellationToken) => Task.FromResult(new[]
        {
            new PublicDiscoveryCandidate(IntelligenceRuntime.FixtureWebsiteUrl, "Synthetic clean energy website")
        });
    }

    private sealed class BlockingDiscovery : IPublicDiscovery
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Entered => entered.Task;
        public void Release() => release.SetResult();
        public async Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
            CancellationToken cancellationToken)
        {
            entered.SetResult();
            await release.Task.WaitAsync(cancellationToken);
            return [new(IntelligenceRuntime.FixtureWebsiteUrl, "Late result")];
        }
    }

    private sealed class FundingDiscovery : IPublicDiscovery
    {
        public const string Lender = "https://www.ireda.in/IredaWebPortal/documents/loan-products/schemes/scheme-20.pdf";
        public FundingResearchInput? Input { get; private set; }

        public Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum, CancellationToken ct) =>
            Task.FromResult<PublicDiscoveryCandidate[]>([new(Lender, "Synthetic lender")]);

        public Task<FundingResearchFinding[]> AssessFundingAsync(FundingResearchInput input, CancellationToken ct)
        {
            Input = input;
            return Task.FromResult<FundingResearchFinding[]>(
            [
                new("eligibility", "Confirm the operating permit status.", Lender + "#page=89", "Program rules"),
                new("application", "Submit an enquiry through the program office.", "https://ireda.in/apply", "Program application"),
                new("documents", "Provide a full project report.", Lender, "Program rules"),
                new("equity", "Synthetic Investor invests in renewable projects.", "https://investor.example.test/strategy", "Investor strategy"),
                new("debt", "Synthetic Credit provides debt for renewable projects.", "https://credit.example.test/loans", "Credit terms"),
                new("application", "A different site claims to process applications.", "https://other.example.test/form", "Unverified application"),
                new("equity", "The primary lender is not an alternative.", Lender, "Program rules")
            ]);
        }
    }

    private sealed class FundingChecklistPdf : IPublicFundingPdfReader
    {
        public int Calls { get; private set; }

        public Task<byte[]> ReadAsync(Uri url, CancellationToken cancellationToken)
        {
            Assert.Equal("https://www.ireda.in/IredaWebPortal/documents/loan-products/forms/checklist-cbg.pdf", url.AbsoluteUri);
            Calls++;
            var pdf = new PdfDocumentBuilder();
            var page = pdf.AddPage(PageSize.A4);
            var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
            page.AddText("Checklist - CBG", 12, new PdfPoint(25, 730), font);
            for (var n = 1; n <= 18; n++)
                page.AddText($"{n}. Synthetic appraisal requirement {n}.", 12, new PdfPoint(25, 730 - n * 24), font);
            return Task.FromResult(pdf.Build());
        }
    }

    private sealed class FakeSelectedWebsiteReader : ISelectedWebsiteReader
    {
        public int Calls { get; private set; }
        public Task<FeedResult> ReadAsync(Uri url, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new FeedResult(
                [new FeedArticle(url.AbsoluteUri, "Synthetic investor mandate",
                    "This synthetic website describes a clean energy investor mandate.",
                    url.Host, null)], ["websitePageRequiresReview"]));
        }
    }

    private sealed class FailOnceDiscovery : IPublicDiscovery
    {
        private int calls;
        public Task<PublicDiscoveryCandidate[]> SearchAsync(string query, int maximum,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new ProviderFailureException("discoveryProviderFailed", retryable: true);
            return Task.FromResult(new[]
            {
                new PublicDiscoveryCandidate(IntelligenceRuntime.FixtureWebsiteUrl, "Synthetic result")
            });
        }
    }
}
