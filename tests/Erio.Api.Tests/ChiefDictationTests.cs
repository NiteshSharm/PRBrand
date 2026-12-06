using System.Net;
using System.Net.Http.Headers;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefDictationTests
{
    [Fact]
    public async Task Zero_workspace_founder_can_review_speech_without_saving_a_turn_or_audio()
    {
        var speech = new TestSpeech((_, _, _, _) => Task.FromResult(
            new TranscriptionResult("readyForCorrection", "Synthetic spoken outcome", "test-speech", 2)));
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.Speech = speech);
        using var founder = await fixture.LoginOidcAsync("voice-founder", "voice-founder@example.invalid");
        Assert.Empty((await founder.GetAsync<SessionDto>("/api/session")).Workspaces);

        var result = await ApiClient.ReadAsync<ChiefDictationDto>(await SendAsync(founder, "/api/chief/dictation"));

        Assert.Equal("Synthetic spoken outcome", result.Text);
        Assert.Equal(1, speech.Calls);
        Assert.Empty(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        await using var db = fixture.Db();
        Assert.Empty(await db.ChiefTurns.ToArrayAsync());
        Assert.Empty(await db.Recordings.ToArrayAsync());
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.speech.dispatched").ToArrayAsync());
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.speech.succeeded").ToArrayAsync());
    }

    [Fact]
    public async Task Wrong_account_and_invalid_csrf_are_rejected_before_body_buffering_or_speech()
    {
        var speech = new TestSpeech((_, _, _, _) => Task.FromResult(
            new TranscriptionResult("readyForCorrection", "Private text", "test-speech", 2)));
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.Speech = speech);
        using var founder = await fixture.LoginOidcAsync("voice-owner", "voice-owner@example.invalid");
        using var other = await fixture.LoginOidcAsync("voice-other", "voice-other@example.invalid");
        using var anonymous = fixture.Anonymous();
        var conversation = await founder.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic goal to discuss", true), Guid.NewGuid());
        var path = $"/api/chief/conversations/{conversation.Id}/dictation";

        foreach (var (client, csrf, status) in new[]
        {
            (anonymous, (string?)null, HttpStatusCode.Unauthorized),
            (other, other.Csrf, HttpStatusCode.NotFound),
            (founder, "wrong-token", HttpStatusCode.Forbidden)
        })
        {
            fixture.Capture.BodyProbe.Reset();
            await ApiClient.ProblemAsync(await SendAsync(client, path, csrf: csrf), status);
            Assert.Equal(0, fixture.Capture.BodyProbe.Reads);
        }
        Assert.Equal(0, speech.Calls);
        await ApiClient.ProblemAsync(await SendAsync(founder, path, consent: false), HttpStatusCode.BadRequest);
        Assert.Equal(0, speech.Calls);
        Assert.Single((await founder.GetAsync<ChiefConversationDto>($"/api/chief/conversations/{conversation.Id}")).Turns);
    }

    [Fact]
    public async Task No_transcript_is_reported_and_audited_without_saving_a_turn()
    {
        var speech = new TestSpeech((_, _, _, _) => Task.FromResult(
            new TranscriptionResult("manualTranscriptRequired", null, "test-speech", null)));
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false,
            configureCapture: o => o.Speech = speech);
        using var founder = await fixture.LoginOidcAsync("no-transcript", "no-transcript@example.invalid");

        await ApiClient.ProblemAsync(await SendAsync(founder, "/api/chief/dictation"),
            HttpStatusCode.ServiceUnavailable, "speechNoTranscript");
        Assert.Empty(await founder.GetAsync<ChiefConversationDto[]>("/api/chief/conversations"));
        await using var db = fixture.Db();
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.speech.dispatched").ToArrayAsync());
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.speech.failed").ToArrayAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(ApiClient client, string path,
        bool consent = true, string? csrf = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (csrf is not null || client.Csrf.Length > 0) request.Headers.Add("X-CSRF-TOKEN", csrf ?? client.Csrf);
        var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(SyntheticAudioFixture.CreateWave());
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "synthetic.wav");
        form.Add(new StringContent("en-US"), "locale");
        form.Add(new StringContent(consent ? "true" : "false"), "consentToProcessing");
        request.Content = form;
        return await client.Http.SendAsync(request);
    }
}
