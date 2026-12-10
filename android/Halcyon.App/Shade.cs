using Android.Content;
using Android.Media;
using Android.OS;
using Android.Views;
using Halcyon.Core;

namespace Halcyon.Droid;

/// <summary>
/// Phoenix's own status line and pull-down panel, used while Phoenix is the phone's home screen. Android's status bar
/// and its pull-down can't be restyled by an app, so in that mode Phoenix hides Android's bar and draws these in its
/// own theme: a thin line with the time and the battery, and, pulled down from it, a panel with the time and date, the
/// battery, volume, brightness and what is playing.
/// </summary>
public class ShadeView : LinearLayout
{
    readonly MainActivity _a;
    readonly TextView _time, _date, _battery, _title, _sub, _brightnessAsk, _wifi, _bluetooth, _notesAsk, _notesClear;
    readonly LinearLayout _notes;
    readonly ScrollView _notesScroll;
    bool _notesStale = true;
    /// <summary>The slider has finer steps than the phone's volume, so it follows the finger smoothly.</summary>
    const int Fine = 20;
    readonly List<(TextView Word, Func<bool>? On)> _switches = new();
    readonly SeekBar _volume, _brightness;
    readonly ImageView _play;
    readonly View _playing;
    readonly AudioManager _audio;

    /// <summary>The thin line along the top of every screen: the time on the left, the battery on the right.</summary>
    public readonly LinearLayout Strip;
    readonly TextView _stripTime, _stripBattery;

    static Player P => App.Player;

