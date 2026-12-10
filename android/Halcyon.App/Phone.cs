using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;

namespace Halcyon.Droid;

/// <summary>
/// The phone's own settings as pages of Phoenix (while it is the phone's home screen): network, screen, sounds,
/// notifications, apps, battery, location, the clock. They are listed first in settings, under "this phone".
///
/// How much Phoenix does itself depends on what it is. In a system image built around it (signed with the system's
/// key, and given the system's permissions) it flips the switches Android keeps for its own apps, through
/// Java/Sys.java. As an ordinary app that was made the home screen it changes what any app may (brightness, volumes,
/// ringtone), and for the rest each row opens Android's own page for that one thing. Which it is is asked switch by
/// switch (<see cref="Can"/>), since Android gives the permissions one by one: a Phoenix put over the image's own
/// by USB has only those the image's copy had. What Phoenix leaves to Android either way: the screen lock's PIN,
/// accounts, languages, the reset, and whatever a phone maker added; their rows open Android's page.
/// </summary>
public static class Phone
{
    // ---------- the door to Java/Sys.java ----------

    const string Bridge = "com/halcyon/player/Sys";
    const string Words = "(Landroid/content/Context;Ljava/lang/String;Ljava/lang/String;)Ljava/lang/String;";
    static IntPtr _class, _get, _set;
    static readonly Dictionary<string, bool> _can = new();

    static bool Bound()
    {
        if (_class != IntPtr.Zero) return true;
        try
        {
            var cls = JNIEnv.FindClass(Bridge);
            _get = JNIEnv.GetStaticMethodID(cls, "get", Words);
            _set = JNIEnv.GetStaticMethodID(cls, "set", Words);
            _class = cls;
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("the phone's settings can't be reached: " + ex.Message); }
        return _class != IntPtr.Zero;
    }

    static string Call(IntPtr method, Context c, string what, string value)
    {
        using var w = new Java.Lang.String(what);
        using var v = new Java.Lang.String(value);
        var answer = JNIEnv.CallStaticObjectMethod(_class, method, new JValue(c.ApplicationContext!), new JValue(w), new JValue(v));
        return JNIEnv.GetString(answer, JniHandleOwnership.TransferLocalRef) ?? "";
    }

