using Android.Content;
using Android.Net;
using Android.OS;
using Halcyon.Core;
using Halcyon.Services;

namespace Halcyon.Droid;

/// <summary>
/// Keeping a server's music on this phone: the "download" choices in menus and on pages, the marks in lists, the
/// downloads page (what is here, how much room it takes, what is on its way) and the Wi-Fi only setting.
/// </summary>
public static class DownloadScreens
{
    static Downloads D => App.Downloads;
    static Settings S => App.Settings;

    // ---------- Wi-Fi ----------

    /// <summary>Tells the downloads whether the phone is on Wi-Fi, and has them look again whenever the network changes.</summary>
    public static void Start(Context app)
    {
        D.OnWifi = () => OnWifi(app);
        try
        {
            var cm = (ConnectivityManager?)app.GetSystemService(Context.ConnectivityService);
            cm?.RegisterDefaultNetworkCallback(new NetWatch());
        }
        catch { }
        _ = Task.Run(D.Kick);   // what was still waiting when Phoenix last closed
    }

    /// <summary>On Wi-Fi (or a cable), rather than mobile data.</summary>
    static bool OnWifi(Context c)
    {
        try
        {
            var cm = (ConnectivityManager?)c.GetSystemService(Context.ConnectivityService);
            var caps = cm?.GetNetworkCapabilities(cm.ActiveNetwork);
            return caps != null && (caps.HasTransport(TransportType.Wifi) || caps.HasTransport(TransportType.Ethernet));
        }
        catch { return false; }
    }

    class NetWatch : ConnectivityManager.NetworkCallback
    {
        // a moment later, once Android has settled on which network is the one in use
        static void Look() => HalcyonApp.Main.PostDelayed(() => _ = Task.Run(App.Downloads.Kick), 800);
        public override void OnAvailable(Network network) => Look();
        public override void OnLost(Network network) => Look();
    }

    // ---------- marks and choices ----------

    /// <summary>What goes before a song's length in a list: "↓" when it is on this phone, "…" while it is on its way.</summary>
    public static string Mark(Track t) => !Downloads.CanDownload(t) ? "" : D.IsDownloaded(t) ? "↓  " : D.IsWaiting(t) ? "…  " : "";

    /// <summary>
    /// The download choices for some songs, as far as they apply: "Download" for server songs not here yet, "Cancel
    /// download" for ones on their way, "Remove download" for ones that are here. Nothing for songs already on the phone.
    /// </summary>
    public static List<(string, Action)> MenuItems(MainActivity a, Func<List<Track>> tracks, bool lower = false)
    {
        var items = new List<(string, Action)>();
        var all = tracks().Where(Downloads.CanDownload).ToList();
        if (all.Count == 0) return items;
        var have = all.Count(D.IsDownloaded);
        var waiting = all.Count(D.IsWaiting);
        string L(string s) => lower ? s.ToLowerInvariant() : s;
        if (have + waiting < all.Count) items.Add((L("Download"), () => Download(a, tracks())));
        if (waiting > 0) items.Add((L("Cancel download"), () => D.Cancel(tracks().Where(D.IsWaiting).ToList())));
        if (have > 0) items.Add((L(have < all.Count ? "Remove downloaded songs" : "Remove download"), () => Remove(a, tracks())));
        return items;
    }

    /// <summary>The same choices as lowercase links, for the top of an album or playlist page.</summary>
    public static List<(string, Action)> Links(MainActivity a, Func<List<Track>> tracks) => MenuItems(a, tracks, true);

    public static void Download(MainActivity a, List<Track> tracks)
    {
        var wanted = tracks.Where(t => Downloads.CanDownload(t) && !D.IsDownloaded(t) && !D.IsWaiting(t)).ToList();
        if (wanted.Count == 0) return;
        void Go()
        {
            var n = D.Add(wanted);
            if (n == 0) return;
            var songs = Fmt.Plural(n, "song");
            Ui.Toast(a, S.DownloadWifiOnly && !D.OnWifi() ? $"{songs} will download once this phone is on Wi-Fi" : $"downloading {songs} to this phone");
        }
        // a lot at once (an artist, a long playlist): asked first, as it can take a good deal of room
        if (wanted.Count > 100) Ui.Confirm(a, $"Download {wanted.Count} songs to this phone?\n\n{Free(a)}.", "Download", Go);
        else Go();
    }

