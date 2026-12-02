using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erio.Application.Capture;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Intelligence;

internal sealed record FeedInput(
    Guid WorkspaceId, Guid ExecutiveId, Guid ActorId, Guid SourceId, int Version,
    string Url, string Publisher, string Topic) : JobInput;
internal sealed record FeedOutput(IReadOnlyList<FeedArticle> Articles) : JobOutput;

public sealed class FeedIngestionJobHandler(
    EditorialDbContext db, ICuratedFeedReader reader, IntelligenceRuntime runtime,
    CaptureRuntime capture, EditorialService editorial, TimeProvider time) : IJobHandler
{
    public const string JobKind = "intelligence.feed";
    public string Kind => JobKind;
    public Capability Capability => Capability.Draft;

    public async Task<JobInput> PrepareAsync(BackgroundJob job, CancellationToken ct)
    {
        var source = await RequireCurrentAsync(job, ct);
        FeedPayload? payload;
        try { payload = JsonSerializer.Deserialize<FeedPayload>(job.InputPayload ?? "", SourceService.Json); }
        catch (JsonException) { throw new ProviderOutputException("invalidFeedJobPayload"); }
        if (payload?.SourceId != source.Id) throw new ProviderOutputException("invalidFeedJobPayload");
        source.LastRunAt = time.GetUtcNow(); source.LastErrorCode = null; source.Version++;
        job.ResourceVersion = source.Version;
        IntelligenceData.Audit(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "source.run.dispatched.authorized", "source", source.Id);
        return new FeedInput(job.WorkspaceId, job.ExecutiveId, job.ActorId, source.Id, source.Version,
            source.Url, source.Name, SourceService.Topics(source).FirstOrDefault() ?? "");
    }

    public async Task<JobOutput> ExecuteAsync(JobInput input, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Feed HTTP work must be outside the SQL guard.");
        var value = (FeedInput)input;
        // The sole fetching path: only a previously authorized curated feed,
        // never any article/editor-entered URL. Content remains untrusted data.
        var result = await reader.ReadAsync(new Uri(value.Url), value.Publisher, ct);
        if (result is null || result.Articles is null || result.Articles.Count is < 1 or > 50)
            throw new ProviderOutputException("invalidFeedOutput");
        var articles = result.Articles.Select(Normalize).DistinctBy(x => SignalUrls.Hash(x.CanonicalUrl)).ToArray();
        return new FeedOutput(articles);
    }

    public async Task<Guid?> CommitAsync(BackgroundJob job, JobInput input, JobOutput output, CancellationToken ct)
    {
        var expected = (FeedInput)input;
        var source = await RequireCurrentAsync(job, ct);
        if (source.Version != expected.Version || job.WorkspaceId != expected.WorkspaceId ||
            job.ExecutiveId != expected.ExecutiveId || job.ActorId != expected.ActorId || source.Id != expected.SourceId ||
            source.Url != expected.Url || source.Name != expected.Publisher ||
            (SourceService.Topics(source).FirstOrDefault() ?? "") != expected.Topic)
            throw EditorialException.Conflict("sourceChanged", "Source settings changed during ingestion; no result was committed.");
        var articles = ((FeedOutput)output).Articles.Select(Normalize).ToArray();
        var hashes = articles.Select(x => SignalUrls.Hash(x.CanonicalUrl)).ToArray();
        var existing = await db.Signals.Where(x => x.WorkspaceId == job.WorkspaceId && x.ExecutiveId == job.ExecutiveId &&
            (x.CanonicalUrlHash == null || hashes.Contains(x.CanonicalUrlHash))).ToArrayAsync(ct);
        var changed = new List<Guid>();
        foreach (var article in articles)
        {
            var hash = SignalUrls.Hash(article.CanonicalUrl);
            // Legacy duplicates retain their IDs and evidence lineage. Pick one
            // stable existing row instead of deleting historical customer data.
            var signal = existing.Where(x => (x.CanonicalUrlHash ?? SignalUrls.Hash(x.SourceUrl)) == hash)
                .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).FirstOrDefault();
            if (signal is null)
            {
                signal = new Signal
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = job.WorkspaceId,
                    ExecutiveId = job.ExecutiveId,
                    SourceUrl = article.CanonicalUrl,
                    OriginalUrl = article.CanonicalUrl,
                    CanonicalUrlHash = hash,
                    SourceId = source.Id,
                    CreatedAt = time.GetUtcNow()
                };
                SetArticle(signal, article, expected.Topic);
                db.Signals.Add(signal);
                IntelligenceData.Audit(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "signal.ingested.untrusted", "signal", signal.Id);
            }
            else
            {
                signal.CanonicalUrlHash ??= hash; signal.OriginalUrl ??= signal.SourceUrl; signal.SourceId ??= source.Id;
                if (signal.Title != article.Title || signal.Summary != article.Summary || signal.SupportingPassage != article.Summary ||
                    signal.Publisher != article.Publisher || signal.PublishedAt != article.PublishedAt || signal.Topic != expected.Topic)
                {
                    SetArticle(signal, article, expected.Topic); signal.Version++; changed.Add(signal.Id);
                    IntelligenceData.Audit(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "signal.ingested.changed", "signal", signal.Id);
                }
            }
        }
        // This hook requires the current guard/transaction and invalidates exact
        // downstream drafts/approvals before any later export can acquire it.
        if (changed.Count > 0)
            await editorial.InvalidateEvidenceUnderGuardAsync(Actor(job), job.WorkspaceId, job.ExecutiveId, changed.ToArray(), ct);
        source.LastSuccessAt = time.GetUtcNow(); source.LastErrorCode = null; source.Version++;
        IntelligenceData.Audit(db, Actor(job), job.WorkspaceId, job.ExecutiveId, "source.run.succeeded", "source", source.Id);
        return null;
    }

    public async Task ApplyFailureAsync(BackgroundJob job, string code, CancellationToken ct)
    {
        var source = await db.Sources.SingleOrDefaultAsync(x => x.WorkspaceId == job.WorkspaceId &&
            x.ExecutiveId == job.ExecutiveId && x.Id == job.ResourceId, ct);
        // Do not let an obsolete attempt overwrite newer operator settings.
        if (source is not null && source.Version == job.ResourceVersion)
        {
            source.LastErrorCode = JobLedger.SafeCode(code); source.Version++;
            job.ResourceVersion = source.Version;
        }
    }

    public async Task PrepareRetryAsync(BackgroundJob job, CancellationToken ct) =>
        _ = await RequireCurrentAsync(job, ct);

    private async Task<Source> RequireCurrentAsync(BackgroundJob job, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("An authorized workspace guard is required.");
        var source = await db.Sources.SingleOrDefaultAsync(x => x.WorkspaceId == job.WorkspaceId &&
            x.ExecutiveId == job.ExecutiveId && x.Id == job.ResourceId, ct) ?? throw EditorialException.Missing();
        SourceService.RequireEligible(source, runtime, capture);
        if (source.Version != job.ResourceVersion)
            throw EditorialException.Conflict("sourceChanged", "The source changed after this job was enqueued.");
        if (job.Provider != runtime.Provider || job.Model != "rss-atom-v1")
            throw new ProviderFailureException("selectedFeedProviderUnavailable");
        return source;
    }

    private static void SetArticle(Signal signal, FeedArticle article, string topic)
    {
        signal.Title = article.Title; signal.Summary = article.Summary; signal.SupportingPassage = article.Summary;
        signal.Publisher = article.Publisher; signal.PublishedAt = article.PublishedAt?.ToUniversalTime(); signal.Topic = topic;
    }

    private static FeedArticle Normalize(FeedArticle article)
    {
        if (article is null) throw new ProviderOutputException("invalidFeedArticle");
        try
        {
            var url = SignalUrls.Canonical(article.CanonicalUrl);
            var title = Plain(article.Title, 300);
            var summary = Plain(article.Summary, 4000);
            var publisher = Plain(article.Publisher, 200);
            if (article.PublishedAt is { Year: < 1900 }) throw new ProviderOutputException("invalidPublicationDate");
            return new(url, title, summary, publisher, article.PublishedAt?.ToUniversalTime());
        }
        catch (EditorialException) { throw new ProviderOutputException("invalidFeedArticle"); }
    }

    private static string Plain(string value, int max)
    {
        Validation.Text(value, "feed text", max);
        var plain = Regex.Replace(WebUtility.HtmlDecode(value), "<[^>]*>", "", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).Trim();
        return Validation.Text(plain, "feed text", max);
    }

    private static EditorialActor Actor(BackgroundJob job) => new(job.ActorId, job.CorrelationId);
}
