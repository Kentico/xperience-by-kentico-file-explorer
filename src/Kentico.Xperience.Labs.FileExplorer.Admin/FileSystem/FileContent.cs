using System.Text;

using Kentico.Xperience.Labs.FileExplorer.Configuration;

namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// How the viewer shows a file. Decided by extension; text is also checked for NUL bytes when read.
/// </summary>
public static class FileContentKinds
{
    public const string TEXT = "text";
    public const string IMAGE = "image";

    /// <summary>
    /// No viewer: metadata only.
    /// </summary>
    public const string NONE = "none";

    public static IReadOnlySet<string> TextExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".cs", ".cshtml", ".razor", ".js", ".ts", ".css", ".xml", ".config",
        ".md", ".txt", ".log", ".csv", ".yml", ".yaml", ".html",
    };

    /// <summary>
    /// Previewed image extensions and their media types.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ImageMediaTypes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".svg"] = "image/svg+xml",
        [".webp"] = "image/webp",
    };

    public static string Classify(string fileName)
    {
        string extension = Path.GetExtension(fileName);
        if (TextExtensions.Contains(extension))
        {
            return TEXT;
        }

        return ImageMediaTypes.ContainsKey(extension) ? IMAGE : NONE;
    }
}

/// <summary>
/// Content limits clamped to sane ranges.
/// </summary>
public sealed record FileContentLimitsSnapshot(int MaxTextBytes, int MaxTextLines, int MaxImageBytes)
{
    public const int MAX_TEXT_BYTES = 10 * 1024 * 1024;
    public const int MAX_TEXT_LINES = 100_000;
    public const int MAX_IMAGE_BYTES = 20 * 1024 * 1024;

    public static FileContentLimitsSnapshot From(FileExplorerContentLimits? limits)
    {
        var value = limits ?? new FileExplorerContentLimits();
        return new(
            Math.Clamp(value.MaxTextBytes, 1024, MAX_TEXT_BYTES),
            Math.Clamp(value.MaxTextLines, 1, MAX_TEXT_LINES),
            Math.Clamp(value.MaxImageBytes, 1024, MAX_IMAGE_BYTES));
    }
}

/// <summary>
/// Why text was cut short. Null when the whole file was returned.
/// </summary>
public static class TruncationReasons
{
    public const string SIZE = "size";
    public const string LINES = "lines";
}

/// <summary>
/// Decoded text of a file, possibly truncated.
/// </summary>
public sealed record TextReadResult(string Text, int LineCount, long BytesRead, bool IsBinary, string Encoding, string? TruncatedBy);

/// <summary>
/// Bounded stream reads for the viewer. Never reads more than the limit (+1 byte to detect truncation).
/// </summary>
public static class FileContentReader
{
    /// <summary>
    /// Bytes checked for NUL characters to detect binary files.
    /// </summary>
    public const int BINARY_SNIFF_BYTES = 8 * 1024;

    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> + 1 bytes. <paramref name="exceeded"/> is true when the stream had more than <paramref name="maxBytes"/>.
    /// </summary>
    public static byte[] ReadBounded(Stream stream, int maxBytes, out bool exceeded)
    {
        byte[] buffer = new byte[maxBytes + 1];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        exceeded = total > maxBytes;
        return buffer[..Math.Min(total, maxBytes)];
    }

    /// <summary>
    /// Reads text: UTF-8 by default, BOM detection (UTF-8, UTF-16 LE/BE), NUL sniff for binary files, then byte and line limits.
    /// </summary>
    public static TextReadResult ReadText(Stream stream, FileContentLimitsSnapshot limits)
    {
        byte[] bytes = ReadBounded(stream, limits.MaxTextBytes, out bool sizeExceeded);
        var (encoding, bomLength, label) = DetectEncoding(bytes);

        // UTF-16 text has NUL bytes by design: only sniff single-byte / UTF-8 content.
        if (bomLength == 0 || encoding is UTF8Encoding)
        {
            int sniff = Math.Min(bytes.Length, BINARY_SNIFF_BYTES);
            if (Array.IndexOf(bytes, (byte)0, 0, sniff) >= 0)
            {
                return new TextReadResult("", 0, bytes.Length, true, label, null);
            }
        }

        // Truncated input may end inside a multi-byte character: do not flush the decoder, so no replacement char is added.
        var decoder = encoding.GetDecoder();
        int length = bytes.Length - bomLength;
        char[] chars = new char[encoding.GetMaxCharCount(length)];
        int charCount = decoder.GetChars(bytes, bomLength, length, chars, 0, flush: !sizeExceeded);
        string text = new(chars, 0, charCount);

        string? truncatedBy = sizeExceeded ? TruncationReasons.SIZE : null;
        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
            {
                continue;
            }

            if (lines == limits.MaxTextLines)
            {
                // A final line break after the last allowed line is not a truncation.
                if (i < text.Length - 1)
                {
                    text = text[..i];
                    truncatedBy = TruncationReasons.LINES;
                }

                break;
            }

            lines++;
        }

        if (text.Length == 0)
        {
            lines = 0;
        }

        return new TextReadResult(text, lines, bytes.Length, false, label, truncatedBy);
    }

    private static (Encoding Encoding, int BomLength, string Label) DetectEncoding(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (new UTF8Encoding(false, false), 3, "UTF-8 (BOM)");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (new UnicodeEncoding(false, false, false), 2, "UTF-16 LE");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (new UnicodeEncoding(true, false, false), 2, "UTF-16 BE");
        }

        return (new UTF8Encoding(false, false), 0, "UTF-8");
    }
}

/// <summary>
/// The user a read, download or delete runs for. Permission flags are evaluated by the page on every command.
/// </summary>
/// <param name="UserID">User ID, for the audit event.</param>
/// <param name="UserName">User name, for the audit event.</param>
/// <param name="CanViewSensitive">Has View sensitive contents.</param>
/// <param name="CanDelete">Has Delete files.</param>
public sealed record FileExplorerUser(int UserID, string UserName, bool CanViewSensitive, bool CanDelete = false);

public sealed record FileContentDto(
    string RootId,
    string Path,
    string Name,
    string Kind,
    long? FileSize,
    long BytesReturned,
    bool Truncated,
    string? TruncatedBy,
    string? Text,
    int? LineCount,
    string? Encoding,
    string? MediaType,
    string? Base64);

public sealed record FileContentResult(FileContentDto? Content, long ElapsedMs, FileExplorerError? Error);
