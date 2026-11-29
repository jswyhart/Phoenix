using System.IO;

namespace Halcyon.Services;

/// <summary>
/// Keeps an eye on the library's folders while Phoenix runs (Windows, Mac and Linux), so a song you download, rip,
/// convert or delete shows up (or goes) without restarting or rescanning by hand. Changes are gathered for a few
/// seconds after the last one (a folder being copied in is one rescan, not hundreds), then <c>rescan</c> runs.
/// </summary>
public static class FolderWatch
{
    static readonly object Gate = new();
    static readonly List<FileSystemWatcher> Watchers = new();
    static Timer? _quiet;
    static Func<Task>? _rescan;
    static bool _running, _again;
    static string _watching = "";

    /// <summary>How long it waits after the last change before rescanning.</summary>
    public static TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>How many times it has rescanned because something changed (for the self-test).</summary>
    public static int Rescans { get; private set; }

    /// <summary>The folders being watched right now.</summary>
    public static IReadOnlyList<string> Watching { get { lock (Gate) return Watchers.Select(w => w.Path).ToList(); } }

    /// <summary>Watches these folders (and the folders inside them), replacing any watched before. Safe to call again whenever the folders change.</summary>
    public static void Watch(IEnumerable<string> folders, Func<Task> rescan)
    {
        var list = folders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.TrimEnd('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join("\n", list);
        lock (Gate)
        {
            _rescan = rescan;
            if (key == _watching) return;
            _watching = key;
            foreach (var w in Watchers) w.Dispose();
            Watchers.Clear();
            // a folder inside another one already watched needs no watcher of its own
            foreach (var f in list.Where(f => !list.Any(o => o != f && f.StartsWith(o + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
            {
                try
                {
                    var w = new FileSystemWatcher(f)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        InternalBufferSize = 64 * 1024,
                    };
                    w.Created += (_, e) => Changed(e.FullPath);
                    w.Deleted += (_, e) => Changed(e.FullPath);
                    w.Changed += (_, e) => Changed(e.FullPath);
                    w.Renamed += (_, e) => { Changed(e.OldFullPath); Changed(e.FullPath); };
                    w.Error += (_, _) => Changed("");   // too much at once: just rescan
                    w.EnableRaisingEvents = true;
                    Watchers.Add(w);
                }
                catch (Exception ex) { AppLog.Warn($"can't watch {f} for changes: {ex.Message}"); }
            }
        }
    }

    /// <summary>Stops watching.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            foreach (var w in Watchers) w.Dispose();
            Watchers.Clear();
            _watching = "";
            _quiet?.Dispose();
            _quiet = null;
        }
    }

    /// <summary>Files that are only on their way (being written, downloaded or converted) don't count until they're done.</summary>
    public static bool Ignored(string path)
    {
        var name = Path.GetFileName(path);
        if (name == "") return false;
        if (name.StartsWith('.') || name.StartsWith('~') || name.Contains(".converting.", StringComparison.OrdinalIgnoreCase)) return true;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is ".tmp" or ".part" or ".crdownload" or ".download" or ".partial" or ".db" or ".ini" or ".lrc" or ".nfo";
    }

    static void Changed(string path)
    {
        if (path != "" && Ignored(path)) return;
        lock (Gate)
        {
            _quiet ??= new Timer(_ => _ = FireAsync());
            _quiet.Change(Settle, Timeout.InfiniteTimeSpan);
        }
    }

    static async Task FireAsync()
    {
        Func<Task>? rescan;
        lock (Gate)
        {
            if (_running) { _again = true; return; }   // one at a time; another follows if more changed meanwhile
            _running = true;
            rescan = _rescan;
        }
        try
        {
            if (rescan != null) { Rescans++; await rescan(); }
        }
        catch (Exception ex) { AppLog.Warn("rescanning after a change failed: " + ex.Message); }
        finally
        {
            bool again;
            lock (Gate) { _running = false; again = _again; _again = false; }
            if (again) Changed("");
        }
    }
}
