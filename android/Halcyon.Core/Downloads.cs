using System.Collections.Concurrent;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Halcyon.Core;

namespace Halcyon.Services;

/// <summary>A song from a server that is kept on this device. Its names are kept too, so it can still be listed once the song has left the collection.</summary>
public class Download
{
    public string Source = "", SourceId = "", File = "", Art = "", Title = "", Artist = "", Album = "";
    public long Bytes, Added;
}

/// <summary>
/// Songs from a Plex or Jellyfin server kept on this device, so they play from the copy here instead of being
/// streamed. Files live in "downloads" in the app's own data folder. A song counts as downloaded only once its whole
/// file has arrived: it is written under another name (".part") and only then renamed and recorded, so a
/// half-finished download is never played. What is still waiting is remembered too, and carries on at the next start.
/// </summary>
public class Downloads
{
    readonly Database _db;
    readonly Library _lib;
    readonly object _gate = new();
    readonly ConcurrentDictionary<string, Download> _done = new();
    readonly List<Track> _queue = new();
    readonly HashSet<string> _waiting = new();   // the keys of the songs in the queue, and of the one in progress
    bool _dropCurrent;                           // the song in progress was cancelled by hand: it is not put back
    readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
    Track? _current;
    CancellationTokenSource? _stop;
    bool _running;
    long _got, _total;
    int _finished, _batch;
    Dictionary<string, string>? _artByUrl;

    /// <summary>Whether the device is on Wi-Fi (or a cable) right now; set by the host. Tests are always "on Wi-Fi".</summary>
    public Func<bool> OnWifi = () => true;
    /// <summary>Asked for each address before it is fetched; a test points this at a pretend server.</summary>
    public Func<Track, Task<string>>? AddressOf;

    /// <summary>Raised when what is downloaded, waiting or in progress changes. May be raised on any thread.</summary>
    public event Action? Changed;
    /// <summary>Raised about once a second while a song is arriving (how far it has got). May be raised on any thread.</summary>
    public event Action? Progressed;

    /// <summary>Why downloading has stopped with songs still waiting ("" while it is going, or nothing waits).</summary>
    public string Paused { get; private set; } = "";
    /// <summary>The last song that could not be downloaded, and why ("" if none since the queue last started).</summary>
    public string LastError { get; private set; } = "";

    public string Folder => Path.Combine(AppPaths.DataDir, "downloads");
    string ArtFolder => Path.Combine(Folder, "art");

