using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Halcyon.Core;

namespace Halcyon.Droid;

// How it is launched (launch mode, the phoenix://pair link, the home-screen alias) is written in AndroidManifest.xml.
[Activity(Name = "com.halcyon.player.MainActivity")]
public class MainActivity : Activity
{
    /// <summary>The home menu: quickplay, the collection sections that are switched on, "apps" when Phoenix is the phone's home screen, then settings.</summary>
    static List<string> Pivots => new[] { "quickplay" }.Concat(Settings.Tabs.Where(App.Settings.TabOn))
        .Concat(HomeScreen.On ? new[] { "apps" } : Array.Empty<string>()).Append("settings").ToList();
    const int ReqMedia = 1, ReqAudio = 2, ReqBackup = 11, ReqRestore = 12, ReqLogs = 13;
    public const int ReqHome = 14, ReqConnections = 15, ReqCamera = 16;
    /// <summary>The Phoenix screens that exist now: one, except for a moment when Phoenix becomes the home screen.</summary>
    static readonly List<MainActivity> Live = new();

    readonly List<Page> _stack = new();
    string _pivot = "";
    FrameLayout _content = null!;
    /// <summary>On a wide screen: the column down the left that keeps the section menu beside the page.</summary>
    FrameLayout? _rail;
    LinearLayout _mini = null!;
    View _topBar = null!;
    View _remoteIcon = null!;
    TextView _status = null!, _miniTitle = null!, _miniSub = null!;
    ImageView _miniArt = null!, _miniPlay = null!, _miniHeart = null!;
    ProgressBar _miniProgress = null!;
    NowPlayingView _now = null!;
    RemoteView _remote = null!;
    PictureViewer _viewer = null!;
    /// <summary>Phoenix's own status line and pull-down, while it is the phone's home screen.</summary>
    ShadeView? _shade;
    /// <summary>Phoenix's own lock screen, put up when the screen turns off (while Phoenix is the home screen).</summary>
    LockView? _lock;
    /// <summary>Also only as the home screen: Phoenix's own volume display for the phone's volume buttons, and its code scanner.</summary>
    VolumeHud? _hud;
    ScannerView? _scanner;
    ScreenOffReceiver? _screenOff;
    float _downY = -1, _downX;
    BookReader _reader = null!;
    string _miniArtFor = "\0";
    bool _resumed, _reloadQueued;
    Action _tick = null!;

    static Player P => App.Player;

