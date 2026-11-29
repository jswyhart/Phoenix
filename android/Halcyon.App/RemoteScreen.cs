using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Halcyon.Core;
using Halcyon.Services;

namespace Halcyon.Droid;

/// <summary>
/// The remote for Phoenix on the paired PC, as a screen of this app like now playing: what the PC is playing with its
/// cover, the seek bar and buttons, volume, like and the sleep timer, the PC's queue, and the PC's whole collection to
/// choose from (played there, or put next or at the end of its queue). It asks the PC what it is doing about once a
/// second while it is open, and a button shows its effect at once rather than waiting for the answer.
/// </summary>
public class RemoteView : LinearLayout
{
    readonly MainActivity _a;
    readonly TextView _caption, _title, _sub, _note, _pos, _dur, _queueHead;
    readonly ImageView _art, _play, _shuffle, _repeat, _like;
    readonly TextView _artGlyph, _sleepLink;
    readonly SeekBar _seek, _volume;
    readonly LinearLayout _body, _queue;
    readonly View _info, _controls;
    readonly ScrollView _side;
    RemoteState? _state;
    DateTime _stateAt;
    string _artFor = "\0";
    bool _seeking, _volumeDragging, _asking;
    bool? _sideBySide;
    readonly Java.Lang.Runnable _poll;

    static SyncClient Sync => App.Sync;