    static void Remove(MainActivity a, List<Track> tracks)
    {
        var have = tracks.Where(D.IsDownloaded).ToList();
        if (have.Count == 0) return;
        if (have.Count == 1) { D.Remove(have); return; }
        Ui.Confirm(a, $"Remove {have.Count} downloaded songs from this phone?\n\nThey stay in your collection and play from the server again.", "Remove", () => D.Remove(have));
    }

    static string Free(Context c)
    {
        try { return $"{Downloads.Size(new StatFs(c.FilesDir!.Path).AvailableBytes)} free on this phone"; }
        catch { return ""; }
    }

    static string WifiSub => S.DownloadWifiOnly
        ? "music is downloaded from your servers only while this phone is on Wi-Fi, never over mobile data"
        : "off: music is downloaded over mobile data too, which can use a lot of it";

    static void ToggleWifi(Page page)
    {
        S.DownloadWifiOnly = !S.DownloadWifiOnly;
        S.Save();
        _ = Task.Run(D.Kick);
        page.Reload();
    }

    // ---------- settings → storage ----------

    public static void SettingsRows(MainActivity a, List<Row> rows, Page page)
    {
        rows.Add(Row.Caption("DOWNLOADS"));
        rows.Add(new Row
        {
            Title = "downloaded music…",
            Sub = D.Count == 0 && !D.Active ? "hold down an album, playlist or song from Plex or Jellyfin and choose “download”: it then plays from this phone"
                : Fmt.Join(D.Count > 0 ? $"{Fmt.Plural(D.Count, "song")}, {Downloads.Size(D.Bytes)}" : "", D.StatusText.TrimEnd('…')),
            Click = () => a.Push(Page(a))
        });
        rows.Add(new Row { Title = "download over Wi-Fi only", Trail = S.DownloadWifiOnly ? "on" : "off", Sub = WifiSub, Click = () => ToggleWifi(page) });
    }

    // ---------- the downloads page ----------

