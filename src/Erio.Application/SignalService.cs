using Erio.Application.Persistence;
using Erio.Application.Intelligence;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application;

public sealed partial class EditorialService
{
    public Task<SignalDto[]> SignalsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
            (await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e)
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(SignalDto).ToArray(), ct);

    public Task<SignalDto> CreateSignalAsync(EditorialActor actor, Guid w, Guid e, CreateSignalRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            ValidateSignal(r.Title, r.Summary, r.SupportingPassage, r.Topic);
            Validation.Url(r.SourceUrl); Validation.Text(r.Publisher, "publisher", 200);
            if (r.PublishedAt is { } date) Validation.Date(date);
            var hash = SignalUrls.Hash(r.SourceUrl);
            var existing = await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e &&
                (x.CanonicalUrlHash == hash || x.CanonicalUrlHash == null)).ToArrayAsync(ct);
            if (existing.Any(x => SignalUrls.Hash(x.SourceUrl) == hash))
                throw EditorialException.Conflict("duplicateSignal", "A signal with this canonical URL already exists in this executive scope.");
            var signal = new Signal
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                Title = r.Title,
                Summary = r.Summary,
                SourceUrl = r.SourceUrl,
                Publisher = r.Publisher,
                PublishedAt = r.PublishedAt?.ToUniversalTime(),
                SupportingPassage = r.SupportingPassage,
                CanonicalUrlHash = hash,
                OriginalUrl = r.SourceUrl,
                Topic = r.Topic,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Signals.Add(signal);
            Audit(actor, w, e, "signal.created.manual", "signal", signal.Id);
            return SignalDto(signal);
        }, ct);

    public Task<SignalDto> UpdateSignalAsync(EditorialActor actor, Guid w, Guid e, Guid id, UpdateSignalRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var signal = await db.Signals.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Id == id, ct)
                ?? throw EditorialException.Missing();
            Validation.Version(r.ExpectedVersion, signal.Version);
            ValidateSignal(r.Title, r.Summary, r.SupportingPassage, r.Topic);
            signal.Title = r.Title; signal.Summary = r.Summary; signal.SupportingPassage = r.SupportingPassage; signal.Topic = r.Topic; signal.Version++;
            await InvalidateAsync(actor, w, e, [id], ct);
            Audit(actor, w, e, "signal.updated", "signal", id);
            return SignalDto(signal);
        }, ct);

    private static void ValidateSignal(string title, string summary, string supportingPassage, string topic)
    {
        Validation.Text(title, "title", 300); Validation.Text(summary, "summary", 4000, false);
        Validation.Text(supportingPassage, "supportingPassage", 8000); Validation.Text(topic, "topic", 100, false);
    }
    private static SignalDto SignalDto(Signal x) => new(x.Id, x.ExecutiveId, x.Title, x.Summary, x.SourceUrl, x.Publisher, x.PublishedAt, x.SupportingPassage, x.Topic, x.Version, x.CreatedAt);
}