    public ShadeView(MainActivity a) : base(a)
    {
        _a = a;
        _audio = (AudioManager)a.GetSystemService(Context.AudioService)!;
        Orientation = Android.Widget.Orientation.Vertical;
        SetBackgroundColor(Th.Bg);
        Clickable = true;
        Visibility = ViewStates.Gone;
        SetPadding(0, Th.Dp(30), 0, 0);

        _stripTime = Ui.Text(a, "", 12, Th.FgDim, Th.Medium);
        _stripBattery = Ui.Text(a, "", 12, Th.FgDim, Th.Medium);
        Strip = Ui.RowOf(a);
        Strip.AddView(_stripTime, Ui.Weight());
        Strip.AddView(_stripBattery);
        Strip.SetPadding(Th.Dp(16), Th.Dp(4), Th.Dp(16), Th.Dp(2));
        Strip.SetGravity(GravityFlags.CenterVertical);
        Strip.Clickable = true;
        Strip.Click += (_, _) => Open();

        _time = Ui.Text(a, "", 76, Th.Fg, Th.Light);
        _time.SetIncludeFontPadding(false);
        _date = Ui.Text(a, "", 18, Th.FgDim, Th.Light);
        _battery = Ui.Text(a, "", 14, Th.FgDim);
        var head = Ui.Column(a, _time, _date, _battery);
        head.SetPadding(Th.Dp(20), 0, Th.Dp(20), Th.Dp(10));
        AddView(head, Ui.Fill());

        SeekBar Slider(int max)
        {
            var s = new SeekBar(a) { Max = max };
            s.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
            s.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
            s.SetPadding(Th.Dp(22), Th.Dp(8), Th.Dp(22), Th.Dp(8));
            return s;
        }

        // quick switches, as words: bright while on. The ones Android lets this Phoenix flip.
        var switches = new FlowLayout(a);
        switches.SetPadding(Th.Dp(10), 0, Th.Dp(10), Th.Dp(4));
        void Switch(string name, Func<bool>? on, Action tap)
        {
            var word = Ui.Text(a, name, 19, Th.Fg, Th.Light);
            word.SetPadding(Th.Dp(10), Th.Dp(7), Th.Dp(12), Th.Dp(7));
            word.Background = Ui.Ripple();
            word.Clickable = true;
            word.Click += (_, _) => { tap(); Update(); HalcyonApp.Main.PostDelayed(() => Update(), 400); };
            switches.AddView(word);
            _switches.Add((word, on));
        }
        if (Quick.HasTorch(a)) Switch("flashlight", () => Quick.TorchOn, () => Quick.SetTorch(a, !Quick.TorchOn));
        Switch("scan a code", null, () => { Close(); a.ShowScanner(); });
        Switch("rotate", () => Quick.Rotates(a), () => Quick.ToggleRotate(a));
        Switch("do not disturb", () => Quick.Quiet(a), () => Quick.ToggleQuiet(a));
        Switch("vibrate", () => Quick.Vibrates(a), () => Quick.ToggleVibrate(a));
        // the ones Android keeps for the system's own apps: there in a system image built around Phoenix
        if (Phone.Can(a, "airplane")) Switch("airplane mode", () => Phone.On(a, "airplane"), () => Phone.Toggle(a, "airplane"));
        if (Phone.Can(a, "location")) Switch("location", () => Phone.On(a, "location"), () => Phone.Toggle(a, "location"));
        Switch("dark", () => Th.Dark, () =>
        {
            var s = Halcyon.Core.App.Settings;
            s.Theme = Th.Dark ? "light" : "dark"; s.ThemePicked = true; s.Save();
            a.ApplyThemeAndRestart();
        });
        AddView(switches, Ui.Fill());

        AddView(Ui.Caption(a, "VOLUME"), Ui.Fill());
        _volume = Slider(Math.Max(1, _audio.GetStreamMaxVolume(Android.Media.Stream.Music)) * Fine);
        _volume.ProgressChanged += (_, e) => { if (e.FromUser) try { _audio.SetStreamVolume(Android.Media.Stream.Music, (int)Math.Round(e.Progress / (double)Fine), 0); } catch { } };
        AddView(_volume, Ui.Fill());

        AddView(Ui.Caption(a, "BRIGHTNESS"), Ui.Fill());
        _brightness = Slider(255);
        _brightness.ProgressChanged += (_, e) => { if (e.FromUser) SetBrightness(Math.Max(4, e.Progress)); };
        AddView(_brightness, Ui.Fill());
        // Android only lets an app set the phone's brightness once it has been allowed to, on a settings page of its own
        _brightnessAsk = Ui.Link(a, "allow Phoenix to set the brightness…", () =>
        {
            try { a.StartActivity(new Intent(Android.Provider.Settings.ActionManageWriteSettings, Android.Net.Uri.Parse("package:" + a.PackageName))); }
            catch (Exception ex) { Ui.Toast(a, ex.Message); }
        }, true);
        _brightnessAsk.SetPadding(Th.Dp(20), Th.Dp(9), Th.Dp(20), Th.Dp(9));
        AddView(_brightnessAsk, Ui.Fill());

        // Wi-Fi and Bluetooth: how they are now; a tap opens Phoenix's page for it
        TextView Connection(string name, Action open)
        {
            var trail = Ui.Text(a, "", 14, Th.FgDim);
            var row = Ui.RowOf(a);
            row.AddView(Ui.Text(a, name, 17, Th.Fg), Ui.Weight());
            row.AddView(trail);
            row.SetPadding(Th.Dp(20), Th.Dp(10), Th.Dp(20), Th.Dp(10));
            row.Background = Ui.Ripple();
            row.Clickable = true;
            row.Click += (_, _) => open();
            AddView(row, Ui.Fill());
            return trail;
        }
        _wifi = Connection("wi-fi", () => { Close(); a.Push(Connections.WifiPage(a)); });
        _bluetooth = Connection("bluetooth", () => { Close(); a.Push(Connections.BluetoothPage(a)); });

        // what is playing, with its buttons
        _title = Ui.Text(a, "", 20, Th.Fg, Th.Light);
        _sub = Ui.Text(a, "", 13, Th.FgDim);
        var names = Ui.Column(a, _title, _sub);
        names.Clickable = true;
        names.Click += (_, _) => { Close(); a.ShowNowPlaying(); };
        _play = Ui.Icon(a, IconKind.Play, Th.Fg, 30, P.Toggle, 14);
        var buttons = Ui.RowOf(a, Ui.Icon(a, IconKind.Prev, Th.Fg, 26, P.Previous, 14), _play, Ui.Icon(a, IconKind.Next, Th.Fg, 26, () => P.Next(), 14));
        buttons.SetGravity(GravityFlags.Center);
        var playing = Ui.Column(a, Ui.Caption(a, "NOW PLAYING"), names, buttons);
        names.SetPadding(Th.Dp(20), 0, Th.Dp(20), Th.Dp(6));
        _playing = playing;
        AddView(playing, Ui.Fill());

        // notifications from the phone's other apps fill the rest of the panel, once Android has been told Phoenix may see them
        _notesClear = Ui.Link(a, "clear all", () => PhoneNotifications.ClearAll());
        _notesClear.SetTextSize(Android.Util.ComplexUnitType.Sp, 13 * Th.Scale);
        var notesHead = Ui.RowOf(a);
        notesHead.AddView(Ui.Caption(a, "NOTIFICATIONS"), Ui.Weight());
        notesHead.AddView(_notesClear);
        AddView(notesHead, Ui.Fill());
        _notesAsk = Ui.Link(a, "show the phone's notifications here…", () =>
        {
            // a system Phoenix switches it on itself (it is switched off again under settings → Notifications);
            // any other is allowed on Android's "notification access" page
            if (Phone.Can(a, "listener"))
            {
                var why = Phone.Set(a, "listener", "1");
                if (why == "") { HalcyonApp.Main.PostDelayed(() => Update(), 500); return; }
                Halcyon.Services.AppLog.Warn("switching the phone's notifications on from Phoenix failed: " + why);
            }
            try { a.StartActivity(new Intent(Android.Provider.Settings.ActionNotificationListenerSettings)); }
            catch (Exception ex) { Ui.Toast(a, ex.Message); }
        }, true);
        _notesAsk.SetPadding(Th.Dp(20), Th.Dp(9), Th.Dp(20), Th.Dp(9));
        AddView(_notesAsk, Ui.Fill());
        _notes = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Vertical };
        _notesScroll = new ScrollView(a);
        _notesScroll.AddView(_notes);
        AddView(_notesScroll, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _notesChanged = () => HalcyonApp.Main.Post(() => { _notesStale = true; if (IsOpen) Update(); });
        _torchChanged = () => Update();

        var handle = Ui.Text(a, "close", 14, Th.FgDim);
        handle.Gravity = GravityFlags.Center;
        handle.SetPadding(0, Th.Dp(14), 0, Th.Dp(18));
        handle.Clickable = true;
        handle.Background = Ui.Ripple();
        handle.Click += (_, _) => Close();
        AddView(handle, Ui.Fill());
    }