    public Downloads(Database db, Library lib)
    {
        _db = db;
        _lib = lib;
        db.Exec("""
            CREATE TABLE IF NOT EXISTS downloads(Source TEXT NOT NULL, SourceId TEXT NOT NULL, File TEXT, Art TEXT, Bytes INT, Added INT,
                Title TEXT, Artist TEXT, Album TEXT, PRIMARY KEY(Source,SourceId));
            CREATE TABLE IF NOT EXISTS download_queue(Source TEXT NOT NULL, SourceId TEXT NOT NULL, PRIMARY KEY(Source,SourceId));
            """);
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(ArtFolder);
        static string S(Microsoft.Data.Sqlite.SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        foreach (var d in db.Query("SELECT Source,SourceId,File,Art,Bytes,Added,Title,Artist,Album FROM downloads", r => new Download
                 {
                     Source = S(r, 0), SourceId = S(r, 1), File = S(r, 2), Art = S(r, 3), Bytes = r.IsDBNull(4) ? 0 : r.GetInt64(4),
                     Added = r.IsDBNull(5) ? 0 : r.GetInt64(5), Title = S(r, 6), Artist = S(r, 7), Album = S(r, 8)
                 }))
        {
            // a file that has gone (storage cleared, a backup restored on another phone) is no longer a download
            if (File.Exists(PathOf(d))) _done[Key(d.Source, d.SourceId)] = d;
            else db.Exec("DELETE FROM downloads WHERE Source=$p0 AND SourceId=$p1", d.Source, d.SourceId);
        }
        Tidy();
        // what was still waiting when the app last closed
        var waiting = db.Query("SELECT Source,SourceId FROM download_queue ORDER BY rowid", r => Key(S(r, 0), S(r, 1))).ToHashSet();
        if (waiting.Count > 0)
            _queue.AddRange(lib.Tracks.Where(t => CanDownload(t) && waiting.Contains(Key(t)) && !_done.ContainsKey(Key(t))));
        foreach (var t in _queue) _waiting.Add(Key(t));
        _batch = _queue.Count;
        lib.Changed += () => { lock (_gate) _artByUrl = null; };
    }

    /// <summary>Removes anything in the folder that is not a finished, recorded download: files cut short, and leftovers.</summary>
    void Tidy()
    {
        try
        {
            var keep = _done.Values.Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
                if (!keep.Contains(f) && !f.StartsWith(ArtFolder, StringComparison.OrdinalIgnoreCase)) File.Delete(f);
            var art = _done.Values.Where(d => d.Art != "").Select(d => Path.Combine(ArtFolder, d.Art)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(ArtFolder)) if (!art.Contains(f)) File.Delete(f);
        }
        catch { }
    }

    static string Key(string source, string sourceId) => source + "\u001f" + sourceId;
    static string Key(Track t) => Key(t.Source, t.SourceId);
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();
    string PathOf(Download d) => Path.Combine(Folder, d.Source, d.File);

    // ---------- what is downloaded ----------

    /// <summary>Only songs on a Plex or Jellyfin server can be downloaded (a paired PC's songs are copied by sync instead).</summary>
    public static bool CanDownload(Track t) => t.Source is "plex" or "jellyfin";

    public bool IsDownloaded(Track t) => CanDownload(t) && _done.ContainsKey(Key(t));

    /// <summary>The song's file on this device, or null when it has not been downloaded (or the file has gone).</summary>
    public string? FileFor(Track t)
    {
        if (!CanDownload(t) || !_done.TryGetValue(Key(t), out var d)) return null;
        var file = PathOf(d);
        return File.Exists(file) ? file : null;
    }

    /// <summary>The song is waiting to be downloaded, or is being downloaded now.</summary>
    public bool IsWaiting(Track t)
    {
        lock (_gate) return _waiting.Count > 0 && _waiting.Contains(Key(t));
    }

    /// <summary>"" (none of them), "downloaded", "3 of 12 downloaded" or "downloading": how much of a list of songs is on this device.</summary>
    public string Mark(IReadOnlyCollection<Track> tracks)
    {
        if (_done.IsEmpty && !Active) return "";
        int can = 0, have = 0;
        var waiting = false;
        foreach (var t in tracks)
        {
            if (!CanDownload(t)) continue;
            can++;
            if (IsDownloaded(t)) have++; else if (!waiting && IsWaiting(t)) waiting = true;
        }
        // songs that are waiting for Wi-Fi (or for the server) are not "downloading"
        var doing = Paused != "" && Current == null ? (Paused == "waiting for Wi-Fi" ? "waiting for Wi-Fi" : "waiting to download") : "downloading";
        return can == 0 ? "" : waiting ? (have > 0 ? $"{doing}  ·  {have} of {can} downloaded" : doing)
            : have == can ? "downloaded" : have > 0 ? $"{have} of {can} downloaded" : "";
    }

    public List<Download> All => _done.Values.OrderBy(d => d.Artist, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Album, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Added).ToList();
    public int Count => _done.Count;
    public long Bytes => _done.Values.Sum(d => d.Bytes);

    /// <summary>The song of the collection a download belongs to, or null when the song is no longer there.</summary>
    public Track? TrackOf(Download d) => _lib.Tracks.FirstOrDefault(t => t.Source == d.Source && t.SourceId == d.SourceId);

    /// <summary>A size in words: "640 KB", "85 MB", "1.4 GB".</summary>
    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : $"{Math.Max(bytes > 0 ? 1 : 0, bytes >> 10)} KB";

    // ---------- cover art ----------

    /// <summary>The cover kept with a download, for the picture a song or album shows (its address on the server); null when there is none.</summary>
    public string? ArtFor(string url)
    {
        if (_done.IsEmpty || url == "") return null;
        Dictionary<string, string> map;
        lock (_gate)
        {
            if (_artByUrl == null)
            {
                _artByUrl = new();
                foreach (var t in _lib.Tracks)
                    if (CanDownload(t) && t.ArtPath != "" && _done.TryGetValue(Key(t), out var d) && d.Art != "")
                        _artByUrl[t.ArtPath] = Path.Combine(ArtFolder, d.Art);
            }
            map = _artByUrl;
        }
        return map.TryGetValue(url, out var file) && File.Exists(file) ? file : null;
    }

    // ---------- the queue ----------

    public bool Active { get { lock (_gate) return _current != null || _queue.Count > 0; } }
    public Track? Current { get { lock (_gate) return _current; } }
    public List<Track> Waiting { get { lock (_gate) return _queue.ToList(); } }
    /// <summary>How far the song being downloaded has got: bytes so far, and its size (0 when the server doesn't say).</summary>
    public (long Got, long Total) Progress => (Interlocked.Read(ref _got), Interlocked.Read(ref _total));

    /// <summary>One line on what is happening: "downloading 3 of 12: Title (45%)…", "12 songs waiting for Wi-Fi", or "".</summary>
    public string StatusText
    {
        get
        {
            Track? cur; int left;
            lock (_gate) { cur = _current; left = _queue.Count; }
            if (cur != null)
            {
                var (got, total) = Progress;
                var how = total > 0 ? $" ({got * 100 / total}%)" : got > 0 ? $" ({Size(got)})" : "";
                return $"downloading {_finished + 1} of {Math.Max(_batch, _finished + 1)}: {cur.Title}{how}…";
            }
            return left == 0 ? "" : Paused != "" ? $"{Fmt.Plural(left, "song")} to download  ·  {Paused}" : $"{Fmt.Plural(left, "song")} waiting to download";
        }
    }

    /// <summary>Adds songs to the download queue. Returns how many were added (ones already here or waiting are skipped).</summary>
    public int Add(IEnumerable<Track> tracks)
    {
        var added = new List<Track>();
        lock (_gate)
        {
            foreach (var t in tracks)
                if (CanDownload(t) && !_done.ContainsKey(Key(t)) && _waiting.Add(Key(t))) { _queue.Add(t); added.Add(t); }
            _batch += added.Count;
        }
        if (added.Count == 0) return 0;
        _db.Batch(() => { foreach (var t in added) _db.Exec("INSERT OR IGNORE INTO download_queue(Source,SourceId) VALUES($p0,$p1)", t.Source, t.SourceId); });
        Changed?.Invoke();
        Kick();
        return added.Count;
    }

    /// <summary>Stops downloading these songs: the ones waiting are forgotten, and the one in progress is stopped and thrown away.</summary>
    public void Cancel(IEnumerable<Track> tracks)
    {
        var keys = tracks.Select(Key).ToHashSet();
        lock (_gate)
        {
            _batch = Math.Max(_finished, _batch - _queue.RemoveAll(t => keys.Contains(Key(t))));
            if (_current != null && keys.Contains(Key(_current))) { _dropCurrent = true; _stop?.Cancel(); }
            _waiting.RemoveWhere(k => keys.Contains(k) && (_current == null || k != Key(_current)));
        }
        _db.Batch(() => { foreach (var k in keys) { var p = k.Split('\u001f'); _db.Exec("DELETE FROM download_queue WHERE Source=$p0 AND SourceId=$p1", p[0], p[1]); } });
        Changed?.Invoke();
    }

    /// <summary>Stops every download that is waiting or in progress. What has been downloaded stays.</summary>
    public void CancelAll()
    {
        lock (_gate)
        {
            _queue.Clear();
            _waiting.Clear();
            if (_current != null) { _waiting.Add(Key(_current)); _dropCurrent = true; }
            _stop?.Cancel();
            _batch = _finished = 0;
        }
        _db.Exec("DELETE FROM download_queue");
        Paused = "";
        App.SetStatus("");
        Changed?.Invoke();
    }

    /// <summary>
    /// Starts (or carries on) downloading what is waiting, if it may: called when songs are added, at start, when the
    /// network changes and when the Wi-Fi setting changes. Leaving Wi-Fi with "Wi-Fi only" on stops the song in
    /// progress; it starts again from its beginning once Wi-Fi is back.
    /// </summary>
    public void Kick()
    {
        var allowed = !App.Settings.DownloadWifiOnly || OnWifi();
        lock (_gate)
        {
            if (!allowed) { if (_current != null) _stop?.Cancel(); else if (_queue.Count > 0 && !_running) SetPaused("waiting for Wi-Fi"); return; }
            if (_running || _queue.Count == 0) return;
            _running = true;
        }
        Paused = "";
        _ = Task.Run(RunAsync);
    }

    void SetPaused(string why)
    {
        if (Paused == why) return;
        Paused = why;
        _ = Task.Run(() => { App.SetStatus(why == "" ? "" : StatusText); Changed?.Invoke(); });
    }

    void Failed(string what)
    {
        LastError = what;
        AppLog.Warn("downloads: " + what);
    }

    async Task RunAsync()
    {
        LastError = "";
        var done = 0;
        try
        {
            while (true)
            {
                Track t;
                CancellationTokenSource stop;
                lock (_gate)
                {
                    if (_queue.Count == 0) break;
                    if (App.Settings.DownloadWifiOnly && !OnWifi()) { Paused = "waiting for Wi-Fi"; break; }
                    t = _queue[0];
                    _queue.RemoveAt(0);
                    _current = t;
                    _dropCurrent = false;
                    _stop = stop = new CancellationTokenSource();
                    Interlocked.Exchange(ref _got, 0);
                    Interlocked.Exchange(ref _total, 0);
                }
                Changed?.Invoke();
                App.SetStatus(StatusText);
                bool requeue = false, front = false;
                try
                {
                    await FetchAsync(t, stop.Token);
                    done++;
                    _db.Exec("DELETE FROM download_queue WHERE Source=$p0 AND SourceId=$p1", t.Source, t.SourceId);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    // stopped by hand (it is no longer wanted), or because Wi-Fi went (it waits its turn again, first in line)
                    lock (_gate) requeue = !_dropCurrent;
                    front = true;
                }
                catch (HttpRequestException ex) when (ex.StatusCode is { } code && (int)code is not (401 or 403))
                {
                    // the server answered, but not with the song (it has gone from the server, say): this one is given up on
                    Failed($"couldn't download \"{t.Title}\": the server answered {(int)code}");
                    _db.Exec("DELETE FROM download_queue WHERE Source=$p0 AND SourceId=$p1", t.Source, t.SourceId);
                }
                catch (Exception ex)
                {
                    // the server or the network is away: everything stays waiting, rather than failing song after song
                    var refused = ex is HttpRequestException { StatusCode: not null };
                    Failed($"couldn't download \"{t.Title}\": {(ex is OperationCanceledException ? "the server stopped answering" : ex.Message)}");
                    if (t.Source == "plex") App.Plex.Doubt();
                    requeue = true;
                    Paused = refused ? "the server refused the sign-in" : "the server can't be reached";
                }
                finally
                {
                    lock (_gate)
                    {
                        _current = null;
                        _stop = null;
                        Interlocked.Exchange(ref _got, 0);
                        Interlocked.Exchange(ref _total, 0);
                        if (!requeue) { _waiting.Remove(Key(t)); _finished++; }
                        else if (front) _queue.Insert(0, t);
                        else _queue.Add(t);   // the next try starts with another song
                    }
                    stop.Dispose();
                }
                Changed?.Invoke();
                if (Paused != "") break;
            }
        }
        finally
        {
            bool left;
            lock (_gate) { _running = false; left = _queue.Count > 0; if (!left) _batch = _finished = 0; }
            App.SetStatus(left ? StatusText : LastError != "" ? LastError : done > 0 ? $"{Fmt.Plural(done, "song")} downloaded" : "");
            Changed?.Invoke();
            if (left && Paused == "") Kick();   // songs were added just as the last one finished
        }
    }

    static string Ext(Track t, string contentType)
    {
        if (t.Source == "plex")
        {
            var ext = Path.GetExtension(t.Location.Split('?')[0]).ToLowerInvariant();
            if (ext.Length is > 1 and <= 6) return ext;
        }
        else if (!JellyfinClient.IsDirect(t.Location)) return ".mp3";   // the server converts it to MP3
        return contentType.Split(';')[0].Trim().ToLowerInvariant() switch
        {
            "audio/mpeg" or "audio/mp3" => ".mp3", "audio/flac" or "audio/x-flac" => ".flac", "audio/mp4" or "audio/x-m4a" or "audio/m4a" => ".m4a",
            "audio/aac" => ".aac", "audio/ogg" or "application/ogg" => ".ogg", "audio/opus" => ".opus", "audio/wav" or "audio/x-wav" or "audio/wave" => ".wav",
            "audio/webm" => ".webm", "audio/x-matroska" => ".mka", _ => ".audio"
        };
    }

    async Task<string> AddressAsync(Track t) => AddressOf != null ? await AddressOf(t)
        : t.Source == "plex" ? await App.Plex.ResolveAsync(t.Location) : App.Jellyfin.DownloadUrl(t.Location);

    async Task FetchAsync(Track t, CancellationToken stop)
    {
        var dir = Path.Combine(Folder, t.Source);
        Directory.CreateDirectory(dir);
        var name = Hash(t.SourceId);
        var part = Path.Combine(dir, name + ".part");
        try
        {
            // each wait for the server is given a minute; a download that stalls is given up on, not left hanging
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
            patience.CancelAfter(TimeSpan.FromSeconds(60));
            using var res = await _http.GetAsync(await AddressAsync(t), HttpCompletionOption.ResponseHeadersRead, patience.Token);
            res.EnsureSuccessStatusCode();
            var length = res.Content.Headers.ContentLength ?? 0;
            Interlocked.Exchange(ref _total, length);
            long got = 0, told = 0;
            await using (var from = await res.Content.ReadAsStreamAsync(patience.Token))
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buffer = new byte[1 << 16];
                while (true)
                {
                    patience.CancelAfter(TimeSpan.FromSeconds(60));
                    var n = await from.ReadAsync(buffer, patience.Token);
                    if (n == 0) break;
                    await to.WriteAsync(buffer.AsMemory(0, n), patience.Token);
                    got += n;
                    Interlocked.Exchange(ref _got, got);
                    if (Environment.TickCount64 - told > 1000) { told = Environment.TickCount64; App.SetStatus(StatusText); Progressed?.Invoke(); }
                }
            }
            if (got == 0) throw new IOException("the server sent nothing");
            if (length > 0 && got != length) throw new IOException("the download was cut short");
            stop.ThrowIfCancellationRequested();

            var file = name + Ext(t, res.Content.Headers.ContentType?.ToString() ?? "");
            var d = new Download { Source = t.Source, SourceId = t.SourceId, File = file, Bytes = got, Added = Fmt.Now, Title = t.Title, Artist = t.AlbumArtist, Album = t.Album };
            d.Art = await FetchArtAsync(t, stop);
            // only now, whole, does it get its real name and its place in the list of downloads
            File.Move(part, Path.Combine(dir, file), true);
            _db.Exec("INSERT OR REPLACE INTO downloads(Source,SourceId,File,Art,Bytes,Added,Title,Artist,Album) VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8)",
                d.Source, d.SourceId, d.File, d.Art, d.Bytes, d.Added, d.Title, d.Artist, d.Album);
            _done[Key(t)] = d;
            lock (_gate) _artByUrl = null;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
        }
    }

