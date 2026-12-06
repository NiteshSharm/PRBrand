using System.IO.Compression;
using System.Text;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Erio.Application;

public static class ChiefDocumentExtractor
{
    public const int MaximumBytes = 2 * 1024 * 1024;
    public const int MaximumRequestBytes = MaximumBytes + 16 * 1024;
    public const int MaximumTextCharacters = 20_000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static (string FileName, string MediaType, string Text) Extract(
        string submittedName, string submittedType, byte[] bytes)
    {
        if (bytes.Length is < 1 or > MaximumBytes)
            throw EditorialException.Invalid("Choose one document no larger than 2 MiB.");
        var name = submittedName.Replace('\\', '/').Split('/').LastOrDefault() ?? "";
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || name.Any(char.IsControl))
            throw EditorialException.Invalid("Choose a document with a short, valid file name.");
        var type = submittedType.Split(';')[0].Trim().ToLowerInvariant();
        var extension = Path.GetExtension(name).ToLowerInvariant();
        string text;
        string canonicalType;
        if (extension is ".txt" or ".md" && type is "text/plain" or "text/markdown")
        {
            canonicalType = extension == ".md" ? "text/markdown" : "text/plain";
            try { text = StrictUtf8.GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { throw Unavailable("The file must contain valid UTF-8 text."); }
            if (text.Contains('\0')) throw Unavailable("The file contains binary data, not text.");
        }
        else if (extension == ".docx" && type ==
                 "application/vnd.openxmlformats-officedocument.wordprocessingml.document")
        {
            canonicalType = type;
            text = ExtractDocx(bytes);
        }
        else if (extension == ".pdf" && type == "application/pdf")
        {
            canonicalType = type;
            text = ExtractPdf(bytes);
        }
        else
        {
            throw Unavailable("Supported uploads are UTF-8 TXT/Markdown, DOCX and text-bearing PDF. Images and scanned PDFs need OCR and cannot be used as text yet.");
        }
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        if (string.IsNullOrWhiteSpace(text))
            throw Unavailable("No readable text was found. Scanned pages and images need OCR; use a text document or type the context.");
        if (text.Length > MaximumTextCharacters)
            throw Unavailable("The extracted text exceeds 20,000 characters. Upload a shorter document or a selected excerpt.");
        return (name, canonicalType, text);
    }

    private static string ExtractDocx(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K')
            throw Unavailable("The DOCX file is not a valid ZIP document.");
        try
        {
            using var package = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            var entry = package.GetEntry("word/document.xml") ??
                throw Unavailable("The DOCX file has no readable document body.");
            if (entry.Length > MaximumBytes) throw Unavailable("The DOCX body exceeds the extraction limit.");
            using var source = entry.Open();
            using var bounded = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = source.Read(buffer)) > 0)
            {
                if (bounded.Length + count > MaximumBytes)
                    throw Unavailable("The DOCX body exceeds the extraction limit.");
                bounded.Write(buffer, 0, count);
            }
            bounded.Position = 0;
            using var xml = XmlReader.Create(bounded, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 100_000
            });
            var text = new StringBuilder();
            while (xml.Read())
            {
                if (xml.NodeType != XmlNodeType.Element) continue;
                if (xml.LocalName == "p" && text.Length > 0) text.Append('\n');
                if (xml.LocalName == "t") text.Append(xml.ReadElementContentAsString());
                if (text.Length > MaximumTextCharacters)
                    throw Unavailable("The extracted text exceeds 20,000 characters.");
            }
            return text.ToString();
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException)
        {
            throw Unavailable("The DOCX structure could not be read safely.");
        }
    }

    private static string ExtractPdf(byte[] bytes)
    {
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            throw Unavailable("The PDF header is invalid.");
        try
        {
            using var document = PdfDocument.Open(bytes);
            if (document.NumberOfPages is < 1 or > 25)
                throw Unavailable("PDF uploads may contain at most 25 pages.");
            var text = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                if (text.Length > 0) text.Append('\n');
                text.Append(ContentOrderTextExtractor.GetText(page));
                if (text.Length > MaximumTextCharacters)
                    throw Unavailable("The extracted text exceeds 20,000 characters.");
            }
            return text.ToString();
        }
        catch (EditorialException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            throw Unavailable("The PDF could not be read as text. Use a valid text-bearing PDF or a text document.");
        }
    }

    private static EditorialException Unavailable(string detail) => new(422, "extractionUnavailable", detail);
}
