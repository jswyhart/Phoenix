using Android.Content;
using Android.Content.PM;
using Android.OS;
using Halcyon.Core;

namespace Halcyon.Droid;

/// <summary>
/// Phoenix as the phone's home screen, which turns a spare phone into a music player: it opens when the phone starts and
/// when Home is pressed. The manifest holds a home-screen entry ("com.halcyon.player.Home") that is off until the switch
/// in settings turns it on; Android then lists Phoenix among its home apps. While it is on, the menu has an "apps"
/// section with the phone's other apps, which the usual home screen would otherwise have offered.
/// </summary>
public static class HomeScreen
{
    const string Alias = "com.halcyon.player.Home";

    /// <summary>The switch in settings is on: Android may use Phoenix as the home app.</summary>
    public static bool On { get; private set; }

    static ComponentName Entry(Context c) => new(c.PackageName!, Alias);

    public static void Read(Context c)
    {
        try { On = c.PackageManager!.GetComponentEnabledSetting(Entry(c)) == ComponentEnabledState.Enabled; }
        catch { On = false; }
    }

    /// <summary>Android really does open Phoenix for Home now (the switch is on, and Phoenix was chosen as the home app).</summary>
    public static bool IsHome(Context c)
    {
        if (!On) return false;
        try
        {
            var home = new Intent(Intent.ActionMain);
            home.AddCategory(Intent.CategoryHome);
#pragma warning disable CA1422   // the older overload, which every Android version Phoenix runs on still has
            return c.PackageManager!.ResolveActivity(home, PackageInfoFlags.MatchDefaultOnly)?.ActivityInfo?.PackageName == c.PackageName;
#pragma warning restore CA1422
        }
        catch { return false; }
    }