    /// <summary>Keeps the song's cover with it (one file per album). Returns its name, or "" when there is none to keep or it couldn't be fetched.</summary>
    async Task<string> FetchArtAsync(Track t, CancellationToken stop)
    {
        var url = t.ArtPath;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "";   // none, or a cover of your own already on this device
        var name = Hash(t.Source + "|" + (t.GroupId != "" ? t.GroupId : t.SourceId)) + ".img";
        var file = Path.Combine(ArtFolder, name);
        if (File.Exists(file) && new FileInfo(file).Length > 0) return name;
        try
        {
            // a Plex picture's address was written down at the last sync; the server may be reached another way now
            var at = url.IndexOf("/photo/:/transcode", StringComparison.Ordinal);
            if (t.Source == "plex" && at > 0 && App.Settings.PlexUrl != "") url = App.Settings.PlexUrl + url[at..];
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
            patience.CancelAfter(TimeSpan.FromSeconds(30));
            var bytes = await _http.GetByteArrayAsync(url, patience.Token);
            if (bytes.Length == 0) return "";
            await File.WriteAllBytesAsync(file + ".tmp", bytes, stop);
            File.Move(file + ".tmp", file, true);
            return name;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            try { File.Delete(file + ".tmp"); } catch { }
            return "";
        }
    }

