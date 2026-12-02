using System.Text.Json;
using Erio.Application.Jobs;
using Erio.Application.Persistence;
using Erio.Contracts;
using Erio.Ports;
using Microsoft.EntityFrameworkCore;

namespace Erio.Application.Capture;

public sealed partial class CaptureService(
    EditorialDbContext db, WorkspaceGate gate, IInterviewAssistant assistant,
    IAudioStore audio, CaptureRuntime runtime, JobLedger ledger, CaptureErasure erasure, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] GuidedQuestions =
    [
        "Who are the stakeholders you most want to help, and what matters to them?",
        "What should your professional positioning be known for?",
        "Which industry viewpoint would you like to explain in your own words?",
        "What firsthand experience or useful story shaped that viewpoint?",
        "Which topics, details or claims need private handling or further review?"
    ];

    public Task<bool> AuthorizeUploadAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, _ => Task.FromResult(true), ct);

    public Task<InterviewDto[]> InterviewsAsync(EditorialActor actor, Guid w, Guid e, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
            (await db.Interviews.Where(x => x.WorkspaceId == w && x.ExecutiveId == e && x.Status != "deleted")
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct)).Select(Dto).ToArray(), ct);

    public Task<InterviewDto> CreateInterviewAsync(EditorialActor actor, Guid w, Guid e, CreateInterviewRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, _ =>
        {
            Consent(r.ConsentToProcessing);
            runtime.Interview.Require("interview");
            var interview = new Interview
            {
                Id = Guid.NewGuid(),
                WorkspaceId = w,
                ExecutiveId = e,
                ActorId = actor.AccountId,
                QuestionsJson = JsonSerializer.Serialize(GuidedQuestions, Json),
                Provider = runtime.Interview.Provider,
                Model = runtime.Interview.Model,
                ConsentAt = time.GetUtcNow(),
                CreatedAt = time.GetUtcNow()
            };
            db.Interviews.Add(interview);
            Audit(actor, w, e, "interview.consent.created.private", "interview", interview.Id);
            return Task.FromResult(Dto(interview));
        }, ct);

    public async Task<InterviewDto> TurnAsync(EditorialActor actor, Guid w, Guid e, Guid id, InterviewTurnRequest r, CancellationToken ct)
    {
        var prepared = await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var interview = await InterviewAsync(w, e, id, ct);
            CheckTurn(interview, r);
            runtime.Interview.Require("interview");
            RequireSameInterviewProvider(interview);
            var question = Questions(interview)[r.QuestionIndex];
            return (Question: question, FollowUp: GuidedQuestions.Contains(question, StringComparer.Ordinal));
        }, ct);

        string? followUp = null;
        if (prepared.FollowUp)
            followUp = await InterviewCallAsync(() => assistant.FollowUpAsync(prepared.Question, r.Answer, ct), ct);
        if (followUp is not null) Validation.Text(followUp, "follow-up question", 1000);
        return await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var interview = await InterviewAsync(w, e, id, ct);
            CheckTurn(interview, r);
            RequireSameInterviewProvider(interview);
            var turns = Turns(interview).ToList();
            turns.Add(new(r.QuestionIndex, prepared.Question, r.Answer));
            var questions = Questions(interview).ToList();
            if (followUp is not null && questions.Count < 12)
                questions.Insert(r.QuestionIndex + 1, followUp);
            var transcript = string.Join("\n\n", turns.Select(t => $"{t.Question}\n{t.Answer}"));
            Validation.Text(transcript, "transcript", 50000);
            interview.QuestionsJson = JsonSerializer.Serialize(questions, Json);
            interview.TurnsJson = JsonSerializer.Serialize(turns, Json);
            interview.Transcript = transcript;
            interview.CurrentQuestionIndex++;
            interview.Version++;
            Audit(actor, w, e, "interview.turn.saved", "interview", id);
            return Dto(interview);
        }, ct);
    }

    public async Task<InterviewDto> InterviewStateAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, InterviewStateRequest r, CancellationToken ct)
    {
        if (r.Action is not ("pause" or "resume" or "complete"))
            throw EditorialException.Invalid("Interview actions are pause, resume or complete.");
        if (r.Action != "complete")
            return await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
            {
                var interview = await InterviewAsync(w, e, id, ct);
                Validation.Version(r.ExpectedVersion, interview.Version);
                var expected = r.Action == "pause" ? "active" : "paused";
                if (interview.Status != expected) throw EditorialException.Conflict("invalidTransition", "Refresh the interview state before this action.");
                interview.Status = r.Action == "pause" ? "paused" : "active";
                interview.Version++;
                Audit(actor, w, e, "interview." + interview.Status, "interview", id);
                return Dto(interview);
            }, ct);

        var transcript = await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var interview = await InterviewAsync(w, e, id, ct);
            CheckCompletion(interview, r.ExpectedVersion);
            runtime.Interview.Require("interview");
            RequireSameInterviewProvider(interview);
            return interview.Transcript;
        }, ct);
        var suggestion = await InterviewCallAsync(() => assistant.ExtractAsync(transcript, ct), ct);
        ValidateSuggestion(suggestion);
        return await gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var interview = await InterviewAsync(w, e, id, ct);
            CheckCompletion(interview, r.ExpectedVersion);
            RequireSameInterviewProvider(interview);
            interview.Status = "completed";
            interview.SuggestedInsight = string.Join("\n\n", suggestion.SuggestedInsights);
            interview.SuggestedPositioning = suggestion.Positioning;
            interview.SuggestionJson = JsonSerializer.Serialize(suggestion, Json);
            interview.Version++;
            Audit(actor, w, e, "interview.completed.reviewRequired", "interview", id);
            return Dto(interview);
        }, ct);
    }

    public Task<InsightDto> AcceptInterviewAsync(
        EditorialActor actor, Guid w, Guid e, Guid id, AcceptInterviewRequest r, CancellationToken ct) =>
        gate.RunAsync(actor.AccountId, w, e, Capability.Knowledge, async _ =>
        {
            var interview = await InterviewAsync(w, e, id, ct);
            Validation.Version(r.ExpectedVersion, interview.Version);
            if (interview.Status != "completed" || interview.AcceptedInsightId is not null)
                throw EditorialException.Conflict("invalidTransition", "Only a completed, unaccepted interview can be accepted once.");
            var insight = await AcceptReviewedTranscriptAsync(actor, w, e, r.CorrectedTranscript, r.Topic, r.Context,
                $"Private interview {id:D}", interview.CreatedAt, ct);
            interview.Transcript = r.CorrectedTranscript;
            interview.Status = "accepted"; interview.AcceptedInsightId = insight.Id; interview.Version++;
            Audit(actor, w, e, "interview.accepted.private", "interview", id);
            return insight;
        }, ct);

    private async Task<InsightDto> AcceptReviewedTranscriptAsync(
        EditorialActor actor, Guid w, Guid e, string correctedTranscript, string topic, string context,
        string source, DateTimeOffset sourceDate, CancellationToken ct)
    {
        Validation.Text(correctedTranscript, "correctedTranscript", 50000);
        Validation.Text(topic, "topic", 100, false);
        Validation.Text(context, "context", 4000, false);
        Validation.Date(sourceDate);
        var executive = await db.Executives.SingleAsync(x => x.WorkspaceId == w && x.Id == e, ct);
        var insight = new Insight
        {
            Id = Guid.NewGuid(),
            WorkspaceId = w,
            ExecutiveId = e,
            Text = correctedTranscript,
            Speaker = executive.Name,
            Context = context,
            Topic = topic,
            Source = source,
            SourceDate = sourceDate.ToUniversalTime(),
            CreatedAt = time.GetUtcNow(),
            Status = "private"
        };
        db.Insights.Add(insight);
        Audit(actor, w, e, "insight.created.private.captureAccepted", "insight", insight.Id);
        return new(insight.Id, e, insight.Text, insight.Speaker, insight.Context, insight.Source,
            insight.SourceDate, insight.Topic, insight.Status, insight.Version, insight.CreatedAt);
    }

    private async Task<Interview> InterviewAsync(Guid w, Guid e, Guid id, CancellationToken ct) =>
        await db.Interviews.SingleOrDefaultAsync(x => x.WorkspaceId == w && x.ExecutiveId == e &&
            x.Id == id && x.Status != "deleted", ct) ?? throw EditorialException.Missing();

    private static void CheckTurn(Interview interview, InterviewTurnRequest r)
    {
        Validation.Version(r.ExpectedVersion, interview.Version);
        if (interview.Status != "active") throw EditorialException.Conflict("invalidTransition", "Resume an active interview before answering.");
        if (r.QuestionIndex != interview.CurrentQuestionIndex || r.QuestionIndex < 0 || r.QuestionIndex >= Questions(interview).Length)
            throw EditorialException.Conflict("staleQuestion", "Answer the server's current question index.");
        Validation.Text(r.Answer, "answer", 12000);
    }

    private static void CheckCompletion(Interview interview, int version)
    {
        Validation.Version(version, interview.Version);
        if (interview.Status is not ("active" or "paused") || Turns(interview).Length == 0)
            throw EditorialException.Conflict("invalidTransition", "Complete an active or paused interview after at least one answer.");
    }

    private void RequireSameInterviewProvider(Interview interview)
    {
        if (interview.Provider != runtime.Interview.Provider || interview.Model != runtime.Interview.Model)
            throw new EditorialException(503, "interviewProviderChanged", "Restore the selected interview provider before continuing.");
    }

    private static async Task<T> InterviewCallAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try
        {
            var result = await call();
            CaptureTelemetry.Provider("interview", "succeeded");
            return result;
        }
        catch (Exception ex) when (ex is ProviderFailureException or ProviderOutputException)
        {
            CaptureTelemetry.Provider("interview", "failed");
            throw new EditorialException(503, "interviewProviderFailed",
                "Interview processing failed. Your saved answers are unchanged; review them before retrying.");
        }
        finally { ct.ThrowIfCancellationRequested(); }
    }

    private static void ValidateSuggestion(ProfileSuggestion value)
    {
        if (value is null || value.SuggestedInsights is null || value.SuggestedInsights.Count is < 1 or > 10)
            throw new EditorialException(503, "invalidExtraction", "The extraction provider returned an invalid suggestion. Nothing was accepted.");
        try
        {
            Validation.Text(value.Audience, "suggested audience", 2000, false);
            Validation.Text(value.Positioning, "suggested positioning", 4000, false);
            Validation.Text(value.SensitiveTopics, "suggested sensitive topics", 4000, false);
            Validation.Text(value.Examples, "suggested examples", 8000, false);
            foreach (var insight in value.SuggestedInsights) Validation.Text(insight, "suggested insight", 8000);
        }
        catch (EditorialException) { throw new EditorialException(503, "invalidExtraction", "The extraction suggestion failed validation. Nothing was accepted."); }
    }

    private static void Consent(bool consent)
    {
        if (!consent) throw EditorialException.Invalid("Explicit consentToProcessing=true is required before processing capture.");
    }

    private static string[] Questions(Interview i) => JsonSerializer.Deserialize<string[]>(i.QuestionsJson, Json)!;
    private static InterviewTurnDto[] Turns(Interview i) => JsonSerializer.Deserialize<InterviewTurnDto[]>(i.TurnsJson, Json)!;
    private static InterviewDto Dto(Interview i) => new(i.Id, i.ExecutiveId, i.Status, i.CurrentQuestionIndex,
        Questions(i), Turns(i), i.Transcript, i.SuggestedInsight, i.SuggestedPositioning, i.Provider, i.Version);
    private void Audit(EditorialActor actor, Guid w, Guid e, string action, string type, Guid id) =>
        CaptureAudit.Add(db, actor, w, e, action, type, id);
}