    public static void Set(MainActivity a, bool on)
    {
        try
        {
            a.PackageManager!.SetComponentEnabledSetting(Entry(a), on ? ComponentEnabledState.Enabled : ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
        }
        catch (Exception ex) { Ui.Alert(a, "Android wouldn't change that.\n\n" + ex.Message); }
        Read(a);
        a.MenuChanged();
        if (On) Choose(a);
    }

    /// <summary>Android's own question (or settings page) for which app is the home screen.</summary>
    public static void Choose(MainActivity a)
    {
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q
                && a.GetSystemService(Context.RoleService) is Android.App.Roles.RoleManager roles
                && roles.IsRoleAvailable(Android.App.Roles.RoleManager.RoleHome) && !roles.IsRoleHeld(Android.App.Roles.RoleManager.RoleHome))
            {
                a.StartActivityForResult(roles.CreateRequestRoleIntent(Android.App.Roles.RoleManager.RoleHome), MainActivity.ReqHome);
                return;
            }
            a.StartActivity(new Intent(Android.Provider.Settings.ActionHomeSettings));
        }
        catch { Open(a, Android.Provider.Settings.ActionSettings); }
    }

    static void Open(Context c, string action)
    {
        try { c.StartActivity(new Intent(action).AddFlags(ActivityFlags.NewTask)); }
        catch
        {
            try { c.StartActivity(new Intent(Android.Provider.Settings.ActionSettings).AddFlags(ActivityFlags.NewTask)); }
            catch (Exception ex) { Ui.Toast(c, ex.Message); }
        }
    }

    /// <summary>The settings rows (settings → home screen).</summary>
    /// <summary>
    /// Makes the phone's wallpaper (home and lock screen) one plain colour, Phoenix's background. With Phoenix as the
    /// home screen the wallpaper is only ever seen behind the cards of Android's app switcher, which then matches.
    /// </summary>
    public static void PaintWallpaper(MainActivity a)
    {
        try
        {
            var size = a.Resources!.DisplayMetrics!;
            var picture = Android.Graphics.Bitmap.CreateBitmap(Math.Max(size.WidthPixels, 16), Math.Max(size.HeightPixels, 16), Android.Graphics.Bitmap.Config.Rgb565!)!;
            picture.EraseColor(Th.Bg);
            Android.App.WallpaperManager.GetInstance(a)!.SetBitmap(picture);
            picture.Recycle();
            Ui.Toast(a, "Android's app switcher now has Phoenix's colour behind it");
        }
        catch (Exception ex) { Ui.Alert(a, "The wallpaper couldn't be changed: " + ex.Message); }
    }

    public static void SettingsRows(MainActivity a, List<Row> rows, Page page)
    {
        var isHome = IsHome(a);
        rows.Add(Row.Caption("HOME SCREEN"));
        rows.Add(new Row
        {
            Title = "use Phoenix as the home screen", Trail = On ? "on" : "off",
            Sub = !On ? "makes this phone a music player: Phoenix opens when the phone starts and when Home is pressed"
                : isHome ? "Phoenix is the home screen. The phone's other apps are under “apps” in the menu; hold one down there to put it on the main screen"
                : "on, but Android still opens another home app: choose Phoenix below",
            Click = () => { Set(a, !On); page.Reload(); }
        });
        if (On)
            rows.Add(new Row
            {
                Title = "choose the home app…", Sub = isHome ? "Android's setting for which app is the home screen" : "pick Phoenix in Android's list",
                Click = () => Choose(a)
            });
        if (On)
            rows.Add(new Row
            {
                Title = "this phone's settings…", Sub = "brightness, when the screen turns off, the lock screen, volumes, storage",
                Click = () => a.Push(PhonePage(a))
            });
        if (On)
        {
            rows.Add(Row.Caption("ANDROID'S OWN PULL-DOWN AND APP SWITCHER"));
            var owner = LockDown.Owner(a);
            if (owner)
            {
                rows.Add(new Row
                {
                    Title = "lock the phone down to Phoenix", Trail = LockDown.Wanted(a) ? "on" : "off",
                    Sub = "Android's status bar, pull-down, notifications and app switcher are switched off in every app; Phoenix's take their place",
                    Click = () => { LockDown.SetWanted(a, !LockDown.Wanted(a)); LockDown.Apply(a); page.Reload(); }
                });
                rows.Add(new Row
                {
                    Title = "hand the phone back to Android…", Sub = "Phoenix stops being the phone's device owner; needed before it can be uninstalled",
                    Click = () => Ui.Confirm(a, "Hand the phone back to Android?\n\nPhoenix stops being its device owner, and Android's own pull-down and app switcher come back. " +
                                                "Making Phoenix the device owner again needs a freshly reset phone and a computer.", "Hand back", () => { LockDown.GiveUp(a); page.Reload(); })
                });
            }
            else
            {
                rows.Add(new Row
                {
                    Title = "keep Android's pull-down away", Trail = Guard.Live ? "on" : "off",
                    Sub = Guard.Live
                        ? "Android's pull-down is closed when it opens over Phoenix, which shows its own"
                        : "switch Phoenix on under Android's Accessibility settings (installed apps): Android's pull-down is then closed when it opens over Phoenix. It can't read the screen.",
                    Click = () => Start(a, new Intent(Android.Provider.Settings.ActionAccessibilitySettings))
                });
                rows.Add(new Row
                {
                    Title = "paint the app switcher in Phoenix's colour…", Sub = "Android's app switcher shows the phone's wallpaper behind its cards: this makes the wallpaper Phoenix's background colour",
                    Click = () => Ui.Confirm(a, "Replace the phone's wallpaper with Phoenix's background colour?\n\nAndroid's app switcher shows the wallpaper behind its cards, so it then matches Phoenix. " +
                                                "The wallpaper there now is replaced (home and lock screen); do it again after changing Phoenix's theme.", "Replace", () => PaintWallpaper(a))
                });
                rows.Add(new Row
                {
                    Title = "lock the phone down to Phoenix…", Sub = "switches Android's own off entirely, in every app. For a freshly reset phone, set up once from a computer.",
                    Click = () => Ui.Alert(a, "This makes Phoenix the phone's “device owner”, which lets it switch off Android's status bar, pull-down, notifications and app switcher everywhere.\n\n" +
                                              "Android only allows it on a phone with no accounts signed in (a freshly reset one). With USB debugging on, connect the phone to a computer and run:\n\n" +
                                              LockDown.SetUpCommand + "\n\nThen open this page again. It can be undone here afterwards.")
                });
            }
        }
        rows.Add(Row.Note("To go back to the phone's usual home screen, switch this off. Nothing else about Phoenix changes: " +
                          "the collection, sync and settings are the same either way."));
    }

    // ---------- what is kept about this phone as a home screen (not part of the collection or its backup) ----------

    static ISharedPreferences Prefs(Context c) => c.GetSharedPreferences("home", FileCreationMode.Private)!;

    static List<string> Names(Context c, string key) =>
        (Prefs(c).GetString(key, "") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    static void SetNames(Context c, string key, IEnumerable<string> names) =>
        Prefs(c).Edit()!.PutString(key, string.Join("\n", names))!.Apply();

    /// <summary>Phoenix's own lock screen goes up when the screen turns off.</summary>
    public static bool LockOn(Context c) => Prefs(c).GetBoolean("lock", true);
    public static void SetLock(Context c, bool on) => Prefs(c).Edit()!.PutBoolean("lock", on)!.Apply();

    static string Id(ComponentName n) => n.PackageName + "/" + n.ClassName;

    static void Start(Context c, Intent i)
    {
        try { c.StartActivity(i.AddFlags(ActivityFlags.NewTask)); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    /// <summary>Opens another app, and remembers it as the most recent one.</summary>
    static void Launch(Context c, ComponentName app)
    {
        var id = Id(app);
        SetNames(c, "recent", Names(c, "recent").Where(x => x != id).Prepend(id).Take(6));
        Start(c, new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher).SetComponent(app).AddFlags(ActivityFlags.ResetTaskIfNeeded));
    }

    static void AppInfo(Context c, ComponentName app) =>
        Start(c, new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse("package:" + app.PackageName)));

    static void OpenCamera(Context c)
    {
        try { c.StartActivity(new Intent(Android.Provider.MediaStore.IntentActionStillImageCamera).AddFlags(ActivityFlags.NewTask)); }
        catch { Ui.Toast(c, "This phone has no camera app."); }
    }

    /// <summary>The words the home menu gains as a home screen, above "apps": the apps put there by hand, then the camera.</summary>
    public static List<Row> MenuRows(MainActivity a, Func<bool> bright)
    {
        var rows = new List<Row>();
        var all = Apps(a);
        foreach (var id in Names(a, "pinned"))
        {
            var app = all.FirstOrDefault(x => Id(x.Component) == id);
            if (app.Component == null) continue;   // uninstalled since
            rows.Add(new Row
            {
                Kind = RowKind.Menu, Title = app.Label.ToLowerInvariant(), IsCurrent = bright,
                Click = () => Launch(a, app.Component),
                Long = () => Ui.Menu(a, app.Label,
                    ("remove from the main screen", () => { SetNames(a, "pinned", Names(a, "pinned").Where(x => x != id)); a.MenuChanged(); }),
                    ("about this app…", () => AppInfo(a, app.Component)))
            });
        }
        rows.Add(new Row { Kind = RowKind.Menu, Title = "camera", IsCurrent = bright, Click = () => OpenCamera(a) });
        return rows;
    }

    /// <summary>The "apps" section: the phone's other apps, the ones opened lately first. Holding one down offers to put it on the main screen.</summary>
    public static Page AppsPage(MainActivity a)
    {
        var page = new Page(a, "apps");
        return page.List(() =>
        {
            var all = Apps(a);
            var pinned = Names(a, "pinned");
            Row For((string Label, ComponentName Component) app)
            {
                var id = Id(app.Component);
                var on = pinned.Contains(id);
                return new Row
                {
                    Title = app.Label, Trail = on ? "on the main screen" : "",
                    Click = () => Launch(a, app.Component),
                    Long = () => Ui.Menu(a, app.Label,
                        (on ? "remove from the main screen" : "add to the main screen", () =>
                        {
                            SetNames(a, "pinned", on ? Names(a, "pinned").Where(x => x != id) : Names(a, "pinned").Append(id));
                            a.MenuChanged();
                        }),
                        ("about this app…", () => AppInfo(a, app.Component)))
                };
            }
            var rows = new List<Row>();
            // Android keeps its own app switcher for itself; this is Phoenix's: the apps opened from here lately
            var recent = Names(a, "recent").Select(id => all.FirstOrDefault(x => Id(x.Component) == id)).Where(x => x.Component != null).ToList();
            if (recent.Count > 0)
            {
                rows.Add(Row.Caption("RECENT"));
                rows.AddRange(recent.Select(For));
                rows.Add(Row.Caption("ALL APPS"));
            }
            rows.AddRange(all.Select(For));
            if (all.Count > 0) rows.Add(Row.Note("Hold an app down to put it on the main screen."));
            return rows;
        }, "This phone has no other apps.");
    }

    // ---------- the phone's own settings, the ones an app is allowed to show and change ----------

    public static string Battery(Context c)
    {
        try
        {
            var bm = (BatteryManager?)c.GetSystemService(Context.BatteryService);
            var pct = bm?.GetIntProperty((int)BatteryProperty.Capacity) ?? -1;
            if (pct is < 0 or > 100) return "";
            return pct + "%" + (bm!.IsCharging ? "  ·  charging" : "");
        }
        catch { return ""; }
    }

    public static string WifiState(Context c)
    {
        try
        {
            var wifi = (Android.Net.Wifi.WifiManager?)c.ApplicationContext!.GetSystemService(Context.WifiService);
            if (wifi?.IsWifiEnabled != true) return "off";
            var cm = (Android.Net.ConnectivityManager?)c.GetSystemService(Context.ConnectivityService);
            var caps = cm?.GetNetworkCapabilities(cm.ActiveNetwork);
            return caps?.HasTransport(Android.Net.TransportType.Wifi) == true ? "connected" : "on";
        }
        catch { return ""; }
    }

    public static string BluetoothState(Context c)
    {
        try
        {
            // a connected speaker or headphones shows by name (the audio system knows it without any permission)
            var audio = (Android.Media.AudioManager)c.GetSystemService(Context.AudioService)!;
            var playing = audio.GetDevices(Android.Media.GetDevicesTargets.Outputs)?.FirstOrDefault(d =>
                d.Type is Android.Media.AudioDeviceType.BluetoothA2dp or Android.Media.AudioDeviceType.BleHeadset or Android.Media.AudioDeviceType.BleSpeaker);
            if (playing != null) return playing.ProductName?.ToString() is { Length: > 0 } name ? name : "connected";
            var adapter = ((Android.Bluetooth.BluetoothManager?)c.GetSystemService(Context.BluetoothService))?.Adapter;
            return adapter == null ? "" : adapter.IsEnabled ? "on" : "off";
        }
        catch { return ""; }
    }

    static string Span(int ms) => ms < 60000 ? $"{ms / 1000} seconds" : ms == 60000 ? "1 minute" : $"{ms / 60000} minutes";

    static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} GB" : $"{b / (double)(1L << 20):0} MB";

    /// <summary>
    /// "Phone" in settings: brightness, when the screen turns off, the volumes, storage and what the phone is, in
    /// Phoenix's own pages, with Wi-Fi and Bluetooth on pages of their own. Everything else belongs to Android's settings, which open from here.
    /// </summary>
    public static Page PhonePage(MainActivity a)
    {
        var page = new Page(a, "phone");
        var resolver = a.ContentResolver;
        int Get(string name, int otherwise) { try { return Android.Provider.Settings.System.GetInt(resolver, name, otherwise); } catch { return otherwise; } }
        void Put(string name, int value) { try { Android.Provider.Settings.System.PutInt(resolver, name, value); } catch (Exception ex) { Ui.Toast(a, ex.Message); } page.Reload(); }

        return page.List(() =>
        {
            var rows = new List<Row>();
            var can = Android.Provider.Settings.System.CanWrite(a);

            rows.Add(Row.Caption("SCREEN"));
            if (!can)
                rows.Add(new Row
                {
                    Title = "allow Phoenix to change these…", Sub = "Android asks once, on a page of its own",
                    Click = () => Start(a, new Intent(Android.Provider.Settings.ActionManageWriteSettings, Android.Net.Uri.Parse("package:" + a.PackageName)))
                });
            var auto = Get(Android.Provider.Settings.System.ScreenBrightnessMode, 0) == 1;
            var level = Get(Android.Provider.Settings.System.ScreenBrightness, 128);
            rows.Add(new Row
            {
                Title = "brightness", Trail = auto ? "automatic" : $"{Math.Clamp((int)Math.Round(level * 100 / 255.0), 1, 100)}%", Dim = !can,
                Click = () =>
                {
                    if (!can) return;
                    var items = new List<(string, Action)> { ("automatic", () => Put(Android.Provider.Settings.System.ScreenBrightnessMode, 1)) };
                    foreach (var pct in new[] { 5, 15, 30, 50, 75, 100 })
                        items.Add(($"{pct}%", () => { Put(Android.Provider.Settings.System.ScreenBrightnessMode, 0); Put(Android.Provider.Settings.System.ScreenBrightness, Math.Max(3, pct * 255 / 100)); }));
                    Ui.Menu(a, "Brightness", items.ToArray());
                }
            });
            var timeout = Get(Android.Provider.Settings.System.ScreenOffTimeout, 30000);
            rows.Add(new Row
            {
                Title = "turn the screen off after", Trail = Span(timeout), Dim = !can,
                Click = () =>
                {
                    if (!can) return;
                    Ui.Menu(a, "Turn the screen off after", new[] { 15000, 30000, 60000, 120000, 300000, 600000, 1800000 }
                        .Select(ms => (Span(ms), (Action)(() => Put(Android.Provider.Settings.System.ScreenOffTimeout, ms)))).ToArray());
                }
            });
            rows.Add(new Row
            {
                Title = "Phoenix lock screen", Trail = LockOn(a) ? "on" : "off",
                Sub = "when the screen comes on: the time, the date and what is playing; swipe up to carry on",
                Click = () => { SetLock(a, !LockOn(a)); a.LockChanged(); page.Reload(); }
            });

            rows.Add(Row.Caption("SOUND"));
            var audio = (Android.Media.AudioManager)a.GetSystemService(Context.AudioService)!;
            void Volume(string name, Android.Media.Stream stream)
            {
                int now = 0, max = 1;
                try { now = audio.GetStreamVolume(stream); max = Math.Max(1, audio.GetStreamMaxVolume(stream)); } catch { }
                rows.Add(new Row
                {
                    Title = name, Trail = $"{now} of {max}",
                    Click = () => Ui.Menu(a, char.ToUpperInvariant(name[0]) + name[1..], new[] { 0, 20, 40, 60, 80, 100 }.Select(pct => (pct == 0 ? "silent" : $"{pct}%", (Action)(() =>
                    {
                        try { audio.SetStreamVolume(stream, (int)Math.Round(max * pct / 100.0), 0); }
                        catch (Exception ex) { Ui.Toast(a, ex.Message); }
                        page.Reload();
                    }))).ToArray())
                });
            }
            Volume("music volume", Android.Media.Stream.Music);
            Volume("ringtone volume", Android.Media.Stream.Ring);
            Volume("alarm volume", Android.Media.Stream.Alarm);

            rows.Add(Row.Caption("CONNECTIONS"));
            rows.Add(new Row { Title = "wi-fi", Trail = WifiState(a), Sub = "networks nearby, and joining one", Click = () => a.Push(Connections.WifiPage(a)) });
            rows.Add(new Row { Title = "bluetooth", Trail = BluetoothState(a), Sub = "paired devices, and pairing a new one", Click = () => a.Push(Connections.BluetoothPage(a)) });

            rows.Add(Row.Caption("THIS PHONE"));
            try
            {
                var fs = new StatFs(Android.OS.Environment.DataDirectory!.Path);
                rows.Add(new Row { Title = "storage", Trail = $"{Bytes(fs.AvailableBytes)} free of {Bytes(fs.TotalBytes)}" });
            }
            catch { }
            rows.Add(new Row { Title = "battery", Trail = Battery(a) });
            rows.Add(new Row { Title = $"{Build.Manufacturer} {Build.Model}", Sub = $"Android {Build.VERSION.Release}" });
            rows.Add(new Row { Title = "all of Android's settings…", Sub = "everything else: accounts, security, date and time, updates", Click = () => Start(a, new Intent(Android.Provider.Settings.ActionSettings)) });
            rows.Add(Row.Note("Android's own settings pages can't be restyled by an app. Setting Android to its dark theme (and, on Android 12 and later, a pink colour palette) brings them close to Phoenix."));
            return rows;
        });
    }

    /// <summary>Every app the phone would show on its home screen, apart from Phoenix, by name.</summary>
    static List<(string Label, ComponentName Component)> Apps(Context c)
    {
        // Asked for often (the menu, the apps page), and slow to find out: the last answer is given at once, and when
        // it is more than a few seconds old it is brought up to date in the background for the next time.
        if (_apps == null) { _apps = FindApps(c); _appsAt = System.Environment.TickCount64; return _apps; }
        if (System.Environment.TickCount64 - _appsAt > 5000 && !_appsLooking)
        {
            _appsLooking = true;
            var app = c.ApplicationContext!;
            Task.Run(() =>
            {
                try { var found = FindApps(app); _apps = found; _appsAt = System.Environment.TickCount64; }
                finally { _appsLooking = false; }
            });
        }
        return _apps;
    }
    /// <summary>The packages of every app that can be opened from the home screen.</summary>
    public static IEnumerable<string> Packages(Context c) => Apps(c).Select(x => x.Component.PackageName!).Distinct();

    static List<(string Label, ComponentName Component)>? _apps;
    static long _appsAt;
    static volatile bool _appsLooking;

    static List<(string Label, ComponentName Component)> FindApps(Context c)
    {
        var found = new List<(string, ComponentName)>();
        try
        {
            var pm = c.PackageManager!;
            var launch = new Intent(Intent.ActionMain);
            launch.AddCategory(Intent.CategoryLauncher);
#pragma warning disable CA1422
            foreach (var r in pm.QueryIntentActivities(launch, (PackageInfoFlags)0))
#pragma warning restore CA1422
            {
                if (r.ActivityInfo is not { } info || info.PackageName == c.PackageName) continue;
                found.Add((r.LoadLabel(pm)?.ToString() ?? info.PackageName!, new ComponentName(info.PackageName!, info.Name!)));
            }
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("listing the phone's apps failed: " + ex.Message); }
        return found.OrderBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