    // ---------- removing ----------

    /// <summary>Removes downloaded copies from this device (the songs stay in the collection, and stream again). Returns how many were removed.</summary>
    public int Remove(IEnumerable<Track> tracks) => Remove(tracks.Where(CanDownload).Select(t => _done.GetValueOrDefault(Key(t))).Where(d => d != null).Select(d => d!).ToList());

    public int Remove(IReadOnlyCollection<Download> downloads)
    {
        var n = 0;
        foreach (var d in downloads)
        {
            if (!_done.TryRemove(Key(d.Source, d.SourceId), out _)) continue;
            try { File.Delete(PathOf(d)); } catch { }
            _db.Exec("DELETE FROM downloads WHERE Source=$p0 AND SourceId=$p1", d.Source, d.SourceId);
            n++;
        }
        if (n == 0) return 0;
        // a cover no remaining download uses goes too
        var used = _done.Values.Select(d => d.Art).ToHashSet();
        foreach (var art in downloads.Select(d => d.Art).Where(a => a != "" && !used.Contains(a)).Distinct())
            try { File.Delete(Path.Combine(ArtFolder, art)); } catch { }
        lock (_gate) _artByUrl = null;
        Changed?.Invoke();
        return n;
    }

    public int RemoveAll() => Remove(_done.Values.ToList());
}