    public RemoteView(MainActivity a) : base(a)
    {
        _a = a;
        Orientation = Orientation.Vertical;
        SetBackgroundColor(Th.Bg);
        Clickable = true;
        Visibility = ViewStates.Gone;

        _caption = Ui.Caption(a, "REMOTE");
        _caption.Gravity = GravityFlags.Center;
        _caption.SetPadding(0, 0, 0, 0);
        var top = Ui.RowOf(a, Ui.Icon(a, IconKind.Down, Th.Fg, 22, Close, 12));
        top.AddView(_caption, Ui.Weight());
        // choose music from the PC's collection
        var browse = Ui.Icon(a, IconKind.Search, Th.Fg, 21, Browse, 12);
        browse.ContentDescription = "choose music on the PC";
        top.AddView(browse);
        AddView(top, Ui.Fill());

        _art = new ImageView(a);
        _art.SetScaleType(ImageView.ScaleType.CenterCrop);
        _art.SetBackgroundColor(Th.BgAlt);
        _artGlyph = Ui.Text(a, "♫", 64, Th.FgFaint);
        _artGlyph.Gravity = GravityFlags.Center;

        _title = Ui.Text(a, "", 22, Th.Fg, Th.Light, 2);
        _sub = Ui.Text(a, "", 14, Th.FgDim, null, 2);
        _like = Ui.Icon(a, IconKind.Heart, Th.FgDim, 24, () => Press("like", 0, s => s with { Rating = s.Rating > 0 ? 0 : 1 }));
        var infoRow = Ui.RowOf(a);
        infoRow.AddView(Ui.Column(a, _title, _sub), Ui.Weight());
        infoRow.AddView(_like);
        infoRow.SetPadding(Th.Dp(18), Th.Dp(12), Th.Dp(6), 0);
        _info = infoRow;

        _pos = Ui.Text(a, "", 12, Th.FgDim);
        _dur = Ui.Text(a, "", 12, Th.FgDim);
        _seek = new SeekBar(a) { Max = 1000 };
        _seek.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        _seek.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        _seek.StartTrackingTouch += (_, _) => _seeking = true;
        _seek.ProgressChanged += (_, e) => { if (e.FromUser && _state != null) _pos.Text = Fmt.Clock((long)(_state.Duration * 1000 * e.Progress / 1000)); };
        _seek.StopTrackingTouch += (_, _) =>
        {
            _seeking = false;
            if (_state is not { Duration: > 0 } s) return;
            var at = s.Duration * _seek.Progress / 1000;
            Press("seek", at, st => st with { Position = at });
        };
        var seekRow = Ui.RowOf(a, _pos);
        seekRow.AddView(_seek, Ui.Weight());
        seekRow.AddView(_dur);
        seekRow.SetPadding(Th.Dp(18), Th.Dp(6), Th.Dp(18), 0);

        _shuffle = Ui.Icon(a, IconKind.Shuffle, Th.FgFaint, 22, () => Press("shuffle", 0, s => s with { Shuffle = !s.Shuffle }), 12);
        _repeat = Ui.Icon(a, IconKind.Repeat, Th.FgFaint, 22, () => Press("repeat", 0, s => s with { Repeat = (s.Repeat + 1) % 3 }), 12);
        _play = Ui.Icon(a, IconKind.Play, Th.Fg, 38, () => Press("toggle", 0, s => s with { Playing = !s.Playing }), 14);
        var transport = Ui.RowOf(a);
        transport.SetGravity(GravityFlags.Center);
        foreach (var v in new View[] { _shuffle, Ui.Icon(a, IconKind.Prev, Th.Fg, 28, () => Press("prev"), 14), _play, Ui.Icon(a, IconKind.Next, Th.Fg, 28, () => Press("next"), 14), _repeat })
            transport.AddView(v);

        // the PC's volume, and its sleep timer
        _volume = new SeekBar(a) { Max = 100 };
        _volume.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        _volume.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        _volume.StartTrackingTouch += (_, _) => _volumeDragging = true;
        _volume.StopTrackingTouch += (_, _) => { _volumeDragging = false; var v = _volume.Progress / 100.0; Press("volume", v, s => s with { Volume = v }); };
        var volumeRow = Ui.RowOf(a, Ui.Text(a, "volume", 12, Th.FgDim));
        volumeRow.AddView(_volume, Ui.Weight());
        volumeRow.SetPadding(Th.Dp(18), 0, Th.Dp(18), 0);
        // what to do next: choose something to play on the PC, or set it to stop
        _sleepLink = Ui.Link(a, "sleep timer", PickSleep);
        var links = new FlowLayout(a);
        links.AddView(Ui.Link(a, "choose music on the pc", Browse, true));
        links.AddView(_sleepLink);
        links.SetPadding(Th.Dp(8), Th.Dp(6), Th.Dp(8), 0);

        _note = Ui.Text(a, "", 13, Th.Accent, null, 3);
        _note.SetPadding(Th.Dp(18), Th.Dp(4), Th.Dp(18), 0);
        _controls = Ui.Column(a, seekRow, transport, volumeRow, links, _note);

        // the PC's queue: tap a song to play it there
        _queueHead = Ui.Caption(a, "");
        _queue = new LinearLayout(a) { Orientation = Orientation.Vertical };
        var queueBlock = Ui.Column(a, _queueHead, _queue);
        queueBlock.SetPadding(Th.Dp(4), Th.Dp(14), Th.Dp(4), Th.Dp(20));

        var column = new LinearLayout(a) { Orientation = Orientation.Vertical };
        _side = new ScrollView(a) { FillViewport = true };
        _side.AddView(column);
        _body = new LinearLayout(a);
        AddView(_body, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _column = column;
        _queueBlock = queueBlock;

        _poll = new Java.Lang.Runnable(() => { _ = Refresh(); HalcyonApp.Main.PostDelayed(_poll!, 1000); });
        _tick = new Java.Lang.Runnable(() => { Tick(); HalcyonApp.Main.PostDelayed(_tick!, 250); });
    }

    readonly LinearLayout _column;
    readonly View _queueBlock;
    readonly Java.Lang.Runnable _tick;

    public bool IsOpen => Visibility == ViewStates.Visible;

    public void Open()
    {
        Visibility = ViewStates.Visible;
        _caption.Text = $"REMOTE  ·  {(App.Settings.SyncPcName != "" ? App.Settings.SyncPcName : "PC").ToUpperInvariant()}";
        Arrange();
        Paint();
        HalcyonApp.Main.RemoveCallbacks(_poll);
        HalcyonApp.Main.Post(_poll);
        HalcyonApp.Main.RemoveCallbacks(_tick);
        HalcyonApp.Main.Post(_tick);
    }

    /// <summary>Phoenix went into the background: the PC is not asked any more until it comes back.</summary>
    public void Pause()
    {
        HalcyonApp.Main.RemoveCallbacks(_poll);
        HalcyonApp.Main.RemoveCallbacks(_tick);
    }

    /// <summary>Phoenix came back: carries on asking, if the remote is open.</summary>
    public void Resume() { if (IsOpen) Open(); }

    public void Close()
    {
        Visibility = ViewStates.Gone;
        HalcyonApp.Main.RemoveCallbacks(_poll);
        HalcyonApp.Main.RemoveCallbacks(_tick);
    }

    /// <summary>The screen turned: on a tablet sideways the cover goes on the left with everything else beside it.</summary>
    public void Arrange()
    {
        var side = Th.IsWide(_a) && _a.Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape;
        if (_sideBySide == side) return;
        _sideBySide = side;
        foreach (var v in new View[] { _art, _artGlyph, _info, _controls, _queueBlock, _side }) (v.Parent as ViewGroup)?.RemoveView(v);
        _body.RemoveAllViews();
        _column.RemoveAllViews();
        if (side)
        {
            _body.Orientation = Orientation.Horizontal;
            var artBox = new FrameLayout(_a);
            artBox.SetPadding(Th.Dp(16), Th.Dp(8), Th.Dp(8), Th.Dp(16));
            artBox.AddView(_art, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            artBox.AddView(_artGlyph, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _body.AddView(artBox, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
            _column.AddView(_info, Ui.Fill());
            _column.AddView(_controls, Ui.Fill());
            _column.AddView(_queueBlock, Ui.Fill());
            _body.AddView(_side, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1.1f));
        }
        else
        {
            _body.Orientation = Orientation.Vertical;
            // the cover a square across the width (not taller than half the screen), everything under it scrolling
            var size = Math.Min(Resources!.DisplayMetrics!.WidthPixels, Resources.DisplayMetrics.HeightPixels / 2);
            var artBox = new FrameLayout(_a);
            artBox.AddView(_art, new FrameLayout.LayoutParams(size, size, GravityFlags.CenterHorizontal));
            artBox.AddView(_artGlyph, new FrameLayout.LayoutParams(size, size, GravityFlags.CenterHorizontal));
            _column.AddView(artBox, Ui.Fill());
            _column.AddView(_info, Ui.Fill());
            _column.AddView(_controls, Ui.Fill());
            _column.AddView(_queueBlock, Ui.Fill());
            _body.AddView(_side, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }
    }

    // ---------- talking to the PC ----------

    async Task Refresh()
    {
        if (_asking || !IsOpen) return;
        _asking = true;
        try
        {
            var s = await Task.Run(() => Sync.RemoteStateAsync());
            _state = s;
            _stateAt = DateTime.UtcNow;
            if (_note.Text?.StartsWith("can't reach") == true) _note.Text = "";
            Paint();
            if (s.Art != _artFor)
            {
                _artFor = s.Art;
                var bytes = s.Art == "" ? null : await Task.Run(() => Sync.RemoteArtAsync());
                var bmp = bytes == null ? null : await Task.Run(() => BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length));
                _art.SetImageBitmap(bmp);
                _artGlyph.Visibility = bmp == null ? ViewStates.Visible : ViewStates.Gone;
            }
        }
        catch (Exception ex)
        {
            _note.Text = $"can't reach {(App.Settings.SyncPcName != "" ? App.Settings.SyncPcName : "the PC")}: " + ex.Message;
        }
        finally { _asking = false; }
    }

    /// <summary>A button: its effect shows at once (<paramref name="guess"/>), then the PC's answer replaces the guess.</summary>
    void Press(string cmd, double value = 0, Func<RemoteState, RemoteState>? guess = null)
    {
        if (_state != null && guess != null) { _state = guess(_state); _stateAt = DateTime.UtcNow; Paint(); }
        _ = Task.Run(async () =>
        {
            try { await Sync.RemoteAsync(cmd, value); }
            catch (Exception ex) { HalcyonApp.Main.Post(() => _note.Text = ex.Message); }
            HalcyonApp.Main.Post(() => _ = Refresh());
        });
    }

    void PickSleep() => Ui.Menu(_a, "Sleep timer on the PC",
        ("off", () => Press("sleep", 0)), ("in 15 minutes", () => Press("sleep", 15)), ("in 30 minutes", () => Press("sleep", 30)),
        ("in 45 minutes", () => Press("sleep", 45)), ("in an hour", () => Press("sleep", 60)), ("in 90 minutes", () => Press("sleep", 90)));

    // ---------- drawing ----------

    void Paint()
    {
        var s = _state;
        var pc = App.Settings.SyncPcName != "" ? App.Settings.SyncPcName : "the PC";
        _title.Text = s == null ? $"connecting to {pc}…" : s.Title != "" ? s.Title : $"nothing playing on {pc}";
        _sub.Text = s == null ? "" : s.Title == "" ? "choose music on the pc to start it" : Fmt.Join(s.Artist, s.Album);
        _play.SetImageDrawable(new IconDrawable(s?.Playing == true ? IconKind.Pause : IconKind.Play, Th.Fg));
        _shuffle.SetImageDrawable(new IconDrawable(IconKind.Shuffle, s?.Shuffle == true ? Th.Accent : Th.FgFaint));
        _repeat.SetImageDrawable(new IconDrawable(s?.Repeat == 2 ? IconKind.RepeatOne : IconKind.Repeat, s?.Repeat > 0 ? Th.Accent : Th.FgFaint));
        _like.Visibility = s?.CanRate == true ? ViewStates.Visible : ViewStates.Invisible;
        _like.SetImageDrawable(new IconDrawable(s?.Rating > 0 ? IconKind.HeartFull : IconKind.Heart, s?.Rating > 0 ? Th.Accent : Th.FgDim));
        _sleepLink.Text = s?.Sleep is { Length: > 0 } sl ? sl : "sleep timer";
        if (!_volumeDragging && s != null) _volume.Progress = (int)Math.Round(s.Volume * 100);
        if (s != null && !_note.Text!.StartsWith("can't reach"))
            _note.Text = Fmt.Join(s.Casting != "" ? "playing on " + s.Casting : "", s.Sleep);
        _queueHead.Text = s is { QueueCount: > 0 } ? $"QUEUE ON THE PC  ·  {s.QueueCount}" : "";
        _queue.RemoveAllViews();
        foreach (var q in s?.Queue ?? new())
        {
            var t = Ui.Text(_a, q.Title, 16, q.Current ? Th.Accent : Th.Fg);
            var sub = Ui.Text(_a, q.Artist, 13, Th.FgDim);
            var row = Ui.Column(_a, t, sub);
            row.SetPadding(Th.Dp(14), Th.Dp(8), Th.Dp(14), Th.Dp(8));
            row.Background = Ui.Ripple();
            var index = q.Index;
            row.Click += (_, _) => Press("play", index);
            _queue.AddView(row, Ui.Fill());
        }
        Tick();
    }

    void Tick()
    {
        var s = _state;
        if (s == null || _seeking) return;
        var at = s.Position + (s.Playing ? (DateTime.UtcNow - _stateAt).TotalSeconds : 0);
        if (s.Duration > 0) at = Math.Min(at, s.Duration);
        _pos.Text = s.Title != "" ? Fmt.Clock((long)(at * 1000)) : "";
        _dur.Text = s.Duration > 0 ? Fmt.Clock((long)(s.Duration * 1000)) : "";
        _seek.Progress = s.Duration > 0 ? (int)(at / s.Duration * 1000) : 0;
    }

    // ---------- choosing music on the PC ----------

    void Browse()
    {
        Close();
        _a.Push(RemoteScreen.Collection(_a));
    }
}

/// <summary>The remote for the paired PC, and the PC's collection to choose from on this phone.</summary>
public static class RemoteScreen
{
    public static void Open(MainActivity a)
    {
        if (!App.Sync.IsPaired) { Ui.Toast(a, "Pair with your PC first: settings → sync with PC"); return; }
        a.ShowRemote();
    }

    static PcLibrary? _lib;

    /// <summary>The PC's collection: artists, albums, playlists and songs; a song plays on the PC, and the remote shows again.</summary>
    public static Page Collection(MainActivity a)
    {
        var page = new Page(a, "music on the pc");
        var tab = "albums";
        var note = "";
        page.Subtitle = () => _lib == null ? "reading the PC's collection…" : Fmt.Join(App.Settings.SyncPcName, Fmt.Plural(_lib.Tracks.Count, "song"));
        page.Chips(() => new[] { "albums", "artists", "playlists", "songs" }, () => tab, t => tab = t);
        page.Actions(("back to the remote", () => { a.Pop(); a.ShowRemote(); }));

        void Play(List<PcTrack> list, int start, bool shuffle = false) => Send("playTracks", list, start, shuffle, () => { a.Pop(); a.ShowRemote(); });
        void Send(string cmd, List<PcTrack> list, int start, bool shuffle, Action? then = null) => _ = Task.Run(async () =>
        {
            try
            {
                await App.Sync.RemoteAsync(cmd, 0, list.Select(t => t.Id), start, shuffle);
                HalcyonApp.Main.Post(() =>
                {
                    if (cmd != "playTracks") Ui.Toast(a, cmd == "playNext" ? "plays next on the PC" : "added to the PC's queue");
                    then?.Invoke();
                });
            }
            catch (Exception ex) { HalcyonApp.Main.Post(() => Ui.Toast(a, ex.Message)); }
        });
        void SongMenu(PcTrack t) => Ui.Menu(a, t.Title,
            ("play on the pc", () => Play(new() { t }, 0)), ("play next on the pc", () => Send("playNext", new() { t }, 0, false)), ("add to the pc's queue", () => Send("enqueue", new() { t }, 0, false)));
        Row Song(PcTrack t, List<PcTrack> list, int i, bool withAlbum = true) => new()
        {
            Title = t.Title, Sub = Fmt.Join(t.Artist, withAlbum ? t.Album : ""), Trail = Fmt.Clock(t.DurationMs),
            Art = t.HasArt ? SyncClient.ArtUrl(t.Id) : "", ArtShape = t.HasArt ? 1 : 0,
            Click = () => Play(list, i), Long = () => SongMenu(t)
        };
        IEnumerable<IGrouping<string, PcTrack>> Albums(IEnumerable<PcTrack> tracks) => tracks.GroupBy(t => t.AlbumKey);
        List<PcTrack> Ordered(IEnumerable<PcTrack> tracks) => tracks.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ThenBy(t => t.Title).ToList();

        Page AlbumPage(string title, List<PcTrack> songs)
        {
            var p = new Page(a, title);
            p.Subtitle = () => Fmt.Join(songs.FirstOrDefault()?.AlbumArtist ?? "", Fmt.Plural(songs.Count, "song"));
            p.Actions(("play on the pc", () => Play(songs, 0)), ("shuffle", () => Play(songs, 0, true)), ("play next", () => Send("playNext", songs, 0, false)));
            return p.List(() => songs.Select((t, i) => Song(t, songs, i, false)).ToList());
        }

        var view = new ViewChoice("pc-collection");
        bool Matches(PcTrack t) => view.Text == "" || view.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(w => $"{t.Title} {t.Artist} {t.AlbumArtist} {t.Album}".Contains(w, StringComparison.OrdinalIgnoreCase));
        page.List(() =>
        {
            var rows = new List<Row>();
            page.Opts(view, Array.Empty<(string, string)>(), Array.Empty<(string, string)>());   // the filter box
            if (note != "") rows.Add(Row.Note(note));
            if (_lib == null) return rows;
            var tracks = _lib.Tracks.Where(Matches).ToList();
            if (tracks.Count == 0) { rows.Add(Row.Note("Nothing on the PC matches that.")); return rows; }
            switch (tab)
            {
                case "artists":
                    foreach (var g in tracks.GroupBy(t => t.AlbumArtist != "" ? t.AlbumArtist : t.Artist, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        var songs = Albums(g).OrderBy(x => x.First().Year).SelectMany(Ordered).ToList();
                        var cover = songs.FirstOrDefault(t => t.HasArt);
                        rows.Add(new Row { Title = g.Key, Sub = Fmt.Plural(songs.Count, "song"), Art = cover != null ? SyncClient.ArtUrl(cover.Id) : "", ArtShape = 1, Click = () => a.Push(AlbumPage(g.Key, songs)) });
                    }
                    break;
                case "playlists":
                    var byId = _lib.Tracks.ToDictionary(t => t.Id);
                    if (_lib.Playlists.Count == 0) rows.Add(Row.Note("The PC has no playlists with songs on it."));
                    foreach (var pl in _lib.Playlists.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        var songs = pl.TrackIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
                        rows.Add(new Row { Title = pl.Name, Sub = Fmt.Plural(songs.Count, "song"), Click = () => a.Push(AlbumPage(pl.Name, songs)) });
                    }
                    break;
                case "songs":
                    var all = tracks.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();
                    rows.AddRange(all.Select((t, i) => Song(t, all, i)));
                    break;
                default:
                    foreach (var g in Albums(tracks).OrderBy(g => g.First().Album, StringComparer.OrdinalIgnoreCase))
                    {
                        var songs = Ordered(g);
                        var f = songs[0];
                        var cover = songs.FirstOrDefault(t => t.HasArt);
                        rows.Add(new Row { Title = f.Album, Sub = f.AlbumArtist, Art = cover != null ? SyncClient.ArtUrl(cover.Id) : "", ArtShape = 1, Click = () => a.Push(AlbumPage(f.Album, songs)) });
                    }
                    break;
            }
            return rows;
        });
        if (_lib == null)
            _ = Task.Run(async () =>
            {
                try { _lib = await App.Sync.FetchLibraryAsync(); }
                catch (Exception ex) { note = ex.Message; }
                HalcyonApp.Main.Post(page.Reload);
            });
        else _ = Task.Run(async () => { try { _lib = await App.Sync.FetchLibraryAsync(); HalcyonApp.Main.Post(page.Reload); } catch { } });
        return page;
    }
}