    /// <summary>Asks the phone something: "1" or "0" for a switch, "" when there is no answer (the phone has no such thing).</summary>
    public static string Get(Context c, string what, string arg = "")
    {
        try { return Bound() ? Call(_get, c, what, arg) : ""; }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn($"asking the phone about {what} failed: {ex.Message}"); return ""; }
    }

    /// <summary>Changes something on the phone. "" when done; otherwise why not, in words to show.</summary>
    public static string Set(Context c, string what, string value)
    {
        try { return Bound() ? Call(_set, c, what, value) : "This Phoenix can't change the phone's settings."; }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>
    /// This Phoenix may do one thing itself (a switch's name, or what a <see cref="Set"/> changes), as one of the
    /// system's own apps. Where it may not, that thing's row opens Android's page. It doesn't change while Phoenix runs.
    /// </summary>
    public static bool Can(Context c, string what)
    {
        lock (_can)
        {
            if (!_can.TryGetValue(what, out var can)) _can[what] = can = Get(c, "can", what) == "1";
            return can;
        }
    }

    public static bool On(Context c, string what) => Get(c, what) == "1";

    /// <summary>Flips one of the phone's switches, saying why not if Android refuses.</summary>
    public static void Toggle(Context c, string what)
    {
        var why = Set(c, what, On(c, what) ? "0" : "1");
        if (why != "") Ui.Toast(c, why);
    }

    // ---------- small things the pages share ----------

    /// <summary>One of Android's own settings pages; its settings as a whole, should this Android not have that page.</summary>
    public static void Open(Context c, string action)
    {
        try { c.StartActivity(new Intent(action).AddFlags(ActivityFlags.NewTask)); }
        catch
        {
            try { c.StartActivity(new Intent(Android.Provider.Settings.ActionSettings).AddFlags(ActivityFlags.NewTask)); }
            catch (Exception ex) { Ui.Toast(c, ex.Message); }
        }
    }

    /// <summary>A row for what stays Android's: it opens Android's page, and looks like the way out it is.</summary>
    static Row Theirs(Context c, string title, string sub, string action) =>
        new() { Title = title, Sub = sub, Dim = true, Click = () => Open(c, action) };

    /// <summary>The page again now, and again once Android has caught up: a radio takes a moment to come on.</summary>
    static void Settle(Page page)
    {
        void Again() { if (page.IsAttachedToWindow) page.Reload(); }
        Again();
        HalcyonApp.Main.PostDelayed(Again, 700);
        HalcyonApp.Main.PostDelayed(Again, 2500);
    }

    /// <summary>
    /// One of the phone's switches. A system Phoenix flips it; any other opens Android's page for it, and says so.
    /// Null where the phone has no such thing.
    /// </summary>
    static Row? Switch(MainActivity a, Page page, string title, string what, string action, string sub = "")
    {
        var state = Get(a, what);
        if (state == "") return null;
        var system = Can(a, what);
        return new Row
        {
            Title = title, Trail = state == "1" ? "on" : "off",
            Sub = system ? sub : "Android keeps the switch for itself: tap to open it",
            Click = () =>
            {
                if (!system) { Open(a, action); return; }
                Toggle(a, what);
                Settle(page);
            }
        };
    }

    /// <summary>Adds the row if there is one (a switch the phone doesn't have gives none).</summary>
    static void Maybe(this List<Row> rows, Row? row) { if (row != null) rows.Add(row); }

    static int SystemInt(Context c, string name, int otherwise)
    {
        try { return Android.Provider.Settings.System.GetInt(c.ContentResolver, name, otherwise); } catch { return otherwise; }
    }

    static void PutSystem(Context c, string name, int value)
    {
        try { Android.Provider.Settings.System.PutInt(c.ContentResolver, name, value); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    static int GlobalInt(Context c, string name, int otherwise)
    {
        try { return Android.Provider.Settings.Global.GetInt(c.ContentResolver, name, otherwise); } catch { return otherwise; }
    }

    static void PutGlobal(Context c, string name, int value)
    {
        try { Android.Provider.Settings.Global.PutInt(c.ContentResolver, name, value); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    /// <summary>
    /// The settings any app may change once Android has been told it may (brightness, when the screen turns off, the
    /// sounds): a system Phoenix always may; any other is asked for once, on a page of Android's.
    /// </summary>
    static bool MayWrite(MainActivity a, List<Row> rows)
    {
        var can = Android.Provider.Settings.System.CanWrite(a);
        if (!can)
            rows.Add(new Row
            {
                Title = "allow Phoenix to change these…", Sub = "Android asks once, on a page of its own",
                Click = () =>
                {
                    try { a.StartActivity(new Intent(Android.Provider.Settings.ActionManageWriteSettings, Android.Net.Uri.Parse("package:" + a.PackageName))); }
                    catch (Exception ex) { Ui.Toast(a, ex.Message); }
                }
            });
        return can;
    }

    /// <summary>A slider in a dialog, for a volume or the brightness: it takes effect as it is dragged.</summary>
    static void Slide(MainActivity a, Page page, string title, int max, int now, Func<int, string> say, Action<int> changed)
    {
        var number = Ui.Text(a, say(now), 30, Th.Fg, Th.Light);
        var bar = new SeekBar(a) { Max = Math.Max(1, max), Progress = now };
        bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        bar.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        bar.SetPadding(Th.Dp(12), Th.Dp(14), Th.Dp(12), Th.Dp(10));
        bar.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            try { changed(e.Progress); } catch (Exception ex) { Ui.Toast(a, ex.Message); }
            number.Text = say(e.Progress);
        };
        var box = Ui.Column(a, number, bar);
        box.SetPadding(Th.Dp(20), Th.Dp(8), Th.Dp(20), 0);
        var d = Ui.Dialog(a).SetTitle(title)!.SetView(box)!.SetPositiveButton("Done", (_, _) => { })!.Show();
        if (d != null) d.DismissEvent += (_, _) => { if (page.IsAttachedToWindow) page.Reload(); };
    }

    static string Span(int ms) => ms < 60000 ? $"{ms / 1000} seconds" : ms == 60000 ? "1 minute" : $"{ms / 60000} minutes";

    static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} GB" : $"{b / (double)(1L << 20):0} MB";

    static string Offset(int minutes) => $"UTC{(minutes < 0 ? "−" : "+")}{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:00}";

    /// <summary>"America/Argentina/Buenos_Aires" as "Buenos Aires".</summary>
    static string City(string zone) => zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' ');

    // ---------- the sections ----------

    /// <summary>The sections, as settings lists them under "this phone": (id, name, what it holds).</summary>
    public static readonly (string Id, string Name, string About)[] Sections =
    {
        ("phone.network", "Network", "wi-fi, bluetooth, mobile data, airplane mode"),
        ("phone.screen", "Screen", "brightness, when it turns off, dark pages, navigation"),
        ("phone.sound", "Volume and sounds", "volumes, ringtone, vibrate, do not disturb"),
        ("phone.notifications", "Notifications", "which apps may send them, and showing them in the pull-down"),
        ("phone.apps", "Apps", "stop or remove an app, and its notifications"),
        ("phone.battery", "Battery and storage", "battery saver, and the space left"),
        ("phone.privacy", "Location and security", "location, the screen lock, what apps may do"),
        ("phone.time", "Date and time", "the clock, the time zone, 12 or 24 hours"),
        ("phone.system", "System", "language, keyboard, accounts, and about this phone")
    };

    /// <summary>All of them on one page (settings → home screen → this phone's settings).</summary>
    public static Page Hub(MainActivity a)
    {
        var page = new Page(a, "phone");
        return page.List(() =>
        {
            var rows = Sections.Select(s => new Row { Title = s.Name, Sub = s.About, Click = () => a.Push(Section(a, s.Id, s.Name)) }).ToList();
            rows.Add(Theirs(a, "all of Android's settings…", "whatever isn't here", Android.Provider.Settings.ActionSettings));
            return rows;
        });
    }

    /// <summary>One section's page. Making one changes nothing and asks Android only how things are: finding a setting makes them all.</summary>
    public static Page Section(MainActivity a, string id, string title)
    {
        var page = new Page(a, title) { FollowsPhone = true };
        return id switch
        {
            "phone.network" => page.List(() => Network(a, page)),
            "phone.screen" => page.List(() => Screen(a, page)),
            "phone.sound" => page.List(() => Sound(a, page)),
            "phone.notifications" => page.List(() => Notifications(a, page)),
            "phone.apps" => page.List(() => Apps(a)),
            "phone.battery" => page.List(() => Battery(a, page)),
            "phone.privacy" => page.List(() => Privacy(a, page)),
            "phone.time" => page.List(() => Time(a, page)),
            _ => page.List(() => About(a))
        };
    }

    static List<Row> Network(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        rows.Add(new Row { Title = "wi-fi", Trail = HomeScreen.WifiState(a), Sub = "networks nearby, and joining one", Click = () => a.Push(Connections.WifiPage(a)) });
        rows.Add(new Row { Title = "bluetooth", Trail = HomeScreen.BluetoothState(a), Sub = "paired devices, and pairing a new one", Click = () => a.Push(Connections.BluetoothPage(a)) });
        var sim = Get(a, "sim");
        if (sim != "") rows.Maybe(Switch(a, page, "mobile data", "data", Android.Provider.Settings.ActionDataRoamingSettings, sim));
        rows.Maybe(Switch(a, page, "airplane mode", "airplane", Android.Provider.Settings.ActionAirplaneModeSettings, "wi-fi, bluetooth and the mobile network all off"));
        rows.Maybe(Switch(a, page, "NFC", "nfc", Android.Provider.Settings.ActionNfcSettings, "for tapping the phone on a reader or a tag"));
        rows.Add(Row.Caption("ANDROID'S OWN PAGES"));
        if (sim != "") rows.Add(Theirs(a, "the SIM and mobile network…", "roaming, the kind of network, access points", Android.Provider.Settings.ActionNetworkOperatorSettings));
        rows.Add(Theirs(a, "hotspot, VPN and the rest…", "sharing the connection, a VPN, private DNS, data used", Android.Provider.Settings.ActionWirelessSettings));
        return rows;
    }

    static List<Row> Screen(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        var can = MayWrite(a, rows);
        void Put(string name, int value) { PutSystem(a, name, value); page.Reload(); }

        var auto = SystemInt(a, Android.Provider.Settings.System.ScreenBrightnessMode, 0) == 1;
        var level = SystemInt(a, Android.Provider.Settings.System.ScreenBrightness, 128);
        string Percent(int v) => $"{Math.Clamp((int)Math.Round(v * 100 / 255.0), 1, 100)}%";
        rows.Add(new Row
        {
            Title = "brightness", Trail = auto ? "by itself" : Percent(level), Dim = !can,
            Sub = auto ? "Android sets it from the light around the phone; dragging the slider takes it over" : "",
            Click = () =>
            {
                if (!can) return;
                Slide(a, page, "Brightness", 255, level, Percent, v =>
                {
                    // by hand from here on: with Android adjusting it by itself, the slider would be overruled at once
                    Android.Provider.Settings.System.PutInt(a.ContentResolver, Android.Provider.Settings.System.ScreenBrightnessMode, 0);
                    Android.Provider.Settings.System.PutInt(a.ContentResolver, Android.Provider.Settings.System.ScreenBrightness, Math.Max(3, v));
                });
            }
        });
        rows.Add(new Row
        {
            Title = "set the brightness by itself", Trail = auto ? "on" : "off", Dim = !can, Sub = "brighter in daylight, dimmer in the dark",
            Click = () => { if (can) Put(Android.Provider.Settings.System.ScreenBrightnessMode, auto ? 0 : 1); }
        });
        var timeout = SystemInt(a, Android.Provider.Settings.System.ScreenOffTimeout, 30000);
        rows.Add(new Row
        {
            Title = "turn the screen off after", Trail = Span(timeout), Dim = !can,
            Click = () =>
            {
                if (!can) return;
                Ui.Menu(a, "Turn the screen off after", new[] { 15000, 30000, 60000, 120000, 300000, 600000, 1800000 }
                    .Select(ms => ((ms == timeout ? "●  " : "○  ") + Span(ms), (Action)(() => Put(Android.Provider.Settings.System.ScreenOffTimeout, ms)))).ToArray());
            }
        });
        rows.Add(new Row
        {
            Title = "turn with the phone", Trail = Quick.Rotates(a) ? "on" : "off", Dim = !can, Sub = "the screen follows when the phone is held on its side",
            Click = () => { Quick.ToggleRotate(a); page.Reload(); }
        });

        rows.Add(Row.Caption("LOOK"));
        var system = Can(a, "night");
        var night = Get(a, "night");
        rows.Add(new Row
        {
            Title = "Android's own pages", Trail = night switch { "2" => "dark", "1" => "light", "" => "", _ => "by the clock" },
            Sub = system ? "Android's settings and dialogs, and apps that follow the phone. Phoenix's own theme is under Display."
                         : "Android keeps this for itself: tap to open it",
            Click = () =>
            {
                if (!system) { Open(a, Android.Provider.Settings.ActionDisplaySettings); return; }
                void Use(string mode) { var why = Set(a, "night", mode); if (why != "") Ui.Toast(a, why); Settle(page); }
                Ui.Menu(a, "Android's own pages", ((night == "2" ? "●  " : "○  ") + "dark", () => Use("2")), ((night == "1" ? "●  " : "○  ") + "light", () => Use("1")));
            }
        });
        rows.Maybe(Switch(a, page, "night light", "night-light", Android.Provider.Settings.ActionNightDisplaySettings, "warmer colours, easier on the eyes in the dark"));
        float scale = 1f;
        try { scale = Android.Provider.Settings.System.GetFloat(a.ContentResolver, Android.Provider.Settings.System.FontScale, 1f); } catch { }
        var sizes = new[] { (0.85f, "small"), (1f, "normal"), (1.15f, "large"), (1.3f, "larger") };
        rows.Add(new Row
        {
            Title = "text size across the phone", Trail = sizes.OrderBy(s => Math.Abs(s.Item1 - scale)).First().Item2, Dim = !can,
            Sub = "in every app, Phoenix too (on top of its own size, under Display)",
            Click = () =>
            {
                if (!can) return;
                Ui.Menu(a, "Text size across the phone", sizes.Select(s => ((Math.Abs(s.Item1 - scale) < 0.01f ? "●  " : "○  ") + s.Item2, (Action)(() =>
                {
                    if (Math.Abs(s.Item1 - scale) < 0.01f) return;
                    // Android draws every app again at the new size, Phoenix too: it comes back to this page
                    a.Intent!.PutExtra("pivot", "settings");
                    a.Intent.PutExtra("settings", "phone.screen");
                    try { Android.Provider.Settings.System.PutFloat(a.ContentResolver, Android.Provider.Settings.System.FontScale, s.Item1); }
                    catch (Exception ex) { Ui.Toast(a, ex.Message); }
                }))).ToArray());
            }
        });

        rows.Add(Row.Caption("LOCK AND NAVIGATION"));
        rows.Add(new Row
        {
            Title = "Phoenix lock screen", Trail = HomeScreen.LockOn(a) ? "on" : "off",
            Sub = "when the screen comes on: the time, the date and what is playing; swipe up to carry on",
            Click = () => { HomeScreen.SetLock(a, !HomeScreen.LockOn(a)); a.LockChanged(); page.Reload(); }
        });
        // only where Phoenix draws the navigation bar: a system image with Phoenix as its app switcher
        if (Recents.Works)
        {
            var nav = Get(a, "nav");
            var mine = Can(a, "nav");
            void Use(string kind)
            {
                if (kind == nav) return;
                // Android lays every app out again for the new bar, Phoenix too: it comes back to this page
                a.Intent!.PutExtra("pivot", "settings");
                a.Intent.PutExtra("settings", "phone.screen");
                var why = Set(a, "nav", kind);
                if (why != "") Ui.Toast(a, why);
                Settle(page);
            }
            rows.Add(new Row
            {
                Title = "getting around", Trail = nav == "gestures" ? "gestures" : "three buttons",
                Sub = !mine ? "Android keeps this for itself: tap to open it"
                    : nav == "gestures" ? "swipe up from the bottom edge for home, up and hold for the open apps, in from a side to go back"
                                        : "open apps, home and back along the bottom of the screen",
                Click = () =>
                {
                    if (!mine) { Open(a, Android.Provider.Settings.ActionDisplaySettings); return; }
                    Ui.Menu(a, "Getting around",
                        ((nav != "gestures" ? "●  " : "○  ") + "three buttons", () => Use("buttons")),
                        ((nav == "gestures" ? "●  " : "○  ") + "gestures", () => Use("gestures")));
                }
            });
            rows.Add(new Row
            {
                Title = "navigation buttons", Trail = HomeScreen.BackOnLeft(a) ? "back on the left" : "back on the right",
                Sub = HomeScreen.BackOnLeft(a) ? "back, home, open apps: Android's usual order" : "open apps, home, back",
                Click = () => { HomeScreen.SetBackOnLeft(a, !HomeScreen.BackOnLeft(a)); page.Reload(); }
            });
        }
        return rows;
    }

    static List<Row> Sound(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        var audio = (Android.Media.AudioManager)a.GetSystemService(Context.AudioService)!;
        void Volume(string name, Android.Media.Stream stream)
        {
            int now = 0, max = 1;
            try { now = audio.GetStreamVolume(stream); max = Math.Max(1, audio.GetStreamMaxVolume(stream)); } catch { return; }
            rows.Add(new Row
            {
                Title = name, Trail = now == 0 ? "silent" : $"{now} of {max}",
                Click = () => Slide(a, page, char.ToUpperInvariant(name[0]) + name[1..], max, now, v => v == 0 ? "silent" : $"{v} of {max}",
                    v => audio.SetStreamVolume(stream, v, 0))
            });
        }
        Volume("music volume", Android.Media.Stream.Music);
        Volume("ringtone volume", Android.Media.Stream.Ring);
        Volume("notification volume", Android.Media.Stream.Notification);
        Volume("alarm volume", Android.Media.Stream.Alarm);
        Volume("call volume", Android.Media.Stream.VoiceCall);

        rows.Add(Row.Caption("CALLS AND NOTIFICATIONS"));
        var mode = Android.Media.RingerMode.Normal;
        try { mode = audio.RingerMode; } catch { }
        void Ring(Android.Media.RingerMode to)
        {
            try { audio.RingerMode = to; }
            catch (Exception ex) { Ui.Toast(a, "Android wouldn't change that (do not disturb may be on): " + ex.Message); }
            Settle(page);
        }
        rows.Add(new Row
        {
            Title = "when the phone rings", Trail = mode == Android.Media.RingerMode.Vibrate ? "vibrate" : mode == Android.Media.RingerMode.Silent ? "stay silent" : "ring",
            Click = () => Ui.Menu(a, "When the phone rings",
                ((mode == Android.Media.RingerMode.Normal ? "●  " : "○  ") + "ring", () => Ring(Android.Media.RingerMode.Normal)),
                ((mode == Android.Media.RingerMode.Vibrate ? "●  " : "○  ") + "vibrate", () => Ring(Android.Media.RingerMode.Vibrate)),
                ((mode == Android.Media.RingerMode.Silent ? "●  " : "○  ") + "stay silent", () => Ring(Android.Media.RingerMode.Silent)))
        });
        rows.Add(new Row
        {
            Title = "do not disturb", Trail = Quick.Quiet(a) ? "on" : "off", Sub = "calls and notifications arrive without a sound, apart from the ones Android lets through",
            Click = () => { Quick.ToggleQuiet(a); Settle(page); }
        });

        rows.Add(Row.Caption("SOUNDS"));
        var can = MayWrite(a, rows);
        void Tone(string name, int kind) => rows.Add(new Row
        {
            Title = name, Trail = Get(a, "ringtone-name", kind.ToString()), Dim = !can,
            Click = () => { if (can) a.Push(Tones(a, name, kind)); }
        });
        Tone("ringtone", 1);
        Tone("notification sound", 2);
        Tone("alarm sound", 4);
        void Flag(string name, string setting, string sub)
        {
            var on = SystemInt(a, setting, 1) == 1;
            rows.Add(new Row { Title = name, Trail = on ? "on" : "off", Sub = sub, Dim = !can, Click = () => { if (!can) return; PutSystem(a, setting, on ? 0 : 1); page.Reload(); } });
        }
        Flag("touch sounds", Android.Provider.Settings.System.SoundEffectsEnabled, "a click when something is tapped");
        Flag("vibrate on touch", Android.Provider.Settings.System.HapticFeedbackEnabled, "a small buzz for the keyboard and for holding something down");
        return rows;
    }

    /// <summary>The sounds the phone has for one purpose (1 ringtone, 2 notification, 4 alarm): tapping one chooses it and plays it.</summary>
    static Page Tones(MainActivity a, string name, int kind)
    {
        var page = new Page(a, name);
        page.Closed = () => Set(a, "ringtone-hush", "");
        return page.List(() =>
        {
            var lines = Get(a, "ringtones", kind.ToString()).Split('\n');
            var now = lines[0].Split('?')[0];
            void Use(string address) { var why = Set(a, "ringtone", $"{kind}\t{address}"); if (why != "") Ui.Toast(a, why); page.Repaint(); page.Reload(); }
            var rows = new List<Row> { new() { Title = "none", IsCurrent = () => now == "", Click = () => Use("") } };
            foreach (var line in lines.Skip(1))
                if (line.Split('\t') is { Length: 2 } p)
                {
                    var address = p[1];
                    rows.Add(new Row { Title = p[0], IsCurrent = () => address == now, Click = () => Use(address) });
                }
            return rows;
        });
    }

    /// <summary>The phone's apps as settings list them: one each (not one per way in), the owner's own, by name.</summary>
    static List<HomeScreen.PhoneApp> OwnApps(Context c) =>
        HomeScreen.PhoneApps(c).Where(x => x.Mine).GroupBy(x => x.Component.PackageName).Select(g => g.First()).ToList();

    static int Uid(Context c, string package)
    {
#pragma warning disable CA1422
        try { return c.PackageManager!.GetApplicationInfo(package, 0)?.Uid ?? -1; } catch { return -1; }
#pragma warning restore CA1422
    }

    static List<Row> Notifications(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        var system = Can(a, "listener");
        var shown = PhoneNotifications.Allowed(a);
        rows.Add(new Row
        {
            Title = "show them in Phoenix's pull-down", Trail = shown ? "on" : "off",
            Sub = system ? "the phone's notifications, under the switches when the top of the screen is pulled down"
                         : "Android asks first, on its “notification access” page: tap to open it",
            Click = () =>
            {
                if (!system) { Open(a, Android.Provider.Settings.ActionNotificationListenerSettings); return; }
                var why = Set(a, "listener", shown ? "0" : "1");
                if (why != "") Ui.Toast(a, why);
                Settle(page);
            }
        });
        rows.Add(new Row
        {
            Title = "do not disturb", Trail = Quick.Quiet(a) ? "on" : "off",
            Click = () => { Quick.ToggleQuiet(a); Settle(page); }
        });
        if (Can(a, "notify"))
        {
            rows.Add(Row.Caption("APPS THAT MAY SEND THEM"));
            foreach (var app in OwnApps(a))
            {
                var package = app.Component.PackageName!;
                var uid = Uid(a, package);
                if (uid < 0) continue;
                var on = Get(a, "notify", $"{package}\t{uid}") == "1";
                rows.Add(new Row
                {
                    Title = app.Label, Trail = on ? "on" : "off",
                    Click = () => { var why = Set(a, "notify", $"{package}\t{uid}\t{(on ? "0" : "1")}"); if (why != "") Ui.Toast(a, why); page.Reload(); }
                });
            }
        }
        rows.Add(Theirs(a, "Android's notification page…", "the lock screen, the history, and each app's kinds of notification", "android.settings.NOTIFICATION_SETTINGS"));
        return rows;
    }

    static List<Row> Apps(MainActivity a)
    {
        var rows = OwnApps(a).Select(app => new Row
        {
            Title = app.Label, Sub = app.System ? "came with the phone" : "",
            Click = () => a.Push(AppPage(a, app))
        }).ToList();
        rows.Add(Theirs(a, "the apps that open links, calls and messages…", "Android's page for the default apps", Android.Provider.Settings.ActionManageDefaultAppsSettings));
        return rows;
    }

    static Page AppPage(MainActivity a, HomeScreen.PhoneApp app)
    {
        var page = new Page(a, app.Label) { FollowsPhone = true };
        var package = app.Component.PackageName!;
        return page.List(() =>
        {
            var rows = new List<Row>();
            rows.Add(new Row { Title = "open", Click = () => HomeScreen.Launch(a, app) });
            var uid = Uid(a, package);
            if (Can(a, "notify") && uid >= 0)
            {
                var on = Get(a, "notify", $"{package}\t{uid}") == "1";
                rows.Add(new Row
                {
                    Title = "notifications", Trail = on ? "on" : "off",
                    Click = () => { var why = Set(a, "notify", $"{package}\t{uid}\t{(on ? "0" : "1")}"); if (why != "") Ui.Toast(a, why); page.Reload(); }
                });
            }
            if (Can(a, "force-stop"))
            {
                rows.Add(new Row
                {
                    Title = "stop it", Sub = "closes it now, with whatever it was doing in the background, until it is next opened",
                    Click = () => Ui.Confirm(a, $"Stop {app.Label}?\n\nIt closes at once. Something it was in the middle of may be lost.", "Stop", () =>
                    {
                        var why = Set(a, "force-stop", package);
                        Ui.Toast(a, why != "" ? why : $"{app.Label} is stopped.");
                    })
                });
            }
            if (!app.System) rows.Add(new Row { Title = "remove it…", Sub = "Android asks before it does", Click = () => HomeScreen.Uninstall(a, app) });
            rows.Add(new Row { Title = "Android's page for it…", Sub = "what it is allowed to do, the space it takes, what it opens", Dim = true, Click = () => HomeScreen.AppInfo(a, app) });
            var version = "";
#pragma warning disable CA1422
            try { version = a.PackageManager!.GetPackageInfo(package, 0)?.VersionName ?? ""; } catch { }
#pragma warning restore CA1422
            rows.Add(Row.Note(version == "" ? package : $"version {version}  ·  {package}"));
            return rows;
        });
    }

    static List<Row> Battery(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        rows.Add(Row.Caption("BATTERY"));
        rows.Add(new Row { Title = "battery", Trail = HomeScreen.Battery(a) });
        rows.Maybe(Switch(a, page, "battery saver", "saver", Android.Provider.Settings.ActionBatterySaverSettings, "apps do less in the background, so a charge lasts longer"));
        rows.Add(Theirs(a, "what has used it…", "Android's page", Intent.ActionPowerUsageSummary));
        rows.Add(Row.Caption("STORAGE"));
        try
        {
            var fs = new StatFs(Android.OS.Environment.DataDirectory!.Path);
            rows.Add(new Row { Title = "space", Trail = $"{Bytes(fs.AvailableBytes)} free of {Bytes(fs.TotalBytes)}" });
        }
        catch { }
        rows.Add(Theirs(a, "what takes the space…", "Android's page", Android.Provider.Settings.ActionInternalStorageSettings));
        return rows;
    }

    static List<Row> Privacy(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        rows.Add(Row.Caption("LOCATION"));
        rows.Maybe(Switch(a, page, "location", "location", Android.Provider.Settings.ActionLocationSourceSettings, "apps that were allowed to can find where the phone is"));
        rows.Add(Theirs(a, "which apps may use it…", "Android's page", Android.Provider.Settings.ActionLocationSourceSettings));
        rows.Add(Row.Caption("LOCKING THE PHONE"));
        rows.Add(new Row
        {
            Title = "Phoenix lock screen", Trail = HomeScreen.LockOn(a) ? "on" : "off",
            Sub = "what shows when the screen comes on. It keeps no one out: a PIN is Android's, below",
            Click = () => { HomeScreen.SetLock(a, !HomeScreen.LockOn(a)); a.LockChanged(); page.Reload(); }
        });
        rows.Add(Theirs(a, "a PIN, pattern or password…", "Android's own lock, and the rest of its security page", Android.Provider.Settings.ActionSecuritySettings));
        rows.Add(Row.Caption("PRIVACY"));
        rows.Add(Theirs(a, "what apps are allowed to do…", "the camera, the microphone, contacts: Android's page", Android.Provider.Settings.ActionPrivacySettings));
        return rows;
    }

    static List<Row> Time(MainActivity a, Page page)
    {
        var rows = new List<Row>();
        bool auto = Can(a, "clock-auto"), clock = Can(a, "time"), zones = Can(a, "zone");
        var now = DateTime.Now;
        var day = Android.Text.Format.DateFormat.Is24HourFormat(a);
        var byNetwork = GlobalInt(a, Android.Provider.Settings.Global.AutoTime, 1) == 1;
        var zoneByNetwork = GlobalInt(a, Android.Provider.Settings.Global.AutoTimeZone, 1) == 1;
        void Do(string what, string value) { var why = Set(a, what, value); if (why != "") Ui.Toast(a, why); Settle(page); }
        const string theirs = "Android keeps this for itself: tap to open its page";
        void Theirs() => Open(a, Android.Provider.Settings.ActionDateSettings);

        rows.Add(new Row
        {
            Title = "set by the network", Trail = byNetwork ? "on" : "off",
            Sub = !auto ? theirs : byNetwork ? "the date and time come from the mobile network or the internet, once there is one" : "the date and time are set by hand, below",
            Click = () => { if (!auto) { Theirs(); return; } PutGlobal(a, Android.Provider.Settings.Global.AutoTime, byNetwork ? 0 : 1); Settle(page); }
        });
        rows.Add(new Row
        {
            Title = "date", Trail = now.ToString("d MMMM yyyy"), Dim = byNetwork || !clock, Sub = clock ? "" : theirs,
            Click = () =>
            {
                if (!clock) { Theirs(); return; }
                if (byNetwork) { Ui.Toast(a, "Switch “set by the network” off to set the date by hand."); return; }
                new Android.App.DatePickerDialog(a, Th.Dark ? Android.Resource.Style.ThemeDeviceDefaultDialogAlert : Android.Resource.Style.ThemeDeviceDefaultLightDialogAlert,
                    new PickedDate((y, m, d) => Do("date", $"{y}-{m + 1}-{d}")), now.Year, now.Month - 1, now.Day).Show();
            }
        });
        rows.Add(new Row
        {
            Title = "time", Trail = now.ToString(day ? "H:mm" : "h:mm tt"), Dim = byNetwork || !clock, Sub = clock ? "" : theirs,
            Click = () =>
            {
                if (!clock) { Theirs(); return; }
                if (byNetwork) { Ui.Toast(a, "Switch “set by the network” off to set the time by hand."); return; }
                new Android.App.TimePickerDialog(a, Th.Dark ? Android.Resource.Style.ThemeDeviceDefaultDialogAlert : Android.Resource.Style.ThemeDeviceDefaultLightDialogAlert,
                    new PickedTime((h, m) => Do("time", $"{h}:{m}")), now.Hour, now.Minute, day).Show();
            }
        });

        rows.Add(Row.Caption("TIME ZONE"));
        rows.Add(new Row
        {
            Title = "set by the network", Trail = zoneByNetwork ? "on" : "off", Sub = auto ? "" : theirs,
            Click = () => { if (!auto) { Theirs(); return; } PutGlobal(a, Android.Provider.Settings.Global.AutoTimeZone, zoneByNetwork ? 0 : 1); Settle(page); }
        });
        var zone = Get(a, "zone").Split('\t');
        rows.Add(new Row
        {
            Title = "time zone", Trail = zone.Length == 2 && int.TryParse(zone[1], out var ahead) ? $"{City(zone[0])}  ·  {Offset(ahead)}" : "",
            Dim = zoneByNetwork || !zones, Sub = zones ? "" : theirs,
            Click = () =>
            {
                if (!zones) { Theirs(); return; }
                if (zoneByNetwork) { Ui.Toast(a, "Switch “set by the network” off, just above, to choose the time zone by hand."); return; }
                a.Push(Zones(a, ""));
            }
        });

        rows.Add(Row.Caption("HOW THE TIME IS WRITTEN"));
        var can = MayWrite(a, rows);
        rows.Add(new Row
        {
            Title = "24-hour clock", Trail = day ? "on" : "off", Sub = day ? "13:00" : "1:00 PM", Dim = !can,
            Click = () =>
            {
                if (!can) return;
                try { Android.Provider.Settings.System.PutString(a.ContentResolver, Android.Provider.Settings.System.Time1224, day ? "12" : "24"); }
                catch (Exception ex) { Ui.Toast(a, ex.Message); }
                page.Reload();
            }
        });
        return rows;
    }

    class PickedDate(Action<int, int, int> picked) : Java.Lang.Object, Android.App.DatePickerDialog.IOnDateSetListener
    {
        public void OnDateSet(DatePicker? view, int year, int month, int dayOfMonth) => picked(year, month, dayOfMonth);
    }

    class PickedTime(Action<int, int> picked) : Java.Lang.Object, Android.App.TimePickerDialog.IOnTimeSetListener
    {
        public void OnTimeSet(TimePicker? view, int hourOfDay, int minute) => picked(hourOfDay, minute);
    }

    /// <summary>The time zones, a part of the world at a time: first the parts ("Europe"), then the places in one.</summary>
    static Page Zones(MainActivity a, string part)
    {
        var page = new Page(a, part == "" ? "time zone" : part);
        return page.List(() =>
        {
            var zones = new List<(string Id, int Ahead)>();
            foreach (var line in Get(a, "zones").Split('\n'))
                if (line.Split('\t') is { Length: 2 } p && int.TryParse(p[1], out var ahead)) zones.Add((p[0], ahead));
            var now = Get(a, "zone").Split('\t')[0];
            if (part == "")
                return zones.GroupBy(z => z.Id[..z.Id.IndexOf('/')]).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
                {
                    var name = g.Key;
                    return new Row { Title = name, Trail = g.Count() == 1 ? "1 place" : $"{g.Count()} places", IsCurrent = () => now.StartsWith(name + "/"), Click = () => a.Push(Zones(a, name)) };
                }).ToList();
            return zones.Where(z => z.Id.StartsWith(part + "/")).OrderBy(z => City(z.Id), StringComparer.CurrentCultureIgnoreCase).Select(z =>
            {
                var id = z.Id;
                return new Row
                {
                    Title = City(id), Trail = Offset(z.Ahead), IsCurrent = () => id == now,
                    Click = () =>
                    {
                        var why = Set(a, "zone", id);
                        Ui.Toast(a, why != "" ? why : $"The time zone is now {City(id)}.");
                        // chosen: back past the list of regions to the date and time page
                        if (why == "") { a.Pop(); a.Pop(); } else page.Reload();
                    }
                };
            }).ToList();
        });
    }

    static List<Row> About(MainActivity a)
    {
        var rows = new List<Row>();
        rows.Add(Row.Caption("ANDROID'S OWN PAGES"));
        rows.Add(Theirs(a, "languages…", "", Android.Provider.Settings.ActionLocaleSettings));
        rows.Add(Theirs(a, "keyboard…", "", Android.Provider.Settings.ActionInputMethodSettings));
        rows.Add(Theirs(a, "accounts…", "", Android.Provider.Settings.ActionSyncSettings));
        rows.Add(Theirs(a, "accessibility…", "", Android.Provider.Settings.ActionAccessibilitySettings));
        rows.Add(Theirs(a, "developer options…", "", Android.Provider.Settings.ActionApplicationDevelopmentSettings));
        rows.Add(Theirs(a, "all of Android's settings…", "the reset, and whatever isn't in Phoenix", Android.Provider.Settings.ActionSettings));

        rows.Add(Row.Caption("ABOUT THIS PHONE"));
        // a generic Android image doesn't know who made the phone it is on, and says "unknown"
        var maker = Build.Manufacturer is { Length: > 0 } m && !m.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? m + " " : "";
        rows.Add(new Row { Title = maker + Build.Model });
        rows.Add(new Row { Title = "Android", Trail = Build.VERSION.Release ?? "" });
        if (Build.VERSION.SecurityPatch is { Length: > 0 } patch) rows.Add(new Row { Title = "security update", Trail = patch });
        rows.Add(new Row { Title = "build", Sub = Build.Display ?? "" });
        try { rows.Add(new Row { Title = "Phoenix", Trail = a.PackageManager!.GetPackageInfo(a.PackageName!, 0)?.VersionName ?? "" }); } catch { }
        var up = TimeSpan.FromMilliseconds(SystemClock.ElapsedRealtime());
        rows.Add(new Row { Title = "switched on for", Trail = up.TotalDays >= 1 ? $"{(int)up.TotalDays} days {up.Hours} hours" : up.TotalHours >= 1 ? $"{up.Hours} hours {up.Minutes} minutes" : $"{up.Minutes} minutes" });
        return rows;
    }
}
