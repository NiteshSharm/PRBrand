using System.Text.Json;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Intelligence;

public sealed class OpportunityService(EditorialDbContext db, WorkspaceGate gate, ISignalMatcher matcher, TimeProvider time)
{
    public Task<OpportunityDto[]> ListAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Review, async _ =>
            (await IntelligenceData.EligibleOpportunities(db, w, e)
                .OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(Dto).ToArray(), ct);

    public Task<OpportunityDto[]> MatchAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var signals = await db.Signals.Where(x => x.WorkspaceId == w && x.ExecutiveId == e)
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(200).ToArrayAsync(ct);
            var excerpts = await IntelligenceData.EligibleExcerpts(db, w, e).OrderBy(x => x.Id).Take(200).ToArrayAsync(ct);
            var proposals = matcher.Match(e,
                signals.Select(s => new MatchingSignal(s.Id, e, s.Title, s.Summary, s.SupportingPassage, s.Topic, s.PublishedAt)).ToArray(),
                excerpts.Select(ex => new MatchingExcerpt(ex.Id, e, ex.Text, ex.Topic, ex.PublicContext)).ToArray(), time.GetUtcNow());
            if (proposals is null || proposals.Count > 100 ||
                proposals.Select(p => (p.SignalId, p.ExcerptId)).Distinct().Count() != proposals.Count)
                throw new ProviderOutputException("invalidMatchingOutput");
            var existing = await db.Opportunities.Where(x => x.WorkspaceId == w && x.ExecutiveId == e).ToArrayAsync(ct);
            var result = new List<OpportunityDto>();
            foreach (var proposal in proposals)
            {
                var signal = signals.SingleOrDefault(s => s.Id == proposal.SignalId);
                var excerpt = excerpts.SingleOrDefault(ex => ex.Id == proposal.ExcerptId);
                if (signal is null || excerpt is null) throw new ProviderOutputException("invalidMatchingScope");
                Validate(proposal);
                var opportunity = existing.SingleOrDefault(x => x.SignalId == signal.Id && x.ExcerptId == excerpt.Id);
                if (opportunity is null)
                {
                    opportunity = new Opportunity
                    {
                        Id = Guid.NewGuid(),
                        WorkspaceId = w,
                        ExecutiveId = e,
                        SignalId = signal.Id,
                        ExcerptId = excerpt.Id,
                        CreatedAt = time.GetUtcNow(),
                        UpdatedAt = time.GetUtcNow()
                    };
                    db.Opportunities.Add(opportunity);
                    SetProposal(opportunity, proposal, signal.Version, excerpt.Version);
                }
                else if (opportunity.SignalVersion != signal.Version || opportunity.ExcerptVersion != excerpt.Version)
                {
                    SetProposal(opportunity, proposal, signal.Version, excerpt.Version);
                    opportunity.Status = "new"; opportunity.DeferredUntil = null;
                    opportunity.UpdatedAt = time.GetUtcNow(); opportunity.Version++;
                }
                result.Add(Dto(opportunity));
            }
            IntelligenceData.Audit(db, actor, w, e, "opportunity.matched.clearedOnly", "executive", e);
            return result.ToArray();
        }, ct);

    public Task<OpportunityDto> ActionAsync(EditorialActor actor, Guid w, Guid e, Guid id, OpportunityActionRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var opportunity = await FindAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, opportunity.Version);
            if (r.Action is not ("accept" or "dismiss" or "defer"))
                throw EditorialException.Invalid("Action must be accept, dismiss, or defer.");
            if (r.Action == "defer" ? r.DeferredUntil is null || r.DeferredUntil <= time.GetUtcNow() : r.DeferredUntil is not null)
                throw EditorialException.Invalid("Only defer accepts deferredUntil, which must be in the future.");
            opportunity.Status = r.Action switch { "accept" => "accepted", "dismiss" => "dismissed", _ => "deferred" };
            opportunity.DeferredUntil = r.DeferredUntil?.ToUniversalTime(); opportunity.Version++; opportunity.UpdatedAt = time.GetUtcNow();
            IntelligenceData.Audit(db, actor, w, e, "opportunity." + opportunity.Status, "opportunity", id);
            return Dto(opportunity);
        }, ct);

    public Task<JobDto> GenerateAsync(EditorialActor actor, Guid w, Guid e, Guid id, OpportunityDraftRequest r, Guid key, CancellationToken ct) =>
        gate.RunAsync<JobDto>(actor.AccountId, w, e, Capability.Draft, async _ =>
        {
            var opportunity = await FindAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, opportunity.Version); Validation.Id(key, "Idempotency-Key");
            if (opportunity.Status != "accepted")
                throw EditorialException.Conflict("opportunityNotAccepted", "Accept this eligible opportunity before requesting a draft.");
            throw new EditorialException(503, "opportunityGenerationNotConfigured",
                "Opportunity job generation is not connected. Select its signal and cleared excerpt in the existing draft workflow.");
        }, ct);

    private async Task<Opportunity> FindAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await IntelligenceData.EligibleOpportunities(db, w, e).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw EditorialException.Missing();

    private static void SetProposal(Opportunity opportunity, OpportunityProposal proposal, int signalVersion, int excerptVersion)
    {
        opportunity.SignalVersion = signalVersion; opportunity.ExcerptVersion = excerptVersion;
        opportunity.Title = proposal.Title; opportunity.Connection = proposal.Connection; opportunity.Stakeholder = proposal.Stakeholder;
        opportunity.QuestionsJson = JsonSerializer.Serialize(proposal.VerificationQuestions, SourceService.Json);
    }

    private static void Validate(OpportunityProposal proposal)
    {
        try
        {
            Validation.Text(proposal.Title, "opportunity title", 300); Validation.Text(proposal.Connection, "connection", 2000);
            Validation.Text(proposal.Stakeholder, "stakeholder", 500);
            if (proposal.VerificationQuestions is null || proposal.VerificationQuestions.Count is < 1 or > 10)
                throw new ProviderOutputException("invalidMatchingOutput");
            foreach (var question in proposal.VerificationQuestions) Validation.Text(question, "verification question", 600);
        }
        catch (EditorialException) { throw new ProviderOutputException("invalidMatchingOutput"); }
    }

    private static OpportunityDto Dto(Opportunity o) => new(o.Id, o.SignalId, o.ExcerptId, o.Title, o.Connection,
        o.Stakeholder, JsonSerializer.Deserialize<string[]>(o.QuestionsJson, SourceService.Json) ?? [],
        o.Status, o.DeferredUntil, o.Version);
}