    bool _safe, _baseCreated;   // _safe: nothing was built here, SafeActivity is shown instead

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // As a phone's home screen Phoenix must come up whatever happens: if it started in safe mode, or putting the
        // first page together fails, the plain safe page is shown instead of stopping.
        // switched on but not unlocked yet: Phoenix's files can't be read, and a plain page says so until they can
        if (HalcyonApp.Locked) { GoSafe(savedInstanceState, typeof(BootActivity)); return; }
        if (HalcyonApp.SafeMode) { GoSafe(savedInstanceState); return; }
        try { CreatePages(savedInstanceState); }
        catch (Exception ex)
        {
            HalcyonApp.EnterSafeMode("Phoenix couldn't put its first page together.", ex);
            GoSafe(savedInstanceState);
        }
    }

    void GoSafe(Bundle? savedInstanceState, Type? page = null)
    {
        _safe = true;
        if (!_baseCreated) { _baseCreated = true; base.OnCreate(savedInstanceState); }
        Live.Remove(this);
        try { StartActivity(new Intent(this, page ?? typeof(SafeActivity)).AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop)); } catch { }
        Finish();
    }

    void CreatePages(Bundle? savedInstanceState)
    {
        Th.Apply(App.Settings.Theme, this);
        Recents.Theme();   // Phoenix's own navigation bar, where it has one, in the same colours
        BootActivity.Remember(this);   // and the page shown before the phone is first unlocked
        SetTheme(Th.Dark ? Android.Resource.Style.ThemeMaterialNoActionBar : Android.Resource.Style.ThemeMaterialLightNoActionBar);
        base.OnCreate(savedInstanceState);
        _baseCreated = true;
        Window!.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(Th.Bg));

        HomeScreen.Read(this);
        HomeScreen.KeepWallpaper(this);   // the phone's wallpaper in the theme's background colour, where that is switched on
        // As the phone's home screen (on a phone): Phoenix's own status line and pull-down instead of Android's.
        var ownBar = HomeScreen.On && !Th.Wide;
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.SetBackgroundColor(Th.Bg);
        // everything but the pull-down sits in here, under the status line when there is one
        var inner = new FrameLayout(this);
        var main = new LinearLayout(this) { Orientation = Orientation.Vertical };

        // brand + status + search
        var brand = Ui.Text(this, "PHOENIX", 12, Th.Accent, Th.Medium);
        brand.LetterSpacing = 0.18f;
        brand.SetPadding(Th.Dp(16), 0, Th.Dp(12), 0);
        _status = Ui.Text(this, "", 12, Th.FgDim);
        var top = Ui.RowOf(this, brand);
        top.AddView(_status, Ui.Weight());
        // the remote for the paired PC, one tap away (when there is one)
        _remoteIcon = Ui.Icon(this, IconKind.Remote, Th.Fg, 21, () => RemoteScreen.Open(this), 11);
        _remoteIcon.ContentDescription = "remote control for the PC";
        _remoteIcon.Visibility = App.Sync.IsPaired ? ViewStates.Visible : ViewStates.Gone;
        top.AddView(_remoteIcon);
        top.AddView(Ui.Icon(this, IconKind.Search, Th.Fg, 20, () => Push(Screens.Search(this)), 11));
        _topBar = top;
        // Beside a tablet's rail the bar stays along the top. On a phone it is part of the menu page (see Home), so a
        // page that opens simply covers it: taking it away used to make the menu jump up as the page came in.
        if (Th.Wide) main.AddView(top, Ui.Fill());

        _content = new FrameLayout(this);
        if (Th.Wide)
        {
            // a tablet: the section menu stays down the left, sized to fit there, and the page fills the rest
            var split = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            _rail = new FrameLayout(this);
            var railW = Th.Dp(250);
            split.AddView(_rail, new LinearLayout.LayoutParams(railW, ViewGroup.LayoutParams.MatchParent));
            var line = new View(this);
            line.SetBackgroundColor(Th.Line);
            split.AddView(line, new LinearLayout.LayoutParams(Math.Max(1, Th.Dp(0.6f)), ViewGroup.LayoutParams.MatchParent));
            split.AddView(_content, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));
            main.AddView(split, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
            SizeRail();
        }
        else
        {
            main.AddView(_content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
            SizeMenu();
        }
        main.AddView(BuildMiniPlayer(), Ui.Fill());
        inner.AddView(main);

        _now = new NowPlayingView(this);
        inner.AddView(_now, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        // the remote for the PC: a screen of its own over everything, like now playing
        _remote = new RemoteView(this);
        inner.AddView(_remote, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _viewer = new PictureViewer(this);
        inner.AddView(_viewer, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _reader = new BookReader(this);
        inner.AddView(_reader, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        if (ownBar)
        {
            _shade = new ShadeView(this);
            var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
            column.AddView(_shade.Strip, Ui.Fill());
            column.AddView(inner, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
            root.AddView(column);
            root.AddView(_shade, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _scanner = new ScannerView(this);
            root.AddView(_scanner, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _lock = new LockView(this);
            root.AddView(_lock, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            _hud = new VolumeHud(this);
            root.AddView(_hud, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));
            _screenOff = new ScreenOffReceiver(ScreenWentOff);
            RegisterReceiver(_screenOff, new IntentFilter(Intent.ActionScreenOff));
            // With Android's bar hidden, the room it left at the top (beside the camera cut-out) is where Phoenix's own
            // line goes, rather than under an empty band.
            // (Android 11 and later, where a window can be told to lay itself out behind the bars.)
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
#pragma warning disable CA1416
                Window.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1416
                root.SetFitsSystemWindows(false);
                root.SetOnApplyWindowInsetsListener(new TopInsets(root, top => { _shade.SetTopRoom(top); _hud.SetTopRoom(top); _scanner.SetTopRoom(top); }));
            }
        }
        else root.AddView(inner);
        SetContentView(root);
        RegisterBack();
        HideAndroidBar();
        LockChanged();
        // The bars at the top and bottom of the screen take the app's own background, so it runs edge to edge. Below
        // Android 11 the buttons can't be made dark, so there the light theme keeps the phone's own bars.
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R || Th.Dark)
        {
#pragma warning disable CA1416, CA1422   // Android 15 and later draw the app behind the bars already and ignore these
            Window.SetNavigationBarColor(Th.Bg);
            Window.SetStatusBarColor(Th.Bg);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) Window.NavigationBarContrastEnforced = false;
#pragma warning restore CA1416, CA1422
        }
        // Dark icons on the light theme's status and navigation bars (the decor view exists only after SetContentView).
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            Window.InsetsController?.SetSystemBarsAppearance(Th.Dark ? 0 : (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars),
                (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars));

        App.Lib.Changed += OnLibraryChanged;
        App.Lib.RatingsChanged += OnRatingsChanged;
        App.Lib.TagsChanged += OnLibraryChanged;
        App.Lib.BookmarksChanged += OnLibraryChanged;
        P.CurrentChanged += OnPlayerChanged;
        P.StateChanged += OnPlayerChanged;
        P.QueueChanged += OnLibraryChanged;
        P.Error += OnPlayerError;
        App.Status += OnStatus;
        App.Downloads.Changed += OnDownloadsChanged;
        App.Downloads.Progressed += OnDownloadProgress;
        _tick = Tick;

        // Opened as the home screen while a Phoenix from before is still about (the one the switch was turned on in):
        // that one is closed, so there is only ever one.
        if (Intent?.HasCategory(Intent.CategoryHome) == true)
            foreach (var other in Live.ToList()) other.FinishAndRemoveTask();
        Live.Add(this);
        Navigate(Intent?.GetStringExtra("pivot") ?? "home");
        // restarted from a settings page (a new theme or size): back on that page, not the menu
        if (Intent?.GetStringExtra("settings") is { } category)
        {
            Intent.RemoveExtra("settings"); Intent.RemoveExtra("pivot");
            if (SettingsScreen.Groups.Values.SelectMany(g => g).FirstOrDefault(c => c.Id == category) is { Id: not null } c)
                Push(SettingsScreen.Category(this, c.Id, c.Name), false);
        }
        OnPlayerChanged();
        if (Intent?.GetBooleanExtra("nowplaying", false) == true) ShowNowPlaying();
        if (Intent?.GetBooleanExtra("recents", false) == true) { Intent.RemoveExtra("recents"); ShowRecents(); }
        OpenLink(Intent);
        if (EnsureMediaPermission()) _ = App.RefreshCollectionAsync();
        _ = Halcyon.Services.Listening.FlushAsync();   // listens that could not be sent last time
        if (App.Settings.CheckUpdates && Fmt.Now - App.Settings.UpdateChecked > 20 * 3600) _ = CheckForUpdate(false);
    }

    // ---------- updates ----------

    public string VersionName
    {
        get { try { return PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? "1.0.0"; } catch { return "1.0.0"; } }
    }

    /// <summary>Asks GitHub whether there is a newer Phoenix; if so, offers to open its download. Quiet unless asked for by hand.</summary>
    public async Task CheckForUpdate(bool byHand)
    {
        try
        {
            if (byHand) App.SetStatus("asking GitHub…");
            var release = await Halcyon.Services.Updates.CheckAsync(".apk");
            App.Settings.UpdateChecked = Fmt.Now;
            App.SetStatus("");
            var mine = Halcyon.Services.Updates.ParseVersion(VersionName) ?? new Version(1, 0, 0);
            if (release == null) { if (byHand) Ui.Alert(this, "No release has been published yet."); return; }
            if (release.Version <= mine) { if (byHand) Ui.Alert(this, $"You have the newest version ({VersionName})."); return; }
            if (!byHand) { App.SetStatus($"Phoenix {release.VersionText} is available: settings → updates"); return; }
            var where = release.FileUrl != "" ? release.FileUrl : release.Page;
            Ui.Confirm(this, $"Phoenix {release.VersionText} is available (you have {VersionName}).\n\n" +
                             (release.FileUrl != "" ? "Open the download? Android then asks whether to install it." : "It has no Android file attached; open its page?"),
                "Open", () => StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(where))));
        }
        catch (Exception ex) { App.SetStatus(""); Halcyon.Services.AppLog.Warn("looking for updates failed: " + ex.Message); if (byHand) Ui.Alert(this, "Couldn't check for updates.\n\n" + ex.Message); }
    }

    // ---------- backup and restore (Android's own file picker says where) ----------

    public void StartBackup()
    {
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("application/octet-stream");
        i.PutExtra(Intent.ExtraTitle, Halcyon.Services.Backup.SuggestedName);
        try { StartActivityForResult(i, ReqBackup); } catch (Exception ex) { Ui.Alert(this, ex.Message); }
    }

    /// <summary>Saves the logs as a zip where you choose (Android's own file picker), to send when something goes wrong.</summary>
    public void StartLogExport()
    {
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("application/zip");
        i.PutExtra(Intent.ExtraTitle, Halcyon.Services.AppLog.SuggestedName);
        try { StartActivityForResult(i, ReqLogs); } catch (Exception ex) { Ui.Alert(this, ex.Message); }
    }

    /// <summary>Android's own log of what Phoenix printed (ExoPlayer's errors land there), most recent last.</summary>
    static string SystemLog()
    {
        try
        {
            var proc = Java.Lang.Runtime.GetRuntime()!.Exec(new[] { "logcat", "-d", "-v", "time", "-t", "3000", "--pid", Android.OS.Process.MyPid().ToString() })!;
            using var r = new StreamReader(proc.InputStream!);
            return r.ReadToEnd();
        }
        catch (Exception ex) { return "Android's log couldn't be read: " + ex.Message; }
    }

    void WriteLogs(Android.Net.Uri uri)
    {
        var lib = App.Lib;
        var about = Halcyon.Services.AppLog.About("Phoenix for Android", VersionName,
            ("Device", $"{Build.Manufacturer} {Build.Model} ({App.DeviceKind}), Android {Build.VERSION.Release} (API {(int)Build.VERSION.SdkInt})"),
            ("Library", $"{lib.Tracks.Count:N0} songs, {lib.Albums.Count:N0} albums, {lib.Videos.Count:N0} videos"),
            ("Paired with a PC", App.Sync.IsPaired ? "yes" : "no"));
        using var to = ContentResolver!.OpenOutputStream(uri) ?? throw new Exception("That place can't be written to.");
        using var memory = new MemoryStream();
        Halcyon.Services.AppLog.Export(memory, about, texts: new[] { ("android.log", SystemLog()) });
        memory.Position = 0;
        memory.CopyTo(to);
        Ui.Toast(this, $"Logs saved ({Math.Max(1, memory.Length / 1024)} KB).");
    }

    public void StartRestore()
    {
        var i = new Intent(Intent.ActionOpenDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("*/*");
        try { StartActivityForResult(i, ReqRestore); } catch (Exception ex) { Ui.Alert(this, ex.Message); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == ReqHome) { HomeScreen.KeepWallpaper(this); MenuChanged(); return; }
        // Android's "save this network?" or "turn Bluetooth on?" closed: the page shows how things are now
        if (requestCode == ReqConnections) { HalcyonApp.Main.PostDelayed(() => { if (_stack.Count > 0 && !IsDestroyed) _stack[^1].Reload(); }, 600); return; }   // Android's "choose a home app" closed, whichever way
        if (resultCode != Result.Ok || data?.Data is not { } uri) return;
        try
        {
            if (requestCode == ReqLogs) WriteLogs(uri);
            else if (requestCode == ReqBackup)
            {
                using var to = ContentResolver!.OpenOutputStream(uri) ?? throw new Exception("That place can't be written to.");
                using var memory = new MemoryStream();
                Halcyon.Services.Backup.Write(memory);
                memory.Position = 0;
                memory.CopyTo(to);
                Ui.Toast(this, $"Backed up ({Math.Max(1, memory.Length / 1024)} KB).");
            }
            else if (requestCode == ReqRestore)
            {
                using var from = ContentResolver!.OpenInputStream(uri) ?? throw new Exception("That file can't be read.");
                using var memory = new MemoryStream();
                from.CopyTo(memory);
                memory.Position = 0;
                var m = Halcyon.Services.Backup.Stage(memory);
                var when = DateTime.TryParse(m.Created, out var made) ? made.ToString("f") : m.Created;
                Ui.Dialog(this)
                    .SetMessage($"Restore the backup made on {when} ({m.Device})?\n\nIt holds {m.Songs:N0} songs' details and {m.Playlists} playlists. The collection details and settings on this phone are replaced by the ones in the backup, and Phoenix restarts. Your music files are not touched.")!
                    .SetPositiveButton("Restore", (_, _) => Restart())!
                    .SetNegativeButton("Cancel", (_, _) => Halcyon.Services.Backup.Discard())!
                    .SetOnCancelListener(new CancelAction(Halcyon.Services.Backup.Discard))!
                    .Show();
            }
        }
        catch (Exception ex) { Halcyon.Services.Backup.Discard(); Ui.Alert(this, ex.Message); }
    }

    class CancelAction(Action act) : Java.Lang.Object, IDialogInterfaceOnCancelListener
    {
        public void OnCancel(IDialogInterface? dialog) => act();
    }

    /// <summary>Closes Phoenix and starts it again (a restored library is put in place on the way back in).</summary>
    void Restart()
    {
        P.Stop();
        var launch = PackageManager!.GetLaunchIntentForPackage(PackageName!)!;
        launch.AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask);
        StartActivity(launch);
        Java.Lang.Runtime.GetRuntime()!.Exit(0);
    }

    protected override void OnDestroy()
    {
        if (_safe) { base.OnDestroy(); return; }
        App.Lib.Changed -= OnLibraryChanged;
        App.Lib.RatingsChanged -= OnRatingsChanged;
        App.Lib.TagsChanged -= OnLibraryChanged;
        App.Lib.BookmarksChanged -= OnLibraryChanged;
        P.CurrentChanged -= OnPlayerChanged;
        P.StateChanged -= OnPlayerChanged;
        P.QueueChanged -= OnLibraryChanged;
        P.Error -= OnPlayerError;
        App.Status -= OnStatus;
        App.Downloads.Changed -= OnDownloadsChanged;
        App.Downloads.Progressed -= OnDownloadProgress;
        Live.Remove(this);
        // pages that were listening to something (Wi-Fi, Bluetooth) stop, as they do when they are gone back from
        foreach (var page in _stack) { try { page.Closed?.Invoke(); } catch { } }
        if (_screenOff != null) { try { UnregisterReceiver(_screenOff); } catch { } _screenOff = null; }
        if (Live.Count == 0) HalcyonApp.Engine.SetSurface(null);
        if (_back != null && Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu) { OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_back); _back = null; }
        base.OnDestroy();
        HalcyonApp.TidyUpSoon();   // this window's views are let go of now, not whenever memory next runs short
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        // Home pressed while Phoenix (as the home screen) is already in front: back to the menu, as a home screen does.
        // Coming back from another app, it is left where it was.
        // Home pressed inside Phoenix goes to the menu (from another app it comes back to where Phoenix was left,
        // unless that was the page of open apps, which is only ever passed through)
        var onRecents = _recents != null && _stack.Count > 0 && _stack[^1] == _recents;
        if (intent?.HasCategory(Intent.CategoryHome) == true && (HasWindowFocus || onRecents)) { CloseOverlays(); Navigate("home", !onRecents); if (_rail == null && _stack.Count > 0) _stack[0].ToTop(); }
        if (intent?.GetStringExtra("pivot") is { } pivot) Navigate(pivot);
        if (intent?.GetBooleanExtra("nowplaying", false) == true) ShowNowPlaying();
        if (intent?.GetBooleanExtra("recents", false) == true) ShowRecents();
        OpenLink(intent);
    }

    /// <summary>phoenix://pair?host=192.168.1.20:47800&amp;t=… from the QR code on the computer: pair with it.</summary>
    void OpenLink(Intent? intent)
    {
        var data = intent?.Data;
        if (data == null || data.Scheme != "phoenix" || data.Host != "pair") return;
        intent!.SetData(null);   // once only, not again when the screen turns
        var host = data.GetQueryParameter("host") ?? "";
        var token = data.GetQueryParameter("t") ?? "";
        if (host == "" || token == "") { Ui.Alert(this, "That pairing link is incomplete. Scan the QR code on the computer again."); return; }
        SyncScreen.PairFromLink(this, host, token);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (_safe) return;
        _inFront = true;
        // something went wrong while starting, but Phoenix carried on: said once
        if (HalcyonApp.Trouble != "") { var what = HalcyonApp.Trouble; HalcyonApp.TroubleShown(); Ui.Alert(this, what); }
        _resumed = true;
        _ = Task.Run(App.Downloads.Kick);   // downloads that stopped because the server was away try again
        if (_shade != null) LockDown.Apply(this);   // a phone handed over to Phoenix: Android's own bars and switcher stay off
        // come back to while the phone is still locked (Phoenix was restarted meanwhile): the lock screen, not the library
        if (_lock != null && !_lock.Locked && HomeScreen.LockOn(this) && GetSystemService(KeyguardService) is KeyguardManager { IsKeyguardLocked: true }) _lock.Show();
        if (_allFilesAsked && HasAllFilesAccess) { _allFilesAsked = false; _ = App.RefreshCollectionAsync(); }
        OnPlayerChanged();
        HalcyonApp.Main.RemoveCallbacks(_tick);
        HalcyonApp.Main.Post(_tick);
        _ = SyncScreen.AutoSync(this);   // the phone keeps itself up to date with the PC
        _remoteIcon.Visibility = App.Sync.IsPaired ? ViewStates.Visible : ViewStates.Gone;
        _remote.Resume();
        if (_stack.Count > 0 && _stack[^1].FollowsPhone) _stack[^1].Reload();   // back from one of Android's pages: how things are now
    }

    protected override void OnPause()
    {
        _resumed = false;
        _scanner?.Close();   // the camera is let go of
        _remote.Pause();
        HalcyonApp.Main.RemoveCallbacks(_tick);
        P.SaveEpisodePosition();
        App.RememberQueue();   // Android may close Phoenix while it's away: the queue is kept to pick up again
        _reader.Pause();
        try { App.Settings.Save(); } catch { }
        base.OnPause();
    }

    /// <summary>On a phone (or in a small window): the menu's words fill the window Phoenix is in now.</summary>
    void SizeMenu()
    {
        var dm = Resources!.DisplayMetrics!;
        Th.MenuW = Math.Min(dm.WidthPixels, Th.ScreenW);
        Th.MenuH = Math.Max(dm.HeightPixels - Th.Dp(70), Th.Dp(420));   // room for the mini player under the menu
    }

    /// <summary>The menu's words are sized to the rail: its width, and the window's height now.</summary>
    void SizeRail()
    {
        Th.MenuW = Th.Dp(250);
        Th.MenuH = Resources!.DisplayMetrics!.HeightPixels + Th.Dp(40);
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        // turned between a tablet's two layouts (or a big phone unfolded): the screen is laid out again, in the same section
        if (Th.IsWide(this) != (_rail != null)) { Intent!.PutExtra("pivot", _pivot); Recreate(); return; }
        if (_rail != null && _stack.Count > 0) { SizeRail(); _stack[0].Reload(); }
        else if (_rail == null && _stack.Count > 0) { SizeMenu(); _stack[0].Reload(); }
        _now.SetLandscape(newConfig.Orientation == Android.Content.Res.Orientation.Landscape);
        _remote.Arrange();
        // the phone switched between light and dark: a theme that follows it is redrawn
        if (App.Settings.Theme == "system" && Th.SystemIsDark(this) != Th.Dark) { Th.Apply("system", this); Recreate(); }
    }

    // ---------- navigation ----------

    Page Root(string pivot) => pivot switch
    {
        "music" => Screens.Music(this),
        "videos" => Screens.Videos(this),
        "pictures" => Screens.Pictures(this),
        "podcasts" => Screens.Podcasts(this),
        "books" => BookScreens.Books(this),
        "playlists" => Screens.Playlists(this),
        "radio" => MoreScreens.Radio(this),
        "settings" => SettingsScreen.Build(this),
        "apps" => HomeScreen.AppsPage(this),
        _ => Screens.Quickplay(this)
    };

    /// <summary>The home screen: the sections as one tall column of big lowercase words, like the menu of a Zune player.</summary>
    Page Home()
    {
        var page = new Page(this);
        if (_rail == null)
        {
            (_topBar.Parent as ViewGroup)?.RemoveView(_topBar);
            page.AddView(_topBar, 0, Ui.Fill());
        }
        return page.List(() =>
        {
            var rows = new List<Row>();
            foreach (var name in Pivots)
            {
                // as the home screen: the apps put on the main screen and the camera come just above "apps"
                if (name == "apps") rows.AddRange(HomeScreen.MenuRows(this, () => _pivot == ""));
                rows.Add(new Row
                {
                    Kind = RowKind.Menu, Title = name,
                    IsCurrent = () => _pivot == "" || name == _pivot,   // the section last visited stays bright, the rest recede
                    Click = () => Navigate(name)
                });
            }
            return rows;
        });
    }

    /// <summary>Goes to a section ("music", "videos"…) from the home menu, or back to the menu itself ("home").</summary>
    public void Navigate(string pivot, bool animate = true)
    {
        // On a phone the menu is kept as it is, where it was scrolled to: only the pages over it go. (Tearing it down
        // and building it again made the whole screen flash.) Beside the rail on a tablet everything is laid out afresh.
        var keepMenu = _rail == null && _stack.Count > 0;
        for (var i = _stack.Count - 1; i >= (keepMenu ? 1 : 0); i--)
        {
            var gone = _stack[i];
            gone.Animate()?.Cancel();
            _stack.RemoveAt(i);
            gone.Closed?.Invoke();
        }
        if (keepMenu)
        {
            for (var i = _content.ChildCount - 1; i >= 0; i--)
                if (_content.GetChildAt(i) != _stack[0]) _content.RemoveViewAt(i);
            _stack[0].Visibility = ViewStates.Visible;
        }
        else
        {
            _content.RemoveAllViews();
            _rail?.RemoveAllViews();
        }
        // beside the menu there is always a section on show: the one last visited, or quickplay
        if (_rail != null && !Pivots.Contains(pivot)) pivot = Pivots.Contains(_pivot) ? _pivot : "quickplay";
        if (Pivots.Contains(pivot)) _pivot = pivot;
        if (!keepMenu)
        {
            _stack.Add(Home());
            if (_rail != null) _rail.AddView(_stack[0]); else _content.AddView(_stack[0]);
        }
        if (Pivots.Contains(pivot)) Push(Root(pivot), animate && _rail == null);
        else if (keepMenu) _stack[0].Reload();
    }

    /// <summary>How many pages stay put at the bottom of the stack: the menu, and beside it on a wide screen the section's first page.</summary>
    int Base => _rail != null ? 2 : 1;

    /// <summary>Puts a page on top. It slides in from the right, or (the page of open apps, whose button is on that side) from the left.</summary>
    public void Push(Page page, bool animate = true, bool fromLeft = false)
    {
        HideKeyboard();
        var under = _stack.Count > 0 && !(_rail != null && _stack.Count == 1) ? _stack[^1] : null;
        _stack.Add(page);
        _content.AddView(page);
        if (_rail != null && _stack.Count == 2) page.HideBack();
        // the page underneath is only taken away once this one covers it (or was gone from the top meanwhile)
        void Cover() { if (under != null && _stack.Count > 0 && _stack[^1] != under) under.Visibility = ViewStates.Gone; }
        if (!animate) { page.Alpha = 1; page.TranslationX = 0; Cover(); return; }
        // it comes in whole from the right-hand edge, over the screen before it: a page that faded in let the menu's big
        // words show through it on the way
        page.Alpha = 1;
        page.TranslationX = Math.Max(_content.Width, Th.Dp(200)) * (fromLeft ? -1 : 1);
        page.Animate()!.TranslationX(0).SetDuration(230).SetInterpolator(Ease)!.WithLayer()!.WithEndAction(new Java.Lang.Runnable(Cover)).Start();
    }

    static readonly Android.Views.Animations.DecelerateInterpolator Ease = new(2f);

    public void Pop()
    {
        if (_stack.Count <= Base) return;
        var top = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        HideKeyboard();
        var now = _stack[^1];
        now.Animate()?.Cancel();
        now.Alpha = 1;
        now.TranslationX = 0;
        now.Visibility = ViewStates.Visible;
        now.Reload();
        // the page on top slides away over the one it uncovers, and is only then taken out
        top.Animate()?.Cancel();
        // (the page of open apps goes back the way it came, to the left)
        top.Animate()!.TranslationX(Math.Max(_content.Width, Th.Dp(200)) * (top == _recents ? -1 : 1)).SetDuration(200).SetInterpolator(new Android.Views.Animations.AccelerateInterpolator(1.3f))!.WithLayer()!.WithEndAction(new Java.Lang.Runnable(() =>
        {
            _content.RemoveView(top);
            top.Closed?.Invoke();
        })).Start();
    }

    /// <summary>
    /// The lock screen went up or came down. While it is up nothing is being typed into: a keyboard that was open is
    /// put away, the box it was typing into is let go of, and Android is told not to bring one back with the window.
    /// </summary>
    public void NoKeyboardWhileLocked(bool locked)
    {
        try
        {
            if (locked)
            {
                HideKeyboard();
                CurrentFocus?.ClearFocus();
            }
            Window?.SetSoftInputMode(SoftInput.AdjustResize | (locked ? SoftInput.StateAlwaysHidden : SoftInput.StateUnspecified));
        }
        catch { }
    }

    void HideKeyboard()
    {
        var imm = (Android.Views.InputMethods.InputMethodManager?)GetSystemService(InputMethodService);
        imm?.HideSoftInputFromWindow(_content.WindowToken, 0);
    }

    /// <summary>What the system back button or gesture does: close the top-most thing, and only leave the app from the home menu.</summary>
    void GoBack()
    {
        if (_lock?.Locked == true) return;   // back doesn't unlock
        if (_scanner?.IsOpen == true) { _scanner.Close(); return; }
        if (_shade?.IsOpen == true) _shade.Close();
        else if (_reader.IsOpen) _reader.Close();
        else if (_viewer.IsOpen) _viewer.Close();
        else if (_remote.IsOpen) _remote.Close();
        else if (_now.IsOpen) HideNowPlaying();
        else if (_stack.Count > Base) Pop();
        else if (!HomeScreen.IsHome(this)) MoveTaskToBack(true);   // keep playing in the background; as the home screen there is nowhere further back
    }

    /// <summary>As the home screen, Android's status bar is hidden (Phoenix draws its own line). A swipe from the very top still brings Android's back for a moment.</summary>
    void HideAndroidBar()
    {
        if (_shade == null) return;
#pragma warning disable CA1416, CA1422
        // the window keeps the strip beside the camera cut-out, which Android would otherwise leave black
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
        {
            var at = Window!.Attributes!;
            at.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            Window.Attributes = at;
        }
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            if (Window!.InsetsController is { } c)
            {
                c.Hide(WindowInsets.Type.StatusBars());
                c.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else Window!.DecorView.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.Fullscreen | SystemUiFlags.ImmersiveSticky);
#pragma warning restore CA1416, CA1422
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideAndroidBar();
        // something of Android's came over Phoenix while it is still the app in front: if that is Android's pull-down, it
        // is closed again (when the user has let Phoenix do so; Phoenix's own pull-down is the one to use)
        else if (_shade != null && _resumed) Guard.DismissShade();
    }

    /// <summary>A swipe down from the top of the screen pulls Phoenix's panel down; a swipe up on the panel puts it away.</summary>
    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        // a touch anywhere but the box being typed in puts the keyboard away (it used to stay up over the results)
        if (e?.ActionMasked == MotionEventActions.Down && CurrentFocus is EditText box)
        {
            var at = new int[2];
            box.GetLocationOnScreen(at);
            if (e.RawX < at[0] || e.RawX > at[0] + box.Width || e.RawY < at[1] || e.RawY > at[1] + box.Height)
            {
                var imm = (Android.Views.InputMethods.InputMethodManager?)GetSystemService(InputMethodService);
                imm?.HideSoftInputFromWindow(box.WindowToken, 0);
                box.ClearFocus();
            }
        }
        if (_shade != null && e != null && _lock?.Locked != true)
        {
            if (e.ActionMasked == MotionEventActions.Down) { _downY = e.RawY; _downX = e.RawX; }
            else if (e.ActionMasked == MotionEventActions.Move && _downY >= 0)
            {
                float dy = e.RawY - _downY, dx = Math.Abs(e.RawX - _downX);
                if (!_shade.IsOpen && _downY < Th.Dp(44) && dy > Th.Dp(40) && dy > dx * 1.5f) { _downY = -1; _shade.Open(); }
                else if (_shade.IsOpen && -dy > Th.Dp(90) && -dy > dx * 2f && _shade.SwipeCloses(_downY)) { _downY = -1; _shade.Close(); }
            }
        }
        return base.DispatchTouchEvent(e);
    }

