using System.IO;

namespace Halcyon.Services;

/// <summary>
/// The file converter's shared part (Windows, Mac and Linux): where a converted copy goes, and carrying the original's
/// tags and cover over to it. The converting itself is the Windows encoders on Windows and VLC on Mac and Linux.
/// </summary>
public static class ConvertFiles
{
    /// <summary>
    /// Where the copy of <paramref name="source"/> goes: the chosen folder, or next to the original when there is none,
    /// under the same name with the new extension. A file already there (or the original itself) is never overwritten:
    /// the copy becomes "name (2)" instead.
    /// </summary>
    public static string Target(string source, string folder, string ext)
    {
        var dir = folder != "" ? folder : Path.GetDirectoryName(Path.GetFullPath(source))!;
        var name = Path.GetFileNameWithoutExtension(source);
        var path = Path.Combine(dir, name + ext);
        for (var n = 2; File.Exists(path) || File.Exists(Partial(path)) || Same(path, source); n++) path = Path.Combine(dir, $"{name} ({n}){ext}");
        return path;
    }

    /// <summary>The name a copy has while it is being written ("name.converting.mp3"): the extension stays, since the encoders go by it.</summary>
    public static string Partial(string target) =>
        Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".converting" + Path.GetExtension(target));

    static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies the tags (title, artist, album, track number, lyrics…) and the cover from the original to its copy. Returns whether it worked.</summary>
    public static bool CopyTags(string from, string to)
    {
        try
        {
            using var a = TagLib.File.Create(from);
            using var b = TagLib.File.Create(to);
            var s = a.Tag;
            var t = b.Tag;
            // field by field rather than TagLib's own CopyTo, which trips over fields some formats lack (M4A from a WAV)
            Set(s.Title, v => t.Title = v);
            Set(s.Performers, v => t.Performers = v);
            Set(s.AlbumArtists, v => t.AlbumArtists = v);
            Set(s.Album, v => t.Album = v);
            Set(s.Composers, v => t.Composers = v);
            Set(s.Genres, v => t.Genres = v);
            Set(s.Comment, v => t.Comment = v);
            Set(s.Lyrics, v => t.Lyrics = v);
            Set(s.Grouping, v => t.Grouping = v);
            Set(s.Conductor, v => t.Conductor = v);
            Set(s.Copyright, v => t.Copyright = v);
            Set(s.Year, v => t.Year = v);
            Set(s.Track, v => t.Track = v);
            Set(s.TrackCount, v => t.TrackCount = v);
            Set(s.Disc, v => t.Disc = v);
            Set(s.DiscCount, v => t.DiscCount = v);
            Set(s.BeatsPerMinute, v => t.BeatsPerMinute = v);
            Set(s.Pictures, v => t.Pictures = v);
            b.Save();
            return true;
        }
        catch { return false; }
    }

    static void Set(string? value, Action<string> set) { if (!string.IsNullOrEmpty(value)) try { set(value); } catch { } }
    static void Set(uint value, Action<uint> set) { if (value > 0) try { set(value); } catch { } }
    static void Set<T>(T[]? value, Action<T[]> set) { if (value is { Length: > 0 }) try { set(value); } catch { } }

    // ---------- FLAC from VLC ----------

    /// <summary>
    /// VLC writes FLAC without going back to put the song's length in the header (its stream info), so players can't
    /// tell how long it is. This works it out from the last frame (its number, and how many samples it holds) and
    /// writes it in. Returns whether the file now knows its length.
    /// </summary>
    public static bool FixFlacLength(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite);
        var head = new byte[42];
        if (fs.Read(head, 0, 42) < 42 || head[0] != 'f' || head[1] != 'L' || head[2] != 'a' || head[3] != 'C' || (head[4] & 0x7F) != 0) return false;
        const int info = 8;   // STREAMINFO's own bytes start after "fLaC" and the block's 4-byte header
        var maxBlock = (head[info + 2] << 8) | head[info + 3];
        ulong packed = 0;
        for (var i = 0; i < 8; i++) packed = (packed << 8) | head[info + 10 + i];
        if ((packed & 0xF_FFFF_FFFFUL) != 0) return true;   // already there
        // the last frame: search back from the end for a frame header whose checksum holds
        var tailLength = (int)Math.Min(fs.Length, 1 << 20);
        var tail = new byte[tailLength];
        fs.Position = fs.Length - tailLength;
        fs.ReadExactly(tail);
        for (var at = tailLength - 6; at >= 0; at--)
        {
            if (tail[at] != 0xFF || (tail[at + 1] & 0xFE) != 0xF8) continue;
            if (FrameSamples(tail, at, maxBlock) is not { } total) continue;
            packed = (packed & ~0xF_FFFF_FFFFUL) | (total & 0xF_FFFF_FFFFUL);
            var bytes = new byte[8];
            for (var i = 0; i < 8; i++) bytes[i] = (byte)(packed >> (56 - 8 * i));
            fs.Position = info + 10;
            fs.Write(bytes);
            return true;
        }
        return false;
    }

    /// <summary>For a frame header at <paramref name="at"/>: the number of samples up to the end of that frame, or null if it isn't a real header.</summary>
    static ulong? FrameSamples(byte[] b, int at, int maxBlock)
    {
        var variable = (b[at + 1] & 1) == 1;
        var p = at + 2;
        if (p + 2 > b.Length) return null;
        int blockCode = b[p] >> 4, rateCode = b[p] & 0xF;
        int channels = b[p + 1] >> 4, sizeCode = (b[p + 1] >> 1) & 7;
        if (blockCode == 0 || rateCode == 15 || channels > 10 || sizeCode == 3 || (b[p + 1] & 1) != 0) return null;
        p += 2;
        // the frame (or first sample's) number, in UTF-8's variable-length coding
        if (p >= b.Length) return null;
        int first = b[p++], extra = first < 0x80 ? 0 : first >= 0xFE ? 6 : first >= 0xFC ? 5 : first >= 0xF8 ? 4 : first >= 0xF0 ? 3 : first >= 0xE0 ? 2 : first >= 0xC0 ? 1 : -1;
        if (extra < 0 || p + extra > b.Length) return null;
        ulong number = extra == 0 ? (ulong)first : (ulong)(first & (0x3F >> extra));
        for (var i = 0; i < extra; i++)
        {
            if ((b[p] & 0xC0) != 0x80) return null;
            number = (number << 6) | (ulong)(b[p++] & 0x3F);
        }
        int block;
        if (blockCode == 1) block = 192;
        else if (blockCode <= 5) block = 576 << (blockCode - 2);
        else if (blockCode == 6) { if (p >= b.Length) return null; block = b[p++] + 1; }
        else if (blockCode == 7) { if (p + 1 >= b.Length) return null; block = ((b[p] << 8) | b[p + 1]) + 1; p += 2; }
        else block = 256 << (blockCode - 8);
        if (rateCode == 12) p += 1; else if (rateCode is 13 or 14) p += 2;
        if (p >= b.Length) return null;
        byte crc = 0;
        for (var i = at; i < p; i++)
        {
            crc ^= b[i];
            for (var k = 0; k < 8; k++) crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1);
        }
        if (crc != b[p]) return null;
        return variable ? number + (ulong)block : number * (ulong)maxBlock + (ulong)block;
    }

    /// <summary>Every file of these kinds in a folder and the folders inside it, in name order.</summary>
    public static IEnumerable<string> InFolder(string folder, ICollection<string> exts)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
        catch { yield break; }
        foreach (var f in files.Where(f => exts.Contains(Path.GetExtension(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) yield return f;
    }
}