    // What the pull-down is told from outside its own window (the phone's notifications, the flashlight) it is told
    // only while it is on screen. These are kept by Phoenix as a whole, which outlives any one window: a pull-down
    // that stayed listed there after its window closed was never let go of, and its whole window with it (one more
    // each time the theme changed or the page of open apps was opened afresh).
    readonly Action _notesChanged, _torchChanged;

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        PhoneNotifications.Changed -= _notesChanged;
        PhoneNotifications.Changed += _notesChanged;
        Quick.WatchTorch(_a, _torchChanged);
        _notesStale = true;   // whatever came and went while it was away
    }

    protected override void OnDetachedFromWindow()
    {
        PhoneNotifications.Changed -= _notesChanged;
        Quick.UnwatchTorch(_torchChanged);
        base.OnDetachedFromWindow();
    }

    /// <summary>The room at the top of the screen that Android's bar used to take: the line is centred in it, and the panel starts below it.</summary>
    public void SetTopRoom(int px)
    {
        Strip.SetMinimumHeight(px);
        SetPadding(0, Math.Max(px, Th.Dp(30)), 0, 0);
    }

    public bool IsOpen => Visibility == ViewStates.Visible;

    public void Open()
    {
        if (IsOpen) return;
        Update(true);
        Visibility = ViewStates.Visible;
        TranslationY = -Math.Max(Height, _a.Resources!.DisplayMetrics!.HeightPixels);
        Animate()!.TranslationY(0).SetDuration(240).SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.6f))!.WithLayer()!.Start();
    }

    public void Close()
    {
        if (!IsOpen) return;
        Animate()!.TranslationY(-Height).SetDuration(180).WithLayer()!.WithEndAction(new Java.Lang.Runnable(() => { Visibility = ViewStates.Gone; TranslationY = 0; })).Start();
    }

    /// <summary>Called about twice a second while Phoenix is on show, and when the song or its state changes.</summary>
    public void Update(bool all = false)
    {
        var now = DateTime.Now;
        var time = now.ToString(Android.Text.Format.DateFormat.Is24HourFormat(_a) ? "H:mm" : "h:mm");
        if (_stripTime.Text != time) _stripTime.Text = time;
        var battery = HomeScreen.Battery(_a);
        if (_stripBattery.Text != battery) _stripBattery.Text = battery;
        if (!IsOpen && !all) return;

        _time.Text = time;
        _date.Text = now.ToString("dddd, MMMM d").ToLowerInvariant();
        _battery.Text = battery == "" ? "" : "battery " + battery;
        // the slider is only moved when the phone's volume is no longer the step it shows (the buttons, another app)
        if (!_volume.Pressed)
            try
            {
                var level = _audio.GetStreamVolume(Android.Media.Stream.Music);
                if ((int)Math.Round(_volume.Progress / (double)Fine) != level) _volume.Progress = level * Fine;
            }
            catch { }
        foreach (var (word, on) in _switches) word.SetTextColor(on == null || on() ? Th.Fg : Th.FgFaint);
        var can = Android.Provider.Settings.System.CanWrite(_a);
        _brightness.Visibility = can ? ViewStates.Visible : ViewStates.Gone;
        _brightnessAsk.Visibility = can ? ViewStates.Gone : ViewStates.Visible;
        if (can && !_brightness.Pressed)
            try { _brightness.Progress = Android.Provider.Settings.System.GetInt(_a.ContentResolver, Android.Provider.Settings.System.ScreenBrightness, 128); } catch { }

        _wifi.Text = HomeScreen.WifiState(_a);
        _bluetooth.Text = HomeScreen.BluetoothState(_a);
        var allowed = PhoneNotifications.Allowed(_a);
        _notesAsk.Visibility = allowed ? ViewStates.Gone : ViewStates.Visible;
        if (allowed && (_notesStale || all)) ShowNotifications();
        if (!allowed) { _notes.RemoveAllViews(); _notesClear.Visibility = ViewStates.Gone; }

        var cur = P.Current;
        _playing.Visibility = cur == null ? ViewStates.Gone : ViewStates.Visible;
        if (cur != null)
        {
            _title.Text = cur.Title;
            _sub.Text = Fmt.Join(cur.Subtitle, cur.Album);
            Ui.SetIcon(_play, P.IsPlaying ? IconKind.Pause : IconKind.Play, Th.Fg);
        }
    }

    /// <summary>A swipe up puts the panel away, unless it began on a list of notifications long enough to scroll.</summary>
    public bool SwipeCloses(float rawY)
    {
        if (!_notesScroll.CanScrollVertically(1) && !_notesScroll.CanScrollVertically(-1)) return true;
        var at = new int[2];
        _notesScroll.GetLocationOnScreen(at);
        return rawY < at[1] || rawY > at[1] + _notesScroll.Height;
    }

    void ShowNotifications()
    {
        _notesStale = false;
        _notes.RemoveAllViews();
        var list = PhoneNotifications.Now(_a);
        _notesClear.Visibility = list.Any(n => n.Clearable) ? ViewStates.Visible : ViewStates.Gone;
        if (list.Count == 0)
        {
            var none = Ui.Text(_a, "nothing new", 14, Th.FgFaint);
            none.SetPadding(Th.Dp(20), Th.Dp(6), Th.Dp(20), Th.Dp(6));
            _notes.AddView(none, Ui.Fill());
            return;
        }
        foreach (var n in list)
        {
            var note = n;
            var words = Ui.Column(_a, Ui.Text(_a, n.App.ToUpperInvariant(), 10, Th.FgDim, Th.Medium), Ui.Text(_a, n.Title, 16, Th.Fg));
            if (n.Text != "") words.AddView(Ui.Text(_a, n.Text, 13, Th.FgDim, null, 2));
            var row = Ui.RowOf(_a);
            row.AddView(words, Ui.Weight());
            if (n.Clearable) row.AddView(Ui.Icon(_a, IconKind.Close, Th.FgDim, 16, () => PhoneNotifications.Dismiss(note.Key), 10));
            row.SetPadding(Th.Dp(20), Th.Dp(8), Th.Dp(8), Th.Dp(8));
            row.Background = Ui.Ripple();
            row.Clickable = true;
            row.Click += (_, _) => { if (PhoneNotifications.Open(note)) Close(); };
            _notes.AddView(row, Ui.Fill());
        }
    }

    void SetBrightness(int value)
    {
        try
        {
            // by hand from here on: with Android adjusting it by itself, the slider would be overruled at once
            Android.Provider.Settings.System.PutInt(_a.ContentResolver, Android.Provider.Settings.System.ScreenBrightnessMode, 0);
            Android.Provider.Settings.System.PutInt(_a.ContentResolver, Android.Provider.Settings.System.ScreenBrightness, value);
        }
        catch { }
    }
}

