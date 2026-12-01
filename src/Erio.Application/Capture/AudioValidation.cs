using System.Buffers.Binary;

namespace Erio.Application.Capture;

public static class AudioValidation
{
    public const int MaximumBytes = 20 * 1024 * 1024;
    public const long MaximumRequestBytes = MaximumBytes + 65536L;

    public static async Task<MemoryStream> ReadAsync(Stream source, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        try
        {
            var chunk = new byte[8192];
            int read;
            while ((read = await source.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaximumBytes)
                    throw EditorialException.Invalid("Audio files must be between 12 bytes and 20 MiB.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
            }
            if (buffer.Length < 12)
                throw EditorialException.Invalid("Audio files must be between 12 bytes and 20 MiB.");
            buffer.Position = 0;
            return buffer;
        }
        catch { buffer.Dispose(); throw; }
    }

    public static string Validate(ReadOnlySpan<byte> bytes, string? contentType)
    {
        if (bytes.Length is < 12 or > MaximumBytes)
            throw EditorialException.Invalid("Audio files must be between 12 bytes and 20 MiB.");
        var mime = contentType?.Split(';', 2)[0].Trim().ToLowerInvariant();
        var kind = mime switch
        {
            "audio/wav" or "audio/x-wav" or "audio/wave" => "wav",
            "audio/webm" or "video/webm" => "webm",
            "audio/ogg" or "application/ogg" => "ogg",
            "audio/mpeg" => "mp3",
            "audio/mp4" or "video/mp4" => "mp4",
            "audio/flac" => "flac",
            _ => throw EditorialException.Invalid("Select WAV, WEBM, OGG, MP3, MP4 or FLAC audio with a matching MIME type.")
        };
        var valid = kind switch
        {
            "wav" => bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WAVE"u8) &&
                     BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4, 4)) >= 4,
            "webm" => bytes[..4].SequenceEqual(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }),
            "ogg" => bytes[..4].SequenceEqual("OggS"u8) && bytes[4] == 0,
            "mp3" => bytes[..3].SequenceEqual("ID3"u8) ||
                     (bytes[0] == 0xff && (bytes[1] & 0xe0) == 0xe0 && (bytes[1] & 6) != 0 && (bytes[2] & 0xf0) is not (0 or 0xf0)),
            "mp4" => bytes.Slice(4, 4).SequenceEqual("ftyp"u8) &&
                     BinaryPrimitives.ReadUInt32BigEndian(bytes[..4]) >= 12,
            "flac" => bytes[..4].SequenceEqual("fLaC"u8),
            _ => false
        };
        if (!valid) throw EditorialException.Invalid("The actual audio header does not match the selected MIME type.");
        return mime!;
    }

    public static string FileName(string? name)
    {
        var file = Path.GetFileName((name ?? "recording").Replace('\\', '/'));
        if (file.Length == 0) file = "recording";
        Validation.Text(file, "fileName", 200);
        return file;
    }
}