#pragma warning disable CA1416
    /// <summary>Keeps the screen clear of the navigation buttons, the camera cut-out and the keyboard, and gives the room at the top to Phoenix's own line.</summary>
    class TopInsets(View root, Action<int> top) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
        {
            var i = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
            root.SetPadding(i.Left, 0, i.Right, i.Bottom);
            top(i.Top);
            return WindowInsets.Consumed!;
        }
    }
#pragma warning restore CA1416

    /// <summary>Phoenix's own code scanner (from the pull-down).</summary>
    public void ShowScanner() => _scanner?.Open();

    // The phone's volume buttons, while Phoenix is on screen as the home screen: the music volume, shown in Phoenix's
    // own look rather than Android's panel.
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (_hud != null && keyCode is Keycode.VolumeUp or Keycode.VolumeDown && _hud != null)
        {
            try
            {
                var audio = (Android.Media.AudioManager)GetSystemService(AudioService)!;
                audio.AdjustStreamVolume(Android.Media.Stream.Music, keyCode == Keycode.VolumeUp ? Android.Media.Adjust.Raise : Android.Media.Adjust.Lower, 0);
                _hud.Show(audio.GetStreamVolume(Android.Media.Stream.Music), audio.GetStreamMaxVolume(Android.Media.Stream.Music));
                _shade?.Update();
            }
            catch { }
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e) =>
        (_hud != null && keyCode is Keycode.VolumeUp or Keycode.VolumeDown && _hud != null) || base.OnKeyUp(keyCode, e);

    /// <summary>The screen turned off: Phoenix's lock screen goes up, ready for when it comes on again.</summary>
    void ScreenWentOff()
    {
        _scanner?.Close();
        if (_lock == null || !HomeScreen.LockOn(this)) return;
        _shade?.Close();
        _lock.Show();
        // another app was in front: Phoenix comes forward, as a lock screen does (Android may not allow it; then that app stays)
        if (!_resumed)
            try { StartActivity(new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome).SetPackage(PackageName).AddFlags(ActivityFlags.NewTask)); } catch { }
    }

    /// <summary>Phoenix's lock screen was switched on or off: it may then be drawn over Android's own lock screen, or not.</summary>
    public void LockChanged()
    {
        if (_lock == null) return;
        try { if (Build.VERSION.SdkInt >= BuildVersionCodes.OMr1) SetShowWhenLocked(HomeScreen.LockOn(this)); } catch { }
    }

    void CloseOverlays()
    {
        _shade?.Close();
        if (_reader.IsOpen) _reader.Close();
        if (_viewer.IsOpen) _viewer.Close();
        if (_remote.IsOpen) _remote.Close();
        if (_now.IsOpen) HideNowPlaying();
        HideKeyboard();
    }

    /// <summary>The home menu gained or lost a section ("apps"): it is drawn again, and so is the page on show.</summary>
    Page? _recents;
    // Phoenix has been in front since before this press of the button. A press reaches here between a pause and a
    // resume when Phoenix was already in front, and between a start and a resume when it is coming back from behind
    // another app: so "in front" is from a resume until the next stop.
    bool _inFront;

    protected override void OnStop() { _inFront = false; base.OnStop(); }

    /// <summary>
    /// The recents button, in a system image where Phoenix is the app switcher (see Recents): the page of open apps.
    /// Pressed again while that page is in front, it goes to the app used last, as Android's own switcher does.
    /// </summary>
    public void ShowRecents()
    {
        if (!Recents.Works) return;
        // (and with the window in use: while Android is still animating another screen over this one, it has not
        // stopped yet, but it is not what the button was pressed on)
        if (_recents != null && _stack.Count > 0 && _stack[^1] == _recents && _inFront && HasWindowFocus)
        {
            var last = Recents.List(this, 1).FirstOrDefault();
            if (last != null) { Recents.Switch(last.Id); return; }
        }
        CloseOverlays();
        if (_recents != null && _stack.Contains(_recents)) Navigate("home", false);
        // Phoenix already in front: the page slides in from the left here. Coming from another app, Android slides the
        // whole of Phoenix in from the left instead (Java/RecentsService.java), with the page already in place.
        var slide = _inFront;
        _recents = Recents.Page(this);
        Push(_recents, slide, fromLeft: true);
    }

    /// <summary>An open app was switched to from the page of open apps: the page is put away behind it.</summary>
    public void LeaveRecents()
    {
        HalcyonApp.Main.PostDelayed(() =>
        {
            if (_recents != null && _stack.Count > 1 && _stack[^1] == _recents && !_inFront) GoBack();
        }, 600);
    }

    /// <summary>The menu and the page in front, drawn again in whichever Phoenix window is open (the phone's apps changed, a shortcut arrived).</summary>
    public static void RefreshMenus()
    {
        foreach (var a in Live.ToList()) { try { a.MenuChanged(); } catch { } }
    }

    public void MenuChanged()
    {
        if (_stack.Count == 0) return;
        _stack[0].Reload();
        if (_stack.Count > 1) _stack[^1].Reload();
    }

    // Android 13+ delivers back through this callback; apps built for Android 16 no longer get OnBackPressed at all.
    class BackCallback(MainActivity a) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => a.GoBack();
    }
    BackCallback? _back;

    void RegisterBack()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu || _back != null) return;
        _back = new BackCallback(this);
        OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, _back);   // 0 = PRIORITY_DEFAULT
    }

