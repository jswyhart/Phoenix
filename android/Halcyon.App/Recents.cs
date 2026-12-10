using Android.Content;
using Android.Runtime;

namespace Halcyon.Droid;

/// <summary>
/// Phoenix's own app switcher: the apps that are open, each with a picture of how it was left, to switch to or close.
/// Android gives this only to the system, so it works only in a Phoenix signed with the system's key and named as the
/// system's recents component (a system image built around Phoenix); everywhere else <see cref="Works"/> is false and
/// the phone's own app switcher is used as before. The Android side is Java/RecentsBridge.java and RecentsService.java.
/// </summary>
public static class Recents
{
    public record OpenApp(int Id, string Package, string Label, string Picture);

    const string Bridge = "com/halcyon/player/RecentsBridge";
    static bool? _works;

    /// <summary>This Phoenix is allowed to see and switch between the open apps.</summary>
    public static bool Works
    {
        get
        {
            if (_works == null)
                try
                {
                    var cls = JNIEnv.FindClass(Bridge);
                    _works = JNIEnv.CallStaticBooleanMethod(cls, JNIEnv.GetStaticMethodID(cls, "works", "()Z"));
                }
                catch { _works = false; }
            return _works == true;
        }
    }

    /// <summary>The open apps, the most recent first (not Phoenix itself). Slow enough to keep off the main thread.</summary>
    public static List<OpenApp> List(Context c, int max = 12)
    {
        var found = new List<OpenApp>();
        try
        {
            var cls = JNIEnv.FindClass(Bridge);
            var method = JNIEnv.GetStaticMethodID(cls, "list", "(Landroid/content/Context;I)[Ljava/lang/String;");
            var lines = JNIEnv.CallStaticObjectMethod(cls, method, new JValue(c.ApplicationContext!), new JValue(max));
            foreach (var line in JNIEnv.GetArray<string>(lines) ?? Array.Empty<string>())
                if (line.Split('\t') is { Length: 4 } p && int.TryParse(p[0], out var id)) found.Add(new OpenApp(id, p[1], p[2], p[3]));
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("listing the open apps failed: " + ex.Message); }
        return found;
    }

    static bool Call(string name, int id)
    {
        try
        {
            var cls = JNIEnv.FindClass(Bridge);
            return JNIEnv.CallStaticBooleanMethod(cls, JNIEnv.GetStaticMethodID(cls, name, "(I)Z"), new JValue(id));
        }
        catch { return false; }
    }

    /// <summary>
    /// Phoenix's theme, handed to its own navigation bar (Java/NavBar.java), which Phoenix draws where it is the
    /// system's launcher and app switcher.
    /// </summary>
    public static void Theme()
    {
        try
        {
            var cls = JNIEnv.FindClass("com/halcyon/player/RecentsService");
            JNIEnv.CallStaticVoidMethod(cls, JNIEnv.GetStaticMethodID(cls, "theme", "(II)V"), new JValue(Th.Bg.ToArgb()), new JValue(Th.Fg.ToArgb()));
        }
        catch { }
    }

    /// <summary>
    /// Which way round Phoenix's navigation bar has its buttons: back on the left, as Android has them, or (as Phoenix
    /// has them unless told otherwise) the open apps on the left and back on the right. See HomeScreen.BackOnLeft.
    /// </summary>
    public static void Order(bool backOnLeft)
    {
        try
        {
            var cls = JNIEnv.FindClass("com/halcyon/player/RecentsService");
            JNIEnv.CallStaticVoidMethod(cls, JNIEnv.GetStaticMethodID(cls, "order", "(Z)V"), new JValue(backOnLeft));
        }
        catch { }
    }

    public static bool Switch(int id) => Call("open", id);
    public static bool Close(int id) => Call("close", id);

    /// <summary>
    /// The page: a grid of the open apps as they were left. A tap switches to one; swiping one away sideways closes
    /// it, as does holding it down; "close all" is at the top.
    /// </summary>
    public static Page Page(MainActivity a)
    {
        var apps = new List<OpenApp>();
        var loaded = false;
        var page = new Page(a, "open apps");
        Content Show() => new(apps.Select(app => new Row
        {
            Title = app.Label, Art = app.Picture, ArtShape = 2,
            Click = () => { if (Switch(app.Id)) a.LeaveRecents(); else Ui.Toast(a, "That app is no longer open."); },
            Long = () => Ui.Menu(a, app.Label,
                ("switch to it", () => { if (Switch(app.Id)) a.LeaveRecents(); }),
                ("close it", () => Shut(app))),
            Swipe = () => Shut(app)
        }).ToList(), GridDp: 150, Ratio: 2.0f, Empty: loaded ? "No other apps are open." : "Looking at what is open…");
        // closed: gone from the page at once, and Android asked again in case it had more to say
        void Shut(OpenApp app)
        {
            Close(app.Id);
            apps = apps.Where(other => other.Id != app.Id).ToList();
            page.Reload();
            Load();
        }
        void Load() => Task.Run(() =>
        {
            var found = List(a);
            HalcyonApp.Main.Post(() => { apps = found; loaded = true; page.Reload(); });
        });
        page.Actions(new (string, Action)[]
        {
            ("close all", () => { foreach (var app in apps.ToList()) Close(app.Id); Load(); }),
        });
        page.Show(Show);
        Load();
        // the app that was just left gets its picture as it goes: looked at again once it has
        HalcyonApp.Main.PostDelayed(Load, 900);
        return page;
    }
}
