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
        try
        {
            var state = c.PackageManager!.GetComponentEnabledSetting(Entry(c));
            // never switched either way: as the app was built. Ordinarily that is off; a build made to be a system's
            // home screen (PhoenixHome=true, see the project file) has the entry on from the start.
#pragma warning disable CA1422
            On = state == ComponentEnabledState.Enabled
                || (state == ComponentEnabledState.Default && c.PackageManager.GetActivityInfo(Entry(c), PackageInfoFlags.MatchDisabledComponents)?.Enabled == true);
#pragma warning restore CA1422
        }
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

    // ---------- the phone's wallpaper, kept in Phoenix's background colour ----------
    // With Phoenix as the home screen the wallpaper is only ever seen in Android's own places: behind the cards of its
    // app switcher, on its lock screen, and for a moment between apps. Kept in Phoenix's background colour, those match.

    /// <summary>The home entry is on as the app was built (a Phoenix made to be a system's home screen), not switched on by hand.</summary>
    static bool BuiltIn(Context c)
    {
#pragma warning disable CA1422
        try { return c.PackageManager!.GetActivityInfo(Entry(c), PackageInfoFlags.MatchDisabledComponents)?.Enabled == true; }
#pragma warning restore CA1422
        catch { return false; }
    }

    /// <summary>The wallpaper follows Phoenix's theme. Off until chosen, except in a Phoenix built to be the system's home screen.</summary>
    public static bool WallpaperOn(Context c) => Prefs(c).GetBoolean("wallpaper", BuiltIn(c));

    /// <summary>
    /// Brings the wallpaper (home and lock screen) up to date with the theme, when that is switched on and Phoenix is
    /// the home screen: one plain colour, Phoenix's background. Done only when the colour has changed since last time.
    /// </summary>
    public static void KeepWallpaper(Context c, bool say = false)
    {
        try
        {
            if (!WallpaperOn(c) || !IsHome(c)) return;
            var colour = Th.Bg.ToArgb();
            if (Prefs(c).GetInt("wallpaperColour", 0) == colour) return;
            var app = c.ApplicationContext!;
            var size = app.Resources!.DisplayMetrics!;
            int w = Math.Max(size.WidthPixels, 16), h = Math.Max(size.HeightPixels, 16);
            Task.Run(() =>
            {
                try
                {
                    var picture = Android.Graphics.Bitmap.CreateBitmap(w, h, Android.Graphics.Bitmap.Config.Argb8888!)!;   // full colour: a 16-bit picture gets the colour slightly wrong (a green tint on dark grey)
                    picture.EraseColor(colour);
                    Android.App.WallpaperManager.GetInstance(app)!.SetBitmap(picture);
                    picture.Recycle();
                    Prefs(app).Edit()!.PutInt("wallpaperColour", colour)!.Apply();
                    if (say) HalcyonApp.Main.Post(() => Ui.Toast(app, "The phone's wallpaper is now Phoenix's background colour"));
                }
                catch (Exception ex)
                {
                    Halcyon.Services.AppLog.Warn("the wallpaper couldn't be changed: " + ex.Message);
                    if (say) HalcyonApp.Main.Post(() => Ui.Toast(app, "The wallpaper couldn't be changed: " + ex.Message));
                }
            });
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("the wallpaper couldn't be changed: " + ex.Message); }
    }

    static void SetWallpaper(MainActivity a, bool on)
    {
        Prefs(a).Edit()!.PutBoolean("wallpaper", on)!.Remove("wallpaperColour")!.Apply();
        if (on) KeepWallpaper(a, true);
    }

    /// <summary>The settings rows (settings → home screen).</summary>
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
        // only where Phoenix draws the navigation bar: a system image with Phoenix as its app switcher
        if (On && Recents.Works)
            rows.Add(new Row
            {
                Title = "navigation buttons", Trail = BackOnLeft(a) ? "back on the left" : "back on the right",
                Sub = BackOnLeft(a) ? "back, home, open apps: Android's usual order" : "open apps, home, back",
                Click = () => { SetBackOnLeft(a, !BackOnLeft(a)); page.Reload(); }
            });
        if (On)
            rows.Add(new Row
            {
                Title = "match the phone's wallpaper to Phoenix", Trail = WallpaperOn(a) ? "on" : "off",
                Sub = !isHome ? "once Phoenix is the home app: the wallpaper becomes Phoenix's background colour, and follows its theme"
                    : WallpaperOn(a) ? "the wallpaper is Phoenix's background colour and follows its theme, so Android's app switcher and lock screen match"
                    : "makes the wallpaper Phoenix's background colour and keeps it so when the theme changes, so Android's app switcher and lock screen match",
                Click = () =>
                {
                    if (WallpaperOn(a)) { SetWallpaper(a, false); Ui.Toast(a, "The wallpaper is left as it is from now on. Choose another in Android's settings."); page.Reload(); }
                    else Ui.Confirm(a, "Replace the phone's wallpaper with Phoenix's background colour?\n\nThe wallpaper there now is replaced, on the home and lock screen, " +
                                       "and it is changed again whenever Phoenix's theme changes.", "Replace", () => { SetWallpaper(a, true); page.Reload(); });
                }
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

    /// <summary>
    /// Phoenix's own navigation bar (Java/NavBar.java) has the open apps on the left and back on the right. This turns
    /// it round to Android's usual order, back on the left. It is kept in the small store Android leaves open before
    /// the phone is first unlocked (the one BootActivity's colours are in), since the bar is put up as the phone starts.
    /// </summary>
    static ISharedPreferences NavPrefs(Context c) => c.CreateDeviceProtectedStorageContext()!.GetSharedPreferences("boot", FileCreationMode.Private)!;
    public static bool BackOnLeft(Context c)
    {
        try { return NavPrefs(c).GetBoolean("navBackLeft", false); } catch { return false; }
    }
    public static void SetBackOnLeft(Context c, bool on)
    {
        try { NavPrefs(c).Edit()!.PutBoolean("navBackLeft", on)!.Apply(); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); return; }
        Recents.Order(on);
    }

    static void Start(Context c, Intent i)
    {
        try { c.StartActivity(i.AddFlags(ActivityFlags.NewTask)); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    static LauncherApps? Launcher(Context c) => c.GetSystemService(Context.LauncherAppsService) as LauncherApps;

    /// <summary>Opens another app, and remembers it as the most recent one.</summary>
    static void Launch(Context c, PhoneApp app)
    {
        SetNames(c, "recent", Names(c, "recent").Where(x => x != app.Id).Prepend(app.Id).Take(6));
        try
        {
            // through Android's service for home screens, which also opens the apps of a work profile
            if (Launcher(c) is { } launcher) { launcher.StartMainActivity(app.Component, app.User, null, null); return; }
        }
        catch { /* the plain way below */ }
        Start(c, new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher).SetComponent(app.Component).AddFlags(ActivityFlags.ResetTaskIfNeeded));
    }

    static void AppInfo(Context c, PhoneApp app)
    {
        try { if (Launcher(c) is { } launcher) { launcher.StartAppDetailsActivity(app.Component, app.User, null, null); return; } }
        catch { }
        Start(c, new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse("package:" + app.Component.PackageName)));
    }

    /// <summary>Android's own question whether to remove an app (not offered for the apps the phone came with).</summary>
    static void Uninstall(Context c, PhoneApp app)
    {
        var ask = new Intent(Intent.ActionDelete, Android.Net.Uri.Parse("package:" + app.Component.PackageName));
        if (!app.Mine) ask.PutExtra(Intent.ExtraUser, app.User);
        Start(c, ask);
    }

    /// <summary>
    /// What holding an app down offers: the app's own shortcuts ("new message", "new tab"…), which Android hands only to
    /// the home app; putting it on the main screen or taking it off; Android's page about it; and removing it.
    /// </summary>
    static void AppMenu(MainActivity a, PhoneApp app)
    {
        var items = new List<(string, Action)>();
        try
        {
            if (Launcher(a) is { HasShortcutHostPermission: true } launcher)
            {
                var query = new LauncherApps.ShortcutQuery();
                query.SetPackage(app.Component.PackageName);
                query.SetQueryFlags(LauncherAppsShortcutQueryFlags.MatchManifest | LauncherAppsShortcutQueryFlags.MatchDynamic);
                foreach (var shortcut in (launcher.GetShortcuts(query, app.User) ?? new List<ShortcutInfo>()).Where(x => x.IsEnabled).OrderBy(x => x.Rank).Take(5))
                {
                    var it = shortcut;
                    var label = it.ShortLabel?.ToString();
                    if (string.IsNullOrWhiteSpace(label)) continue;
                    items.Add((label!, () => { try { launcher.StartShortcut(it, null, null); } catch (Exception ex) { Ui.Toast(a, ex.Message); } }));
                }
            }
        }
        catch { /* not the home app right now: no shortcuts */ }
        var on = Names(a, "pinned").Contains(app.Id);
        items.Add((on ? "remove from the main screen" : "add to the main screen", () =>
        {
            SetNames(a, "pinned", on ? Names(a, "pinned").Where(x => x != app.Id) : Names(a, "pinned").Append(app.Id));
            a.MenuChanged();
        }));
        var hidden = Names(a, "hidden").Contains(app.Id);
        items.Add((hidden ? "show in the apps list again" : "hide from the apps list", () =>
        {
            SetNames(a, "hidden", hidden ? Names(a, "hidden").Where(x => x != app.Id) : Names(a, "hidden").Append(app.Id));
            if (!hidden) Ui.Toast(a, $"“{app.Label}” is hidden. It is still found by search, and under “hidden apps” at the end of the list.");
            a.MenuChanged();
        }));
        items.Add(("about this app…", () => AppInfo(a, app)));
        if (!app.System) items.Add(("uninstall…", () => Uninstall(a, app)));
        Ui.Menu(a, app.Label, items.ToArray());
    }

    // ---------- shortcuts other apps ask to have on the home screen ("add to Home screen" in a browser, a contact…) ----------

    /// <summary>A shortcut on the main screen: whose it is, its id there, the profile it belongs to, and its name.</summary>
    record Shortcut(string Package, string Id, int User, string Label)
    {
        public string Line => $"{Package}\t{Id}\t{User}\t{Label.Replace('\t', ' ').Replace('\n', ' ')}";
        public static Shortcut? Parse(string line) => line.Split('\t') is { Length: 4 } p && int.TryParse(p[2], out var user) ? new(p[0], p[1], user, p[3]) : null;
    }

    static List<Shortcut> Shortcuts(Context c) => Names(c, "shortcuts").Select(Shortcut.Parse).Where(x => x != null).Select(x => x!).ToList();

    static UserHandle UserOf(Context c, int hash) =>
        Launcher(c)?.Profiles?.FirstOrDefault(p => p.GetHashCode() == hash) ?? Process.MyUserHandle()!;

    /// <summary>
    /// An app asked Android to put a shortcut on the home screen, and Android passed the request to Phoenix as the home
    /// app: it goes on the main screen. False when it isn't that kind of request (a widget, which Phoenix has no place for).
    /// </summary>
    public static bool AcceptPin(Context c, Intent request)
    {
        try
        {
            var pin = Launcher(c)?.GetPinItemRequest(request);
            if (pin is not { IsValid: true } || pin.RequestType != PinItemRequestType.Shortcut || pin.ShortcutInfo is not { } info) return false;
            var label = info.ShortLabel?.ToString() ?? info.LongLabel?.ToString() ?? info.Package ?? "shortcut";
            if (!pin.Accept()) return false;
            var mine = new Shortcut(info.Package!, info.Id!, info.UserHandle?.GetHashCode() ?? Process.MyUserHandle()!.GetHashCode(), label);
            SetNames(c, "shortcuts", Shortcuts(c).Where(x => !(x.Package == mine.Package && x.Id == mine.Id && x.User == mine.User)).Append(mine).Select(x => x.Line));
            Ui.Toast(c, $"“{label}” is on the main screen.");
            MainActivity.RefreshMenus();
            return true;
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("a shortcut for the home screen couldn't be taken: " + ex.Message); return false; }
    }

    static void RemoveShortcut(MainActivity a, Shortcut gone)
    {
        var left = Shortcuts(a).Where(x => x != gone).ToList();
        SetNames(a, "shortcuts", left.Select(x => x.Line));
        // and Android is told which of that app's shortcuts are still held here
        try { Launcher(a)?.PinShortcuts(gone.Package, left.Where(x => x.Package == gone.Package && x.User == gone.User).Select(x => x.Id).ToList(), UserOf(a, gone.User)); }
        catch { }
        a.MenuChanged();
    }

    static void OpenCamera(Context c)
    {
        try { c.StartActivity(new Intent(Android.Provider.MediaStore.IntentActionStillImageCamera).AddFlags(ActivityFlags.NewTask)); }
        catch { Ui.Toast(c, "This phone has no camera app."); }
    }

    /// <summary>The words the home menu gains as a home screen, above "apps": the apps and shortcuts put there by hand, then the camera.</summary>
    public static List<Row> MenuRows(MainActivity a, Func<bool> bright)
    {
        var rows = new List<Row>();
        var all = Apps(a);
        foreach (var id in Names(a, "pinned"))
        {
            var app = all.FirstOrDefault(x => x.Id == id);
            if (app == null) continue;   // uninstalled since
            var key = PhoneNotifications.WaitingKey(app.Component.PackageName!, app.User);
            rows.Add(new Row
            {
                // a work profile's copy of an app says so, since the owner's own may be there beside it
                Kind = RowKind.Menu, Title = app.Label.ToLowerInvariant() + (app.Mine ? "" : " (work)"), IsCurrent = bright, Dot = () => _waiting.Contains(key),
                Click = () => Launch(a, app), Long = () => AppMenu(a, app)
            });
        }
        foreach (var shortcut in Shortcuts(a))
        {
            var it = shortcut;
            if (all.Count > 0 && !all.Any(x => x.Component.PackageName == it.Package)) continue;   // its app was removed
            rows.Add(new Row
            {
                Kind = RowKind.Menu, Title = it.Label.ToLowerInvariant(), IsCurrent = bright,
                Click = () =>
                {
                    try { Launcher(a)!.StartShortcut(it.Package, it.Id, null, null, UserOf(a, it.User)); }
                    catch (Exception ex) { Ui.Toast(a, "That shortcut no longer works.\n\n" + ex.Message); }
                },
                Long = () => Ui.Menu(a, it.Label, ("remove from the main screen", () => RemoveShortcut(a, it)))
            });
        }
        rows.Add(new Row { Kind = RowKind.Menu, Title = "camera", IsCurrent = bright, Click = () => OpenCamera(a) });
        return rows;
    }

    /// <summary>The "apps" section: the phone's other apps, the ones opened lately first. Holding one down offers its shortcuts, the main screen, and removing it.</summary>
    public static Page AppsPage(MainActivity a)
    {
        var page = new Page(a, "apps");
        return page.List(() =>
        {
            var everything = Apps(a);
            var hidden = Names(a, "hidden").ToHashSet();
            var all = everything.Where(x => !hidden.Contains(x.Id)).ToList();
            var put = everything.Count - all.Count;
            var pinned = Names(a, "pinned").ToHashSet();
            Row For(PhoneApp app) => AppRow(a, app, pinned);
            var rows = new List<Row>();
            // Android keeps its own app switcher for itself; this is Phoenix's: the apps opened from here lately
            var recent = Names(a, "recent").Select(id => all.FirstOrDefault(x => x.Id == id)).Where(x => x != null).Select(x => x!).ToList();
            if (recent.Count > 0)
            {
                rows.Add(Row.Caption("RECENT"));
                rows.AddRange(recent.Select(For));
                rows.Add(Row.Caption("ALL APPS"));
            }
            rows.AddRange(all.Select(For));
            if (put > 0) rows.Add(new Row { Title = "hidden apps…", Trail = put.ToString(), Click = () => a.Push(HiddenPage(a)) });
            if (everything.Count > 0) rows.Add(Row.Note("Hold an app down for its shortcuts, to put it on the main screen, to hide it from this list, or to remove it."));
            return rows;
        }, "This phone has no other apps.");
    }

    /// <summary>One app as a line in a list: its name, where it is ("work", "on the main screen"), a tap opens it, holding offers the rest.</summary>
    static Row AppRow(MainActivity a, PhoneApp app, HashSet<string> pinned) => new()
    {
        Title = app.Label,
        Trail = _waiting.Contains(PhoneNotifications.WaitingKey(app.Component.PackageName!, app.User)) ? "●" : pinned.Contains(app.Id) ? "on the main screen" : "",
        Sub = app.Mine ? "" : "work",
        Click = () => Launch(a, app),
        Long = () => AppMenu(a, app)
    };

    /// <summary>The apps hidden from the list: still opened from here, and put back by holding one down.</summary>
    static Page HiddenPage(MainActivity a)
    {
        var page = new Page(a, "hidden apps");
        return page.List(() =>
        {
            var hidden = Names(a, "hidden").ToHashSet();
            var pinned = Names(a, "pinned").ToHashSet();
            var rows = Apps(a).Where(x => hidden.Contains(x.Id)).Select(x => AppRow(a, x, pinned)).ToList();
            if (rows.Count > 0) rows.Add(Row.Note("Hold an app down to show it in the apps list again."));
            return rows;
        }, "No apps are hidden.");
    }

    /// <summary>The phone's apps whose names match what was typed into search (hidden ones too), best matches first.</summary>
    public static List<Row> SearchRows(MainActivity a, string query)
    {
        var rows = new List<Row>();
        var words = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!On || words.Length == 0 || query.TrimStart().StartsWith('#')) return rows;
        var compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        const System.Globalization.CompareOptions loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        var found = Apps(a).Where(x => words.All(w => compare.IndexOf(x.Label, w, loose) >= 0))
            .OrderBy(x => compare.IsPrefix(x.Label, words[0], loose) ? 0 : 1).Take(8).ToList();
        if (found.Count == 0) return rows;
        rows.Add(Row.Caption($"APPS  {found.Count}"));
        var pinned = Names(a, "pinned").ToHashSet();
        rows.AddRange(found.Select(x => AppRow(a, x, pinned)));
        return rows;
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

    /// <summary>
    /// One app the home screen can open. Mine: it is in the owner's own profile rather than a work profile. System: it
    /// came with the phone, so it can't be removed.
    /// </summary>
    public sealed record PhoneApp(string Label, ComponentName Component, UserHandle User, bool Mine, bool System)
    {
        public string Id => Component.PackageName + "/" + Component.ClassName + (Mine ? "" : "@" + User.GetHashCode());
    }

    /// <summary>Every app the phone would show on its home screen, apart from Phoenix, by name.</summary>
    static List<PhoneApp> Apps(Context c)
    {
        Watch(c);
        // Asked for often (the menu, the apps page), and slow to find out: the last answer is given at once. Android says
        // when an app is added, removed or changed (see Watch); as a safeguard, an answer over a minute old is also
        // brought up to date in the background for the next time.
        if (_apps == null)
            lock (AppsLock)   // one search at a time: the one begun as Phoenix started (Warm) is waited for, not repeated
                if (_apps == null) { _apps = FindApps(c); _appsAt = System.Environment.TickCount64; }
        if (System.Environment.TickCount64 - _appsAt > 60000 && !_appsLooking)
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

    /// <summary>
    /// The phone's apps are looked up as Phoenix starts, off the main thread, so the home menu's first drawing doesn't
    /// wait for it (a phone with a hundred apps takes a noticeable moment). Only as the home screen.
    /// </summary>
    public static void Warm(Context c)
    {
        var app = c.ApplicationContext!;
        Task.Run(() =>
        {
            try { Read(app); if (On) Apps(app); }
            catch (Exception ex) { Halcyon.Services.AppLog.Warn("looking the phone's apps up ahead of time failed: " + ex.Message); }
        });
    }

    static readonly object AppsLock = new();
    static volatile List<PhoneApp>? _apps;
    static long _appsAt;
    static volatile bool _appsLooking;
    static bool _watching;

    /// <summary>Has Android say when an app is installed, removed, updated, or a work profile is switched on or off: the lists follow at once.</summary>
    static void Watch(Context c)
    {
        if (_watching) return;
        _watching = true;
        try { Launcher(c.ApplicationContext!)?.RegisterCallback(new AppsChanged(c.ApplicationContext!), HalcyonApp.Main); }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("watching the phone's apps failed: " + ex.Message); }
        // and which apps have a notification waiting, for the dot beside an app on the main screen (only where Phoenix
        // has been allowed to see the phone's notifications, for its pull-down)
        PhoneNotifications.Changed += () => HalcyonApp.Main.Post(NotesChanged);
        HalcyonApp.Main.Post(NotesChanged);   // on the main thread: this may be running on another (see Warm)
    }

    static HashSet<string> _waiting = new();

    static void NotesChanged()
    {
        var now = PhoneNotifications.Waiting();
        if (now.SetEquals(_waiting)) return;
        _waiting = now;
        MainActivity.RefreshMenus();
    }

    /// <summary>
    /// An app was removed: it leaves the main screen, the hidden apps and the recent ones, and its shortcuts go too.
    /// Otherwise an app installed again later would come back hidden, or back on the main screen, to some surprise.
    /// </summary>
    static void Forget(Context c, string package, UserHandle? user)
    {
        try
        {
            var mine = user == null || user.Equals(Process.MyUserHandle());
            var end = mine ? "" : "@" + user!.GetHashCode();
            bool Its(string id) => id.StartsWith(package + "/", StringComparison.Ordinal) && (mine ? !id.Contains('@') : id.EndsWith(end, StringComparison.Ordinal));
            foreach (var key in new[] { "pinned", "hidden", "recent" })
            {
                var names = Names(c, key);
                if (names.Any(Its)) SetNames(c, key, names.Where(x => !Its(x)));
            }
            var hash = (user ?? Process.MyUserHandle()!).GetHashCode();
            var shortcuts = Shortcuts(c);
            if (shortcuts.Any(x => x.Package == package && x.User == hash)) SetNames(c, "shortcuts", shortcuts.Where(x => !(x.Package == package && x.User == hash)).Select(x => x.Line));
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("forgetting a removed app failed: " + ex.Message); }
    }

    class AppsChanged(Context c) : LauncherApps.Callback
    {
        void Again()
        {
            Task.Run(() =>
            {
                var found = FindApps(c);
                _apps = found; _appsAt = System.Environment.TickCount64;
                HalcyonApp.Main.Post(MainActivity.RefreshMenus);
            });
        }
        public override void OnPackageAdded(string? packageName, UserHandle? user) => Again();
        public override void OnPackageChanged(string? packageName, UserHandle? user) => Again();
        public override void OnPackageRemoved(string? packageName, UserHandle? user)
        {
            if (packageName != null) Forget(c, packageName, user);
            Again();
        }
        public override void OnPackagesAvailable(string[]? packageNames, UserHandle? user, bool replacing) => Again();
        public override void OnPackagesUnavailable(string[]? packageNames, UserHandle? user, bool replacing) => Again();
    }

    static List<PhoneApp> FindApps(Context c)
    {
        var found = new List<PhoneApp>();
        var me = Process.MyUserHandle()!;
        try
        {
            // Android's service for home screens: every profile's apps (a work profile's too), as a home screen shows them
            var launcher = Launcher(c) ?? throw new InvalidOperationException("no launcher service");
            foreach (var profile in launcher.Profiles ?? new List<UserHandle> { me })
                foreach (var info in launcher.GetActivityList(null, profile) ?? new List<LauncherActivityInfo>())
                {
                    if (info.ComponentName is not { } component || component.PackageName == c.PackageName) continue;
                    var system = info.ApplicationInfo != null && (info.ApplicationInfo.Flags & ApplicationInfoFlags.System) != 0;
                    found.Add(new PhoneApp(info.Label ?? component.PackageName!, component, profile, profile.Equals(me), system));
                }
        }
        catch (Exception ex)
        {
            Halcyon.Services.AppLog.Warn("listing the phone's apps the home-screen way failed: " + ex.Message);
            found.Clear();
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
                    var system = info.ApplicationInfo != null && (info.ApplicationInfo.Flags & ApplicationInfoFlags.System) != 0;
                    found.Add(new PhoneApp(r.LoadLabel(pm)?.ToString() ?? info.PackageName!, new ComponentName(info.PackageName!, info.Name!), me, true, system));
                }
            }
            catch (Exception again) { Halcyon.Services.AppLog.Warn("listing the phone's apps failed: " + again.Message); }
        }
        return found.OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