/// <summary>One notification from another app, as Phoenix's pull-down shows it.</summary>
public record PhoneNote(string Key, string App, string Title, string Text, bool Clearable, Android.App.PendingIntent? Tap);

/// <summary>
/// Lets Phoenix's pull-down (as the home screen) list the phone's notifications. Android only tells an app about other
/// apps' notifications once the user has allowed it on Android's "notification access" page; until then this does nothing.
/// </summary>
[Android.App.Service(Name = "com.halcyon.player.PhoneNotifications", Label = "Phoenix", Exported = true, Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
[Android.App.IntentFilter(new[] { "android.service.notification.NotificationListenerService" })]
public class PhoneNotifications : Android.Service.Notification.NotificationListenerService
{
    static PhoneNotifications? _live;
    public static event Action? Changed;

    public static bool Allowed(Context c)
    {
        try { return (Android.Provider.Settings.Secure.GetString(c.ContentResolver, "enabled_notification_listeners") ?? "").Contains(c.PackageName + "/"); }
        catch { return false; }
    }

    public override void OnListenerConnected() { _live = this; Changed?.Invoke(); }
    public override void OnListenerDisconnected() { _live = null; Changed?.Invoke(); }
    public override void OnNotificationPosted(Android.Service.Notification.StatusBarNotification? sbn) => Changed?.Invoke();
    public override void OnNotificationRemoved(Android.Service.Notification.StatusBarNotification? sbn) => Changed?.Invoke();

    /// <summary>The notifications showing now, newest first, without Phoenix's own and without the headings Android groups them under.</summary>
    public static List<PhoneNote> Now(Context c)
    {
        var found = new List<(long When, PhoneNote Note)>();
        try
        {
            foreach (var sbn in _live?.GetActiveNotifications() ?? Array.Empty<Android.Service.Notification.StatusBarNotification>())
            {
                var n = sbn.Notification;
                if (n == null || sbn.PackageName == c.PackageName || (n.Flags & Android.App.NotificationFlags.GroupSummary) != 0) continue;
                var title = n.Extras?.GetCharSequence(Android.App.Notification.ExtraTitle)?.ToString() ?? "";
                var text = n.Extras?.GetCharSequence(Android.App.Notification.ExtraText)?.ToString() ?? "";
                if (title == "" && text == "") continue;
                var app = "";
                try { app = c.PackageManager!.GetApplicationLabel(c.PackageManager.GetApplicationInfo(sbn.PackageName!, 0))?.ToString() ?? ""; } catch { }
                found.Add((sbn.PostTime, new PhoneNote(sbn.Key ?? "", app, title != "" ? title : text, title != "" ? text : "", sbn.IsClearable, n.ContentIntent)));
            }
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("reading the phone's notifications failed: " + ex.Message); }
        return found.OrderByDescending(x => x.When).Select(x => x.Note).ToList();
    }

    /// <summary>
    /// The apps with a notification waiting (ones that can be cleared: not a download in progress, a call, music
    /// playing), each as its package and the profile it is in (see WaitingKey): a work copy of an app is another app.
    /// </summary>
    public static HashSet<string> Waiting()
    {
        var found = new HashSet<string>();
        try
        {
            foreach (var sbn in _live?.GetActiveNotifications() ?? Array.Empty<Android.Service.Notification.StatusBarNotification>())
                if (sbn.IsClearable && sbn.PackageName is { } package) found.Add(WaitingKey(package, sbn.User));
        }
        catch { }
        return found;
    }

    public static string WaitingKey(string package, Android.OS.UserHandle? user) => package + "@" + (user?.GetHashCode() ?? 0);

    /// <summary>Does what tapping the notification would: opens the app at the thing it is about.</summary>
    public static bool Open(PhoneNote n)
    {
        try { if (n.Tap == null) return false; n.Tap.Send(); if (n.Clearable) Dismiss(n.Key); return true; }
        catch { return false; }
    }

    public static void Dismiss(string key) { try { _live?.CancelNotification(key); } catch { } }
    public static void ClearAll() { try { _live?.CancelAllNotifications(); } catch { } }
}
