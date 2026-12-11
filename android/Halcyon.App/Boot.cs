using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;

namespace Halcyon.Droid;

/// <summary>
/// What Phoenix shows as the home screen after the phone has been switched on and before it is unlocked for the first
/// time. Until then Android keeps every app's files locked away (Phoenix's collection and settings among them), and only
/// lets the parts of an app that say they can do without them run; a home app that can't is replaced by Android's own
/// blank "Phone is starting" page. This is the part that can: the time, the date, the battery and "unlock to continue",
/// in Phoenix's colours (kept in the small store Android leaves open, see Remember). Like safe mode it uses nothing of
/// Phoenix's own, only plain views. When the phone is unlocked Phoenix starts again, properly (HalcyonApp.WaitForUnlock).
/// </summary>
[Activity(Name = "com.halcyon.player.BootActivity", Label = "Phoenix", Exported = false, DirectBootAware = true, ExcludeFromRecents = true,
          Theme = "@android:style/Theme.Material.NoActionBar", ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public class BootActivity : Activity
{
    const string Store = "boot";
    TextView _time = null!, _date = null!, _battery = null!;
    readonly Handler _main = new(Looper.MainLooper!);
    Action _tick = null!;

    /// <summary>The colours of the theme in use, kept where they can be read before the phone is unlocked.</summary>
    public static void Remember(Context c)
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(24)) return;
            c.CreateDeviceProtectedStorageContext()!.GetSharedPreferences(Store, FileCreationMode.Private)!.Edit()!
                .PutInt("bg", Th.Bg.ToArgb())!.PutInt("fg", Th.Fg.ToArgb())!.PutInt("dim", Th.FgDim.ToArgb())!
                .PutInt("accent", Th.Accent.ToArgb())!.Apply();   // the keyboard reads them too (Java/Keyboard.java)
        }
        catch { }
    }

    /// <summary>The phone has been switched on but not unlocked yet: Phoenix's files can't be read.</summary>
    public static bool Locked(Context c)
    {
        try { return OperatingSystem.IsAndroidVersionAtLeast(24) && c.GetSystemService(UserService) is UserManager { IsUserUnlocked: false }; }
        catch { return false; }
    }

    int Dp(float dp) => (int)(dp * Resources!.DisplayMetrics!.Density + 0.5f);

    TextView Line(string text, float sp, Color color, string family)
    {
        var t = new TextView(this) { Text = text };
        t.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        t.SetTextColor(color);
        t.Typeface = Typeface.Create(family, TypefaceStyle.Normal);
        t.SetPadding(Dp(24), 0, Dp(24), 0);
        t.SetIncludeFontPadding(false);
        return t;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // unlocked meanwhile, and Phoenix started again: on to Phoenix itself
        if (!Locked(this)) { GoOn(); return; }

        Color bg = Color.ParseColor("#141414"), fg = Color.ParseColor("#F2F2F2"), dim = Color.ParseColor("#A6A6A6");
        try
        {
            var kept = CreateDeviceProtectedStorageContext()!.GetSharedPreferences(Store, FileCreationMode.Private)!;
            if (kept.Contains("bg")) { bg = new Color(kept.GetInt("bg", 0)); fg = new Color(kept.GetInt("fg", 0)); dim = new Color(kept.GetInt("dim", 0)); }
        }
        catch { }

        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetGravity(GravityFlags.Bottom);
        column.SetPadding(0, Dp(40), 0, Dp(56));
        column.AddView(_time = Line("", 84, fg, "sans-serif-light"));
        column.AddView(_date = Line("", 22, fg, "sans-serif-light"));
        _date.SetPadding(Dp(28), Dp(6), Dp(24), 0);
        column.AddView(_battery = Line("", 14, dim, "sans-serif"));
        _battery.SetPadding(Dp(28), Dp(14), Dp(24), 0);
        var unlock = Line("unlock to continue", 14, dim, "sans-serif");
        unlock.SetPadding(Dp(28), Dp(6), Dp(24), 0);
        column.AddView(unlock);

        var root = new FrameLayout(this);
        root.SetBackgroundColor(bg);
        root.SetFitsSystemWindows(true);
        root.AddView(column, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(root);
        Window!.SetStatusBarColor(bg);
        Window.SetNavigationBarColor(bg);

        _tick = () =>
        {
            if (!Locked(this)) { GoOn(); return; }   // in case the word that the phone was unlocked never came
            Show();
            _main.PostDelayed(_tick, 5000);
        };
    }

    void Show()
    {
        var now = DateTime.Now;
        _time.Text = Android.Text.Format.DateFormat.Is24HourFormat(this) ? now.ToString("H:mm") : now.ToString("h:mm");
        _date.Text = now.ToString("dddd, MMMM d").ToLowerInvariant();
        var battery = "";
        try
        {
            var bm = (BatteryManager?)GetSystemService(BatteryService);
            var pct = bm?.GetIntProperty((int)BatteryProperty.Capacity) ?? -1;
            if (pct is >= 0 and <= 100) battery = pct + "%" + (bm!.IsCharging ? "  ·  charging" : "");
        }
        catch { }
        _battery.Text = battery;
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (_tick == null) return;
        _main.RemoveCallbacks(_tick);
        _tick();
    }

    protected override void OnPause()
    {
        if (_tick != null) _main.RemoveCallbacks(_tick);
        base.OnPause();
    }

    /// <summary>Phoenix itself, in place of this page.</summary>
    void GoOn()
    {
        // still the Phoenix that started without its files: it has to start afresh first, and Android then brings its home screen back
        if (HalcyonApp.Locked) { FinishAffinity(); Process.KillProcess(Process.MyPid()); return; }
        try { StartActivity(new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop)); } catch { }
        Finish();
    }

    // Back has nowhere to go from here.
#pragma warning disable CS0672, CA1422
    public override void OnBackPressed() { }
#pragma warning restore CS0672, CA1422
}
