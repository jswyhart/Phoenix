using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using Halcyon.Core;

namespace Halcyon.Services;

/// <summary>
/// Lets the Halcyon phone app copy music from this PC over the local network. The PC is the master collection:
/// the phone reads the list of local songs and playlists, downloads the files it wants, and likes are merged
/// both ways (the most recent change wins). Every request must carry the pairing code shown in settings.
/// A tiny HTTP server on a plain TCP socket (HttpListener would need administrator rights to listen on the LAN),
/// plus a UDP responder so the phone can find the PC without typing its address.
/// </summary>
public class SyncServer
{
    public const int DefaultPort = 47800;
    /// <summary>
    /// The port listened on: 47800, which the phone app looks for. The self-test lets the system pick a free one on this
    /// computer only, so it can't collide with a running copy; PHOENIX_SYNC_PORT picks another for trying a test build.
    /// </summary>
    public static int Port { get; private set; } = DefaultPort;
    TcpListener? _tcp;
    UdpClient? _udp;
    CancellationTokenSource? _cts;

    public bool IsRunning => _tcp != null;
    public string? LastError { get; private set; }

    public static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");

    /// <summary>The addresses a phone on the same network can reach this PC at.</summary>
    public static List<string> LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !a.Address.ToString().StartsWith("169.254."))
        .Select(a => a.Address.ToString()).Distinct().ToList();

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            if (App.Settings.SyncCode == "") { App.Settings.SyncCode = NewCode(); App.Settings.Save(); }
            _cts = new CancellationTokenSource();
            var port = App.SmokeMode ? 0 : int.TryParse(Environment.GetEnvironmentVariable("PHOENIX_SYNC_PORT"), out var p) && p is > 0 and < 65536 ? p : DefaultPort;
            var address = App.SmokeMode ? IPAddress.Loopback : IPAddress.Any;
            // a port the system picks is free for TCP but may be one it keeps back for UDP: then try another
            var tried = new List<TcpListener>();
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    _tcp = new TcpListener(address, port);
                    _tcp.Start();
                    Port = ((IPEndPoint)_tcp.LocalEndpoint).Port;
                    // discovery listens on the same port, except in the self-test (any free one: Windows keeps some UDP ranges back)
                    try { _udp = new UdpClient(new IPEndPoint(address, port == 0 ? 0 : Port)); break; }
                    catch (SocketException) when (port == 0 && attempt < 40) { tried.Add(_tcp); }
                }
            }
            finally { foreach (var t in tried) t.Stop(); }
            LastError = null;
            _ = AcceptLoopAsync(_tcp, _cts.Token);
            _ = DiscoveryLoopAsync(_udp, _cts.Token);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Stop();
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _tcp?.Stop(); } catch { }
        try { _udp?.Dispose(); } catch { }
        _tcp = null; _udp = null; _cts = null;
    }

    // ---------- discovery: the phone broadcasts a question, we answer with our name and port ----------

    static async Task DiscoveryLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var msg = await udp.ReceiveAsync(ct);
                if (Encoding.UTF8.GetString(msg.Buffer) != "HALCYON_DISCOVER") continue;
                var reply = Encoding.UTF8.GetBytes($"HALCYON_HERE|{Environment.MachineName}|{Port}");
                await udp.SendAsync(reply, reply.Length, msg.RemoteEndPoint);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch { /* a malformed or unreachable datagram: keep listening */ }
        }
    }

    // ---------- http ----------

    async Task AcceptLoopAsync(TcpListener tcp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await tcp.AcceptTcpClientAsync(ct); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(client, ct), ct);
        }
    }

    record Request(string Method, string Path, Dictionary<string, string> Headers, byte[] Body, string Query = "");

    static async Task<Request?> ReadRequestAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[16384];
        var len = 0;
        var end = -1;
        while (end < 0 && len < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(len, buf.Length - len), ct);
            if (n == 0) return null;
            len += n;
            end = buf.AsSpan(0, len).IndexOf("\r\n\r\n"u8);
        }
        if (end < 0) return null;
        var lines = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            var i = l.IndexOf(':');
            if (i > 0) headers[l[..i].Trim()] = l[(i + 1)..].Trim();
        }
        var body = Array.Empty<byte>();
        if (headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var size) && size is > 0 and <= 8_000_000)
        {
            body = new byte[size];
            var have = Math.Min(size, len - (end + 4));
            Array.Copy(buf, end + 4, body, 0, have);
            while (have < size)
            {
                var n = await s.ReadAsync(body.AsMemory(have, size - have), ct);
                if (n == 0) return null;
                have += n;
            }
        }
        var target = first[1].Split('?', 2);
        return new Request(first[0], Uri.UnescapeDataString(target[0]), headers, body, target.Length > 1 ? target[1] : "");
    }

    static async Task WriteHeadAsync(Stream s, int status, string type, long length, CancellationToken ct, string extra = "")
    {
        var reason = status switch { 200 => "OK", 206 => "Partial Content", 416 => "Range Not Satisfiable", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 408 => "Request Timeout", 429 => "Too Many Requests", _ => "Error" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\n{extra}Connection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
    }

    static async Task SendAsync(Stream s, int status, string text, CancellationToken ct, string type = "application/json")
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        // a page or an answer is never kept by the browser: after an update the phone shows the new one at once
        await WriteHeadAsync(s, status, type, bytes.Length, ct, "Cache-Control: no-store\r\n");
        await s.WriteAsync(bytes, ct);
    }

    /// <summary>
    /// Sends a file: all of it, or the piece a player asked for (so it can start at once and jump within a song), with
    /// its real media type so a browser plays it.
    /// </summary>
    static async Task SendFileAsync(Stream s, string path, CancellationToken ct, string? range = null)
    {
        await using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, true);
        var type = Halcyon.Services.MediaServe.TypeOf(path);
        if (Halcyon.Services.MediaServe.Range(range, f.Length) is { } part)
        {
            var count = part.End - part.Start + 1;
            await WriteHeadAsync(s, 206, type, count, ct, $"Accept-Ranges: bytes\r\nContent-Range: bytes {part.Start}-{part.End}/{f.Length}\r\n");
            f.Position = part.Start;
            var buffer = new byte[1 << 16];
            while (count > 0)
            {
                var n = await f.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), ct);
                if (n == 0) break;
                await s.WriteAsync(buffer.AsMemory(0, n), ct);
                count -= n;
            }
            return;
        }
        await WriteHeadAsync(s, 200, type, f.Length, ct, "Accept-Ranges: bytes\r\n");
        await f.CopyToAsync(s, 1 << 16, ct);
    }

    // Wrong pairing codes are counted per address: after twenty in a row that address is not listened to for ten
    // minutes, so the six-digit code cannot simply be guessed by trying them all.
    const int WrongLimit = 20;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Wrong, DateTime Until)> Wrong = new();

    public static bool LockedOut(string address) => Wrong.TryGetValue(address, out var w) && w.Wrong >= WrongLimit && DateTime.UtcNow < w.Until;

    public static void NoteCode(string address, bool right)
    {
        if (right) { Wrong.TryRemove(address, out _); return; }
        Wrong.AddOrUpdate(address, _ => (1, DateTime.UtcNow.AddMinutes(10)),
            (_, w) => DateTime.UtcNow >= w.Until ? (1, DateTime.UtcNow.AddMinutes(10)) : (w.Wrong + 1, DateTime.UtcNow.AddMinutes(10)));
    }


    async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        try
        {
            client.NoDelay = true;
            var s = client.GetStream();
            var req = await ReadRequestAsync(s, ct);
            if (req == null) return;

            if (req.Path == "/sync/info")   // lets the phone check it found a Halcyon PC before asking for the code
            {
                await SendAsync(s, 200, JsonSerializer.Serialize(new { name = Environment.MachineName, app = "Halcyon", version = 1, id = PhonePairing.PcId, pairing = 2 }), ct);
                return;
            }
            if (req.Path is "/pair" or "/pair/")   // the page the QR code in settings opens on the phone
            {
                await SendAsync(s, 200, PhonePairing.PairPage(Environment.MachineName), ct, "text/html; charset=utf-8");
                return;
            }
            if (req.Path is "/remote" or "/remote/")   // the remote control page itself; everything it then asks for needs the code
            {
                await SendAsync(s, 200, RemoteControl.Page, ct, "text/html; charset=utf-8");
                return;
            }
            var from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
            if (LockedOut(from))
            {
                await SendAsync(s, 429, "{\"error\":\"too many wrong pairing codes; try again in ten minutes\"}", ct);
                return;
            }
            if (req.Path == "/sync/pair" && req.Method == "POST")   // a phone asking to pair: the person here says yes or no
            {
                var (status, json) = await PhonePairing.HandlePairAsync(req.Body, from, Environment.MachineName, ct);
                if (status == 403) NoteCode(from, false);
                await SendAsync(s, status, json, ct);
                return;
            }
            var hasCode = req.Headers.TryGetValue("X-Halcyon-Code", out var code);
            if (!hasCode && Halcyon.Services.MediaServe.Query(req.Query, "k") is { Length: > 0 } inAddress) { code = inAddress; hasCode = true; }
            if (!hasCode || !PhonePairing.Allowed(code, App.Settings.SyncCode, out var phone))
            {
                if (hasCode) NoteCode(from, false);   // a request with no code at all is the remote page asking before it has one
                await Task.Delay(400, ct);   // slows down guessing the 6-digit code
                await SendAsync(s, 401, "{\"error\":\"wrong pairing code\"}", ct);
                return;
            }
            NoteCode(from, true);
            PhonePairing.Seen(phone, req.Headers.GetValueOrDefault("X-Halcyon-Progress"));
            PhonePairing.Saw(from, req.Headers.GetValueOrDefault("User-Agent"), phone, req.Path);

            var tracks = App.Lib.Tracks.Where(t => t.IsLocal).ToList();
            if (req.Path == "/sync/library")
                await SendAsync(s, 200, LibraryJson(tracks), ct);
            else if (req.Path.StartsWith("/sync/file/") && Find(tracks, req.Path) is { } t && File.Exists(t.SourceId))
                await SendFileAsync(s, t.SourceId, ct, req.Headers.GetValueOrDefault("Range"));
            else if (req.Path.StartsWith("/sync/art/") && Find(tracks, req.Path) is { } a && IsLocalFile(a.ArtPath))
                await SendFileAsync(s, a.ArtPath, ct, req.Headers.GetValueOrDefault("Range"));
            else if (req.Path == "/remote/state")
                await SendAsync(s, 200, RemoteControl.StateJson(), ct);
            else if (req.Path == "/remote/command" && req.Method == "POST")
                await SendAsync(s, 200, JsonSerializer.Serialize(new { ok = RemoteControl.Command(req.Body) }), ct);
            else if (req.Path == "/remote/art" && RemoteControl.ArtFile() is { } cover)
                await SendFileAsync(s, cover, ct);
            else if (req.Path == "/sync/done")   // the phone saying it has finished (what it did came in its progress header)
                await SendAsync(s, 200, "{}", ct);
            else if (req.Path == "/sync/stats" && req.Method == "POST")
                await SendAsync(s, 200, JsonSerializer.Serialize(new { applied = ApplyStats(req.Body) }), ct);
            else
                await SendAsync(s, 404, "{\"error\":\"not found\"}", ct);
        }
        catch { /* the phone went away mid-transfer; it retries on its next sync */ }
    }

    static Track? Find(List<Track> tracks, string path) =>
        long.TryParse(path[(path.LastIndexOf('/') + 1)..], out var id) ? tracks.FirstOrDefault(t => t.Id == id) : null;

    static bool IsLocalFile(string art) => art != "" && !art.Contains("://") && !art.StartsWith("shell:") && File.Exists(art);

    static string Safe(string name)
    {
        var clean = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '?' or '*' or '"' or '<' or '>' or '|' ? '_' : c).ToArray()).Trim(' ', '.');
        return clean == "" ? "Unknown" : clean.Length > 80 ? clean[..80].Trim() : clean;
    }

    /// <summary>Local songs (with where the phone should put them) and the playlists that contain any of them.</summary>
    public static string LibraryJson(List<Track> tracks)
    {
        var ids = tracks.Select(t => t.Id).ToHashSet();
        var list = tracks.Where(t => File.Exists(t.SourceId)).Select(t =>
        {
            var info = new FileInfo(t.SourceId);
            return new
            {
                id = t.Id, title = t.Title, artist = t.Artist, albumArtist = t.AlbumArtist, album = t.Album, genre = t.Genre,
                year = t.Year, trackNo = t.TrackNo, discNo = t.DiscNo, durationMs = t.DurationMs,
                size = info.Length, modified = info.LastWriteTimeUtc.Ticks,
                path = $"{Safe(t.AlbumArtist)}/{Safe(t.Album)}/{Safe(Path.GetFileName(t.SourceId))}",
                hasArt = IsLocalFile(t.ArtPath),
                rating = t.Rating, ratedAt = t.RatedAt, playCount = t.PlayCount, lastPlayed = t.LastPlayed
            };
        }).ToList();
        var playlists = App.Lib.Playlists.Select(p => new { name = p.Name, trackIds = p.TrackIds.Where(ids.Contains).ToList() }).Where(p => p.trackIds.Count > 0).ToList();
        return JsonSerializer.Serialize(new { name = Environment.MachineName, tracks = list, playlists });
    }

    /// <summary>Likes and play counts coming back from the phone: a rating is taken only when it was changed more recently there.</summary>
    static int ApplyStats(byte[] body)
    {
        var applied = 0;
        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.EnumerateArray().Select(e => (
            id: e.GetProperty("id").GetInt64(), rating: e.GetProperty("rating").GetInt32(), ratedAt: e.GetProperty("ratedAt").GetInt64(),
            playCount: e.GetProperty("playCount").GetInt32(), lastPlayed: e.GetProperty("lastPlayed").GetInt64())).ToList();
        Application.Current.Dispatcher.Invoke(() =>
        {
            foreach (var i in items)
            {
                if (!App.Lib.ById.TryGetValue(i.id, out var t) || !t.IsLocal) continue;
                var changed = false;
                if (i.ratedAt > t.RatedAt && i.rating is >= -1 and <= 1) { t.Rating = i.rating; t.RatedAt = i.ratedAt; changed = true; }
                if (i.playCount > t.PlayCount) { t.PlayCount = i.playCount; changed = true; }
                if (i.lastPlayed > t.LastPlayed) { t.LastPlayed = i.lastPlayed; changed = true; }
                if (!changed) continue;
                App.Lib.Db.SaveStats(t);
                t.Raise();
                applied++;
            }
            if (applied > 0) App.Lib.NotifyChanged();
        });
        return applied;
    }
}
