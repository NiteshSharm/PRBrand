using System.Net;
using System.Net.Http.Headers;
using Erio.Application;
using Erio.Contracts;
using Erio.Ports;
using Erio.Providers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ProfileDictationTests
{
    private const string Path = "/api/workspaces/20000000-0000-0000-0000-000000000001/profile-dictation";

    [Fact]
    public async Task Admin_can_dictate_before_profile_exists_without_persisting_audio_or_creating_profile()
    {
        var speech = new TestSpeech((_, _, _, _) => Task.FromResult(
            new TranscriptionResult("readyForCorrection", "Synthetic spoken name", "test-speech", 2)));
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        int before;
        await using (var db = fixture.Db()) before = await db.Executives.CountAsync();

        var result = await ApiClient.ReadAsync<ProfileDictationDto>(await SendAsync(admin));

        Assert.Equal("Synthetic spoken name", result.Transcript);
        Assert.Equal(1, speech.Calls);
        await using var afterDb = fixture.Db();
        Assert.Equal(before, await afterDb.Executives.CountAsync());
        Assert.Empty(await afterDb.Recordings.ToArrayAsync());
    }

    [Fact]
    public async Task Unauthorized_or_unconsented_audio_never_reaches_speech_provider()
    {
        var speech = new TestSpeech();
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var anonymous = fixture.Anonymous();
        using var owner = await fixture.LoginAsync(DemoIds.Owner);
        using var admin = await fixture.LoginAsync(DemoIds.Admin);

        await ApiClient.ProblemAsync(await SendAsync(anonymous), HttpStatusCode.Unauthorized);
        await ApiClient.ProblemAsync(await SendAsync(owner), HttpStatusCode.Forbidden);
        await ApiClient.ProblemAsync(await SendAsync(admin, consent: false), HttpStatusCode.BadRequest);
        await ApiClient.ProblemAsync(await SendAsync(admin, csrf: "wrong-token"), HttpStatusCode.Forbidden, "invalidCsrf");
        Assert.Equal(0, speech.Calls);
    }

    [Fact]
    public async Task No_speech_result_is_explicit_and_does_not_create_a_profile()
    {
        var speech = new TestSpeech();
        await using var fixture = await SqlApiFixture.CreateAsync(configureCapture: o => o.Speech = speech);
        using var admin = await fixture.LoginAsync(DemoIds.Admin);
        await ApiClient.ProblemAsync(await SendAsync(admin), HttpStatusCode.ServiceUnavailable, "speechNoTranscript");
        Assert.Equal(1, speech.Calls);
    }

    private static async Task<HttpResponseMessage> SendAsync(ApiClient client, bool consent = true, string? csrf = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.Add("X-CSRF-TOKEN", csrf ?? client.Csrf);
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