#pragma warning disable CS0672, CA1422
    public override void OnBackPressed() => GoBack();   // Android 12 and older
#pragma warning restore CS0672, CA1422

    public void ShowNowPlaying()
    {
        if (P.Current == null) return;
        HideKeyboard();
        _now.SetLandscape(Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape);
        _now.Open();
    }

    public void HideNowPlaying() => _now.Close();

    /// <summary>The remote for the paired PC.</summary>
    public void ShowRemote()
    {
        HideKeyboard();
        if (_now.IsOpen) _now.Close();
        _remote.Open();
    }

    public void ShowReader(Book b) => _reader.Open(b);

    public void ShowViewer(List<PictureItem> pics, int index, bool slideshow) => _viewer.Open(pics, index, slideshow);

    /// <summary>Draws everything again for a new theme or size; from a settings page, it comes back to that page.</summary>
    public void ApplyThemeAndRestart(string? settings = null)
    {
        if (settings != null) { Intent!.PutExtra("pivot", "settings"); Intent.PutExtra("settings", settings); }
        Recreate();
    }

    // ---------- mini player ----------

    View BuildMiniPlayer()
    {
        _miniArt = new ImageView(this);
        _miniArt.SetScaleType(ImageView.ScaleType.CenterCrop);
        _miniTitle = Ui.Text(this, "", 15, Th.Fg);
        _miniSub = Ui.Text(this, "", 12, Th.FgDim);
        _miniHeart = Ui.Icon(this, IconKind.Heart, Th.FgFaint, 20, () =>
        {
            if (P.Current?.Track is { } t) App.Lib.Rate(new[] { t }, t.Rating == 0 ? 1 : t.Rating == 1 ? -1 : 0);
        });
        _miniPlay = Ui.Icon(this, IconKind.Play, Th.Fg, 24, P.Toggle);
        var names = Ui.Column(this, _miniTitle, _miniSub);
        names.SetPadding(Th.Dp(12), 0, Th.Dp(4), 0);
        var row = Ui.RowOf(this);
        row.AddView(_miniArt, new LinearLayout.LayoutParams(Th.Dp(46), Th.Dp(46)));
        row.AddView(names, Ui.Weight());
        row.AddView(_miniHeart);
        row.AddView(_miniPlay);
        row.AddView(Ui.Icon(this, IconKind.Next, Th.Fg, 22, () => P.Next()));
        row.SetPadding(Th.Dp(16), Th.Dp(6), Th.Dp(4), Th.Dp(6));   // the cover in line with the lists above it
        row.Background = Ui.Ripple();
        row.Clickable = true;
        row.Click += (_, _) => ShowNowPlaying();

        _miniProgress = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        _miniProgress.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        _mini = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        _mini.SetBackgroundColor(Th.BgAlt);
        _mini.AddView(_miniProgress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Th.Dp(2)));
        _mini.AddView(row, Ui.Fill());
        return _mini;
    }

    void UpdateMini()
    {
        var cur = P.Current;
        _mini.Visibility = cur == null ? ViewStates.Gone : ViewStates.Visible;
        if (cur == null) return;
        _miniTitle.Text = cur.Title;
        _miniSub.Text = Fmt.Join(cur.Subtitle, cur.Album);
        Ui.SetIcon(_miniPlay, P.IsPlaying ? IconKind.Pause : IconKind.Play, Th.Fg);
        if (_miniArtFor != cur.ArtPath) { _miniArtFor = cur.ArtPath; Art.Into(_miniArt, cur.ArtPath, Th.Dp(96)); }
        var t = cur.Track;
        _miniHeart.Visibility = t == null ? ViewStates.Gone : ViewStates.Visible;
        if (t != null)
            Ui.SetIcon(_miniHeart, t.Rating > 0 ? IconKind.HeartFull : t.Rating < 0 ? IconKind.HeartBroken : IconKind.Heart,
                t.Rating > 0 ? Th.Accent : t.Rating < 0 ? Th.FgDim : Th.FgFaint);
    }

    void Tick()
    {
        if (!_resumed) return;
        if (P.Current != null)
        {
            long pos = P.PositionMs, dur = P.DurationMs;
            _miniProgress.Progress = dur > 0 ? (int)Math.Clamp(pos * 1000 / dur, 0, 1000) : 0;
            _now.Tick();
        }
        _shade?.Update();
        _lock?.Update();
        HalcyonApp.Main.PostDelayed(_tick, 500);
    }

    // ---------- events from the shared core (all on the main thread) ----------

    void OnPlayerChanged()
    {
        UpdateMini();
        _now.Update();
        _shade?.Update();
        _lock?.Update();
        if (_stack.Count > 0) _stack[^1].Repaint();
    }

    void OnRatingsChanged()
    {
        UpdateMini();
        _now.Update();
        if (_stack.Count == 0) return;
        if (_stack[^1].ReloadOnRatings) _stack[^1].Reload(); else _stack[^1].Repaint();
    }

    void OnLibraryChanged()
    {
        // A scan reports in batches; fold bursts into one rebuild of the visible screen.
        if (_reloadQueued) return;
        _reloadQueued = true;
        HalcyonApp.Main.PostDelayed(() =>
        {
            _reloadQueued = false;
            if (_stack.Count > 0 && !IsDestroyed) _stack[^1].Reload();
        }, 150);
    }

    // a song arrived, was removed or is waiting: the marks in the list on screen follow (raised on any thread)
    void OnDownloadsChanged() => HalcyonApp.Main.Post(OnLibraryChanged);

    // how far the song being downloaded has got: only the downloads page shows it
    void OnDownloadProgress() => HalcyonApp.Main.Post(() => { if (_stack.Count > 0 && !IsDestroyed && _stack[^1].ShowsDownloads) _stack[^1].Reload(); });

    void OnPlayerError(string message)
    {
        if (message == "") return;
        Ui.Toast(this, message);
        Halcyon.Services.AppLog.Warn($"playback: {message}" + (P.Current is { } c ? $" · {c.Title}" : ""));
    }

    // a message about something done fades after ten seconds; one about work still going on ("sync: copying…") stays
    void OnStatus(string text) => HalcyonApp.Main.Post(() =>
    {
        if (IsDestroyed) return;
        _status.Text = text;
        HalcyonApp.Main.RemoveCallbacks(_clearStatus);
        var t = text.TrimEnd();
        if (t != "" && !t.EndsWith("…") && !t.EndsWith("...") && !t.StartsWith("sync: ")) HalcyonApp.Main.PostDelayed(_clearStatus, 10000);
    });

    Java.Lang.Runnable? _clearStatusRunnable;
    Java.Lang.Runnable _clearStatus => _clearStatusRunnable ??= new Java.Lang.Runnable(() => { if (!IsDestroyed) _status.Text = ""; });

    // ---------- permissions ----------

    static string[] MediaPermissions => Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
        ? new[] { Android.Manifest.Permission.ReadMediaAudio, Android.Manifest.Permission.ReadMediaVideo, Android.Manifest.Permission.ReadMediaImages, Android.Manifest.Permission.PostNotifications }
        : new[] { Android.Manifest.Permission.ReadExternalStorage };

    /// <summary>True when on-device media can be read; otherwise asks (the scan runs when the answer arrives).</summary>
    public bool EnsureMediaPermission()
    {
        var missing = MediaPermissions.Where(p => CheckSelfPermission(p) != Permission.Granted).ToArray();
        // Notifications are nice to have; only the media permissions gate scanning.
        if (missing.All(p => p == Android.Manifest.Permission.PostNotifications) && _askedMedia) return true;
        if (missing.Length == 0) return true;
        _askedMedia = true;
        RequestPermissions(missing, ReqMedia);
        return false;
    }
    bool _askedMedia, _allFilesAsked;

    /// <summary>EPUB and PDF files are not media, so Android only lets an app read them from shared storage with "all files access".</summary>
    public bool HasAllFilesAccess => Build.VERSION.SdkInt < BuildVersionCodes.R || Android.OS.Environment.IsExternalStorageManager;

    public void AskAllFilesAccess() => Ui.Confirm(this,
        "To read ebooks (EPUB and PDF) from your folders, Android needs you to allow Phoenix \"all files access\". " +
        "Phoenix only reads the folders you add. Audiobooks don't need it.\n\nOpen the setting now?", "Open setting", () =>
        {
            _allFilesAsked = true;
            try { StartActivity(new Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission, Android.Net.Uri.Parse("package:" + PackageName))); }
            catch { StartActivity(new Intent(Android.Provider.Settings.ActionManageAllFilesAccessPermission)); }
        });

    public bool HasAudioPermission => CheckSelfPermission(Android.Manifest.Permission.RecordAudio) == Permission.Granted;

    /// <summary>The visualizer taps the app's own audio output, which Android gates behind the microphone permission.</summary>
    public bool EnsureAudioPermission()
    {
        if (HasAudioPermission) return true;
        RequestPermissions(new[] { Android.Manifest.Permission.RecordAudio }, ReqAudio);
        return false;
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == ReqConnections) { if (_stack.Count > 0) _stack[^1].Reload(); }
        else if (requestCode == ReqCamera) { if (grantResults.Length > 0 && grantResults[0] == Permission.Granted) _scanner?.Open(); }
        else if (requestCode == ReqMedia) _ = App.RefreshCollectionAsync();   // scans what it can; servers sync either way
        else if (requestCode == ReqAudio && grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            if (App.Settings.Visualizer == 0) App.Settings.Visualizer = 1;
            _now.Update();
            if (_stack.Count > 0) _stack[^1].Reload();
        }
    }
}

/// <summary>
/// Where Android sends an app's request to put a shortcut on the home screen ("add to Home screen" in a browser, a
/// contact, a playlist in another app) when Phoenix is the home app. It has nothing to show: the shortcut goes on the
/// main screen and this closes. It is kept out of Phoenix's own task, so the app that asked stays in front.
/// </summary>
[Activity(Name = "com.halcyon.player.PinActivity", Exported = true, NoHistory = true, ExcludeFromRecents = true, TaskAffinity = "", Theme = "@android:style/Theme.Translucent.NoTitleBar")]
[IntentFilter(new[] { "android.content.pm.action.CONFIRM_PIN_SHORTCUT" })]
public class PinActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (Intent == null || !HomeScreen.AcceptPin(this, Intent)) Ui.Toast(this, "Phoenix's main screen takes shortcuts, not widgets.");
        Finish();
    }
}
