using System.IO;

namespace Halcyon.Services;

/// <summary>
/// Serving the collection's files over the home network so another device can play them as they arrive (streaming):
/// each file goes out with its real media type, and in pieces when a player asks for part of it (an HTTP range), so
/// it can start quickly and jump to any point in a song. Shared by the Windows app and the Mac/Linux helper.
/// </summary>
public static class MediaServe
{
    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mpeg", [".m4a"] = "audio/mp4", [".m4b"] = "audio/mp4", [".aac"] = "audio/aac", [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg", [".oga"] = "audio/ogg", [".opus"] = "audio/ogg", [".wav"] = "audio/wav", [".wma"] = "audio/x-ms-wma",
        [".aif"] = "audio/aiff", [".aiff"] = "audio/aiff", [".alac"] = "audio/mp4",
        [".mp4"] = "video/mp4", [".m4v"] = "video/mp4", [".mkv"] = "video/x-matroska", [".webm"] = "video/webm", [".mov"] = "video/quicktime",
        [".avi"] = "video/x-msvideo", [".wmv"] = "video/x-ms-wmv",
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp", [".gif"] = "image/gif", [".bmp"] = "image/bmp",
    };

    public static string TypeOf(string path) => Types.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");

    /// <summary>
    /// The part of a file of <paramref name="length"/> bytes a "Range: bytes=…" header asks for, or null for all of it
    /// (no header, or one that can't be met).
    /// </summary>
    public static (long Start, long End)? Range(string? header, long length)
    {
        if (string.IsNullOrEmpty(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || length <= 0) return null;
        var spec = header[6..].Split(',')[0].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0) return null;
        var a = spec[..dash].Trim();
        var b = spec[(dash + 1)..].Trim();
        long start, end;
        if (a == "")
        {
            // the last N bytes
            if (!long.TryParse(b, out var tail) || tail <= 0) return null;
            start = Math.Max(0, length - tail); end = length - 1;
        }
        else
        {
            if (!long.TryParse(a, out start)) return null;
            end = b == "" ? length - 1 : long.TryParse(b, out var e) ? Math.Min(e, length - 1) : -1;
        }
        return start >= 0 && start < length && end >= start ? (start, end) : null;
    }

    /// <summary>A value from the part of an address after "?" ("k" in "?k=…&amp;x=1").</summary>
    public static string Query(string query, string name)
    {
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq > 0 && part[..eq] == name) return Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        return "";
    }
}