    public static Page Page(MainActivity a)
    {
        var page = new Page(a, "downloads") { ShowsDownloads = true };
        page.Subtitle = () => Fmt.Join(D.Count > 0 ? $"{Fmt.Plural(D.Count, "song")}, {Downloads.Size(D.Bytes)}" : "nothing downloaded yet", Free(a));
        return page.List(() =>
        {
            var links = new List<(string, Action)>();
            var waiting = D.Waiting;
            var current = D.Current;
            if (current != null || waiting.Count > 0)
                links.Add(("cancel downloads", () => Ui.Confirm(a, "Stop downloading?\n\nWhat has already been downloaded stays on this phone.", "Stop", D.CancelAll)));
            if (current == null && waiting.Count > 0 && D.Paused != "") links.Add(("try again", () => _ = Task.Run(D.Kick)));
            if (D.Count > 0)
                links.Add(("remove all", () => Ui.Confirm(a, $"Remove all {D.Count} downloaded songs ({Downloads.Size(D.Bytes)}) from this phone?\n\nThey stay in your collection and play from the server again.", "Remove", () => D.RemoveAll())));
            links.Add(($"wi-fi only: {(S.DownloadWifiOnly ? "on" : "off")}", () => ToggleWifi(page)));
            page.Actions(links.ToArray());

            var rows = new List<Row>();
            if (current != null || waiting.Count > 0)
            {
                rows.Add(Row.Caption(current != null ? "DOWNLOADING" : "WAITING"));
                if (current != null)
                {
                    var (got, total) = D.Progress;
                    rows.Add(new Row
                    {
                        Title = current.Title, Sub = Fmt.Join(current.Artist, current.Album, total > 0 ? $"{Downloads.Size(got)} of {Downloads.Size(total)}" : Downloads.Size(got)),
                        Trail = total > 0 ? $"{got * 100 / total}%" : "", Art = current.ArtPath, ArtShape = 1, IsCurrent = () => true,
                        Click = () => Ui.Menu(a, current.Title, ("Cancel this download", () => D.Cancel(new[] { current })))
                    });
                }
                else if (D.Paused != "")
                    rows.Add(Row.Note(D.Paused == "waiting for Wi-Fi"
                        ? "Waiting for Wi-Fi. These download by themselves once this phone is on Wi-Fi; switch “wi-fi only” off to use mobile data."
                        : $"Stopped: {D.Paused}. Phoenix tries again when the network changes or it is opened; “try again” does it now."));
                if (D.LastError != "") rows.Add(Row.Note(D.LastError));
                rows.AddRange(waiting.Take(60).Select(t => new Row
                {
                    Title = t.Title, Sub = Fmt.Join(t.Artist, t.Album), Trail = "waiting", Art = t.ArtPath, ArtShape = 1, Dim = true,
                    Click = () => Ui.Menu(a, t.Title, ("Cancel this download", () => D.Cancel(new[] { t })))
                }));
                if (waiting.Count > 60) rows.Add(Row.Note($"and {waiting.Count - 60} more"));
            }

            // what is here, an album to a line
            var all = D.All;
            if (all.Count > 0)
            {
                var songs = App.Lib.Tracks.Where(Downloads.CanDownload).GroupBy(t => (t.Source, t.SourceId)).ToDictionary(g => g.Key, g => g.First());
                rows.Add(Row.Caption($"ON THIS PHONE  {all.Count}"));
                foreach (var g in all.Select(d => (d, t: songs.GetValueOrDefault((d.Source, d.SourceId))))
                             .GroupBy(x => x.t?.AlbumKey ?? $"gone\u001f{x.d.Source}\u001f{x.d.Artist}\u001f{x.d.Album}"))
                {
                    var list = g.ToList();
                    var first = list[0];
                    var tracks = list.Where(x => x.t != null).Select(x => x.t!).ToList();
                    var album = first.t != null ? App.Lib.Albums.FirstOrDefault(al => al.Key == g.Key) : null;
                    var downloads = list.Select(x => x.d).ToList();
                    var title = album?.Title ?? (first.d.Album != "" ? first.d.Album : first.d.Title);
                    void RemoveThese() => Ui.Confirm(a, $"Remove “{title}” ({Fmt.Plural(downloads.Count, "song")}, {Downloads.Size(downloads.Sum(d => d.Bytes))}) from this phone?"
                        + (album != null ? "\n\nIt stays in your collection and plays from the server again." : ""), "Remove", () => D.Remove(downloads));
                    rows.Add(new Row
                    {
                        Title = title,
                        Sub = Fmt.Join(album?.Artist ?? first.d.Artist,
                            album != null && album.Tracks.Count > downloads.Count ? $"{downloads.Count} of {album.Tracks.Count} songs" : Fmt.Plural(downloads.Count, "song"),
                            Downloads.Size(downloads.Sum(d => d.Bytes)), album == null ? "no longer in the collection" : ""),
                        Art = album?.ArtPath ?? "", ArtShape = 1, Dim = album == null,
                        Click = album != null ? () => a.Push(Screens.AlbumPage(a, album.Key)) : RemoveThese,
                        Long = () => Ui.Menu(a, title, (tracks.Count > 0
                            ? new (string, Action)[] { ("Play", () => App.Player.PlayTracks(tracks.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo))), ("Shuffle", () => App.Player.PlayShuffled(tracks)) }
                            : Array.Empty<(string, Action)>()).Append(("Remove download", RemoveThese)).ToArray())
                    });
                }
            }
            if (rows.Count == 0)
            {
                rows.Add(Row.Note("Nothing is downloaded yet.\n\nHold down an album, a playlist, an artist or a song from your Plex or Jellyfin server and choose “download”, or tap “download” on an album's page. " +
                                  "Downloaded music plays from this phone: no data is used, and it plays when the server can't be reached."));
                rows.Add(Row.Note(WifiSub.StartsWith("off") ? "Wi-Fi only is off: music is downloaded over mobile data too." : "Wi-Fi only is on: music is downloaded only while this phone is on Wi-Fi."));
            }
            return rows;
        });
    }
}
