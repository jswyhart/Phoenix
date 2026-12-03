using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;

namespace Halcyon.Droid;

/// <summary>
/// Safe mode: what Phoenix shows when it couldn't start properly (it stopped while starting several times in a row, its
/// collection or player wouldn't start, or its first page couldn't be put together). As a phone's home screen Phoenix
/// has to come up with something, and this is the least that keeps the phone usable: what went wrong, a way to start
/// Phoenix again, Android's settings, and the phone's apps. It uses nothing of Phoenix's own (no collection, player,
/// theme or page code), only plain Android views, so that whatever broke those can't break this.
/// </summary>
[Activity(Name = "com.halcyon.player.SafeActivity", Label = "Phoenix", Exported = false, LaunchMode = LaunchMode.SingleTask,
          Theme = "@android:style/Theme.Material.NoActionBar", ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public class SafeActivity : Activity
{
    static readonly Color Bg = Color.ParseColor("#141414"), Fg = Color.ParseColor("#F2F2F2"), Dim = Color.ParseColor("#A6A6A6"), Accent = Color.ParseColor("#E0447C");

    int Dp(float dp) => (int)(dp * Resources!.DisplayMetrics!.Density + 0.5f);

    TextView Line(string text, float sp, Color color, Action? click = null)
    {
        var t = new TextView(this) { Text = text };
        t.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        t.SetTextColor(color);
        t.SetPadding(Dp(20), Dp(11), Dp(20), Dp(11));
        if (click != null)
        {
            t.Clickable = true;
            t.Click += (_, _) => { try { click(); } catch (Exception ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); } };
        }
        return t;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.SetPadding(0, Dp(28), 0, Dp(28));
        var title = Line("phoenix", 40, Fg);
        title.Typeface = Typeface.Create("sans-serif-light", TypefaceStyle.Normal);
        list.AddView(title);
        list.AddView(Line("SAFE MODE", 12, Dim));
        var why = HalcyonApp.Trouble == "" ? "Phoenix couldn't start properly." : HalcyonApp.Trouble;
        list.AddView(Line(why + "\n\nYour music and settings haven't been changed. The phone's apps are below.", 15, Dim));

        list.AddView(Line("start Phoenix again", 18, Accent, Restart));
        list.AddView(Line("Android's settings", 18, Fg, () => StartActivity(new Intent(Android.Provider.Settings.ActionSettings).AddFlags(ActivityFlags.NewTask))));
        list.AddView(Line("choose the home app…", 18, Fg, () => StartActivity(new Intent(Android.Provider.Settings.ActionHomeSettings).AddFlags(ActivityFlags.NewTask))));
        list.AddView(Line("about Phoenix (update or remove it)…", 18, Fg, () =>
            StartActivity(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse("package:" + PackageName)).AddFlags(ActivityFlags.NewTask))));

        list.AddView(Line("APPS", 12, Dim));
        foreach (var (label, open) in Apps()) list.AddView(Line(label, 18, Fg, open));

        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(Bg);
        scroll.SetFitsSystemWindows(true);
        scroll.AddView(list);
        SetContentView(scroll);
    }

    /// <summary>Phoenix is ended and started afresh, as an ordinary start (as the home app, Android brings it straight back).</summary>
    void Restart()
    {
        try { GetSharedPreferences("health", FileCreationMode.Private)!.Edit()!.PutInt("starts", 0)!.Commit(); } catch { }
        try
        {
            // asked to come back in a moment, for when Phoenix isn't the home app and Android wouldn't bring it back itself
            var again = PackageManager!.GetLaunchIntentForPackage(PackageName!);
            if (again != null && GetSystemService(AlarmService) is AlarmManager alarms)
                alarms.Set(AlarmType.ElapsedRealtime, SystemClock.ElapsedRealtime() + 400,
                    PendingIntent.GetActivity(this, 0, again.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTask), PendingIntentFlags.Immutable | PendingIntentFlags.CancelCurrent)!);
        }
        catch { }
        FinishAffinity();
        Java.Lang.JavaSystem.Exit(0);
    }

    /// <summary>The phone's other apps by name, each with what opens it.</summary>
    List<(string, Action)> Apps()
    {
        var found = new List<(string Label, Action Open)>();
        try
        {
            if (GetSystemService(LauncherAppsService) is LauncherApps launcher)
                foreach (var profile in launcher.Profiles ?? new List<UserHandle>())
                    foreach (var info in launcher.GetActivityList(null, profile) ?? new List<LauncherActivityInfo>())
                    {
                        if (info.ComponentName is not { } component || component.PackageName == PackageName) continue;
                        var user = profile;
                        found.Add((info.Label ?? component.PackageName!, () => launcher.StartMainActivity(component, user, null, null)));
                    }
        }
        catch { }
        if (found.Count == 0)
            try
            {
                var launch = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher);
#pragma warning disable CA1422
                foreach (var r in PackageManager!.QueryIntentActivities(launch, (PackageInfoFlags)0))
#pragma warning restore CA1422
                {
                    if (r.ActivityInfo is not { } info || info.PackageName == PackageName) continue;
                    var component = new ComponentName(info.PackageName!, info.Name!);
                    found.Add((r.LoadLabel(PackageManager)?.ToString() ?? info.PackageName!,
                        () => StartActivity(new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher).SetComponent(component).AddFlags(ActivityFlags.NewTask))));
                }
            }
            catch { }
        return found.OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).Select(x => (x.Label, x.Open)).ToList();
    }

    // Back has nowhere to go from here.
#pragma warning disable CS0672, CA1422
    public override void OnBackPressed() { }
#pragma warning restore CS0672, CA1422
}
