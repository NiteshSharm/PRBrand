using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Erio.Application;
using Erio.Contracts;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Erio.Api.Tests;

public sealed class ChiefSourceTests
{
    [Fact]
    public async Task Private_source_is_owner_scoped_retryable_reviewable_and_deletable_without_planner_use()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var owner = await fixture.LoginOidcAsync("source-owner", "source-owner@example.invalid");
        using var other = await fixture.LoginOidcAsync("source-other", "source-other@example.invalid");
        var conversation = await owner.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Private synthetic goal", false), Guid.NewGuid());
        var path = $"/api/chief/conversations/{conversation.Id}/sources";
        var key = Guid.NewGuid();
        var first = await ApiClient.ReadAsync<ChiefSourceDto>(await SendAsync(owner, path,
            "private.txt", "text/plain", Encoding.UTF8.GetBytes("Private synthetic context"), key));
        Assert.Equal("Private synthetic context", first.ExtractedText);
        Assert.Equal("text/plain", first.MediaType);
        var replay = await ApiClient.ReadAsync<ChiefSourceDto>(await SendAsync(owner, path,
            "private.txt", "text/plain", Encoding.UTF8.GetBytes("Private synthetic context"), key));
        Assert.Equal(first.Id, replay.Id);
        await ApiClient.ProblemAsync(await SendAsync(owner, path, "private.txt", "text/plain",
            Encoding.UTF8.GetBytes("Different content"), key), HttpStatusCode.Conflict, "idempotencyConflict");
        await ApiClient.ProblemAsync(await SendAsync(owner, path, "scan.png", "image/png",
            [1, 2, 3], Guid.NewGuid()), (HttpStatusCode)422, "extractionUnavailable");
        var list = Assert.Single(await owner.GetAsync<ChiefSourceSummaryDto[]>(path));
        Assert.Equal(first.Id, list.Id);
        Assert.Equal(first.ExtractedText.Length, list.TextLength);
        var detail = await owner.GetAsync<ChiefSourceDto>($"{path}/{first.Id}");
        Assert.Equal(first.ExtractedText, detail.ExtractedText);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get, $"{path}/{first.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Get, path), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await other.SendAsync(HttpMethod.Delete, $"{path}/{first.Id}"), HttpStatusCode.NotFound);
        Assert.Single((await owner.GetAsync<ChiefConversationDto>($"/api/chief/conversations/{conversation.Id}")).Turns);
        await ApiClient.ReadAsync<object>(await owner.SendAsync(HttpMethod.Delete, $"{path}/{first.Id}"));
        Assert.Empty(await owner.GetAsync<ChiefSourceSummaryDto[]>(path));
        await ApiClient.ProblemAsync(await owner.SendAsync(HttpMethod.Get, $"{path}/{first.Id}"), HttpStatusCode.NotFound);
        await ApiClient.ProblemAsync(await SendAsync(owner, path, "private.txt", "text/plain",
            Encoding.UTF8.GetBytes("Different content"), key), HttpStatusCode.Conflict, "sourceDeleted");
        await using var db = fixture.Db();
        var erased = await db.ChiefSources.SingleAsync();
        Assert.Equal("", erased.ExtractedText);
        Assert.Equal("", erased.FileName);
        Assert.True(string.IsNullOrWhiteSpace(erased.Sha256));
        Assert.True(string.IsNullOrWhiteSpace(erased.RequestHash));
        Assert.Null(erased.ProviderResourceId);
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.source.imported.private").ToArrayAsync());
        Assert.Single(await db.ChiefAccountAudits.Where(x => x.Action == "chief.source.deleted.private").ToArrayAsync());
        Assert.Empty(await db.ChiefProjects.ToArrayAsync());
    }

    [Fact]
    public async Task Wrong_owner_and_invalid_csrf_are_rejected_before_body_buffering()
    {
        await using var fixture = await SqlApiFixture.CreateAsync(seedDemo: false);
        using var owner = await fixture.LoginOidcAsync("source-guard", "source-guard@example.invalid");
        using var other = await fixture.LoginOidcAsync("source-foreign", "source-foreign@example.invalid");
        using var anonymous = fixture.Anonymous();
        var conversation = await owner.PostAsync<ChiefConversationDto>("/api/chief/conversations",
            new ChiefStartRequest("Synthetic", false), Guid.NewGuid());
        var path = $"/api/chief/conversations/{conversation.Id}/sources";
        foreach (var (client, csrf, status) in new[]
        {
            (anonymous, (string?)null, HttpStatusCode.Unauthorized),
            (other, other.Csrf, HttpStatusCode.NotFound),
            (owner, "wrong-token", HttpStatusCode.Forbidden)
        })
        {
            fixture.Capture.BodyProbe.Reset();
            await ApiClient.ProblemAsync(await SendAsync(client, path, "private.txt", "text/plain",
                Encoding.UTF8.GetBytes("Private"), Guid.NewGuid(), csrf), status);
            Assert.Equal(0, fixture.Capture.BodyProbe.Reads);
        }
        await using var db = fixture.Db();
        Assert.Empty(await db.ChiefSources.ToArrayAsync());
    }

    [Fact]
    public void Text_pdf_and_docx_extract_bounded_plain_text_while_images_are_explicitly_unavailable()
    {
        Assert.Equal("Synthetic résumé", ChiefDocumentExtractor.Extract("one.txt", "text/plain",
            Encoding.UTF8.GetBytes("Synthetic résumé")).Text);

        var pdf = new PdfDocumentBuilder();
        var page = pdf.AddPage(PageSize.A4);
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        page.AddText("Synthetic PDF context", 12, new PdfPoint(25, 700), font);
        var pdfBytes = pdf.Build();
        Assert.Contains("Synthetic PDF context", ChiefDocumentExtractor.Extract("brief.pdf", "application/pdf", pdfBytes).Text);

        using var zipBuffer = new MemoryStream();
        using (var zip = new ZipArchive(zipBuffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p><w:r><w:t>Synthetic DOCX context</w:t></w:r></w:p></w:body></w:document>");
        }
        Assert.Contains("Synthetic DOCX context", ChiefDocumentExtractor.Extract("brief.docx",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document", zipBuffer.ToArray()).Text);
        var image = Assert.Throws<EditorialException>(() => ChiefDocumentExtractor.Extract("scan.png", "image/png", [1, 2, 3]));
        Assert.Equal("extractionUnavailable", image.Code);
        var mismatch = Assert.Throws<EditorialException>(() => ChiefDocumentExtractor.Extract("brief.pdf", "image/png", pdfBytes));
        Assert.Equal("extractionUnavailable", mismatch.Code);
    }

    [Fact]
    public void Expanded_docx_dtd_and_scanned_pdf_are_rejected_without_storing_content()
    {
        var tooLarge = Docx("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'>" +
            new string('A', ChiefDocumentExtractor.MaximumBytes + 1) + "</w:document>");
        Assert.Equal("extractionUnavailable", Assert.Throws<EditorialException>(() =>
            ChiefDocumentExtractor.Extract("huge.docx",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document", tooLarge)).Code);
        var dtd = Docx("<!DOCTYPE document [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>" +
            "<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p><w:r><w:t>&x;</w:t></w:r></w:p></w:body></w:document>");
        Assert.Equal("extractionUnavailable", Assert.Throws<EditorialException>(() =>
            ChiefDocumentExtractor.Extract("unsafe.docx",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document", dtd)).Code);
        var blank = new PdfDocumentBuilder();
        blank.AddPage(PageSize.A4);
        Assert.Equal("extractionUnavailable", Assert.Throws<EditorialException>(() =>
            ChiefDocumentExtractor.Extract("scanned.pdf", "application/pdf", blank.Build())).Code);
    }

    private static byte[] Docx(string xml)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(xml);
        }
        return buffer.ToArray();
    }

    private static async Task<HttpResponseMessage> SendAsync(ApiClient client, string path,
        string fileName, string mediaType, byte[] bytes, Guid key, string? csrf = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (csrf is not null || client.Csrf.Length > 0) request.Headers.Add("X-CSRF-TOKEN", csrf ?? client.Csrf);
        request.Headers.Add("Idempotency-Key", key.ToString("D"));
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(content, "file", fileName);
        request.Content = form;
        return await client.Http.SendAsync(request);
    }
}
