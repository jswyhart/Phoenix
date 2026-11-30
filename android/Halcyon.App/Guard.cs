using Android.AccessibilityServices;
using Android.App.Admin;
using Android.Content;
using Android.OS;
using Android.Views.Accessibility;

namespace Halcyon.Droid;

/// <summary>
/// Keeps Android's own pull-down and app switcher out of the way while Phoenix is the phone's home screen, on a phone
/// that hasn't been handed over to Phoenix entirely (see <see cref="LockDown"/>). Android only lets an "accessibility
/// service" do this, which the user switches on by hand in Android's settings. It watches which screen comes to the
/// front and nothing else: it cannot read what is on screen (canRetrieveWindowContent is off).
///   · Android's pull-down opened over Phoenix: it is closed again (Phoenix shows its own).
///   · Android's app switcher opened: Phoenix comes back instead, on its "apps" page with the recent apps first.
/// </summary>
[Service(Name = "com.halcyon.player.Guard", Label = "Phoenix", Exported = true, Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE")]
[IntentFilter(new[] { "android.accessibilityservice.AccessibilityService" })]
[MetaData("android.accessibilityservice", Resource = "@xml/guard")]
public class Guard : AccessibilityService
{
    static Guard? _live;
    static bool _switch;

    /// <summary>Switched on in Android's accessibility settings, and running.</summary>
    public static bool Live => _live != null;

    protected override void OnServiceConnected() { base.OnServiceConnected(); _live = this; }
    public override bool OnUnbind(Intent? intent) { _live = null; return base.OnUnbind(intent); }
    public override void OnInterrupt() { }

    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (e == null || e.EventType != EventTypes.WindowStateChanged || !HomeScreen.On) return;
        // Android's app switcher is the same screen on every phone, whichever app is the home screen
        if (e.ClassName?.ToString()?.Contains("RecentsActivity") == true)
        {
            _switch = true;
            PerformGlobalAction(GlobalAction.Home);
        }
    }

    /// <summary>True once after Android's app switcher was turned away: Phoenix then shows its own.</summary>
    public static bool TakeSwitch()
    {
        var was = _switch;
        _switch = false;
        return was;
    }

    /// <summary>Closes Android's pull-down if it is open (Android 12 and later; nothing happens otherwise).</summary>
    public static void DismissShade()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.S) return;
        try { _live?.PerformGlobalAction((GlobalAction)15); } catch { }   // GLOBAL_ACTION_DISMISS_NOTIFICATION_SHADE
    }
}

/// <summary>What makes Phoenix the phone's "device owner": the entry Android's set-up command names.</summary>
[BroadcastReceiver(Name = "com.halcyon.player.Admin", Label = "Phoenix", Exported = true, Permission = "android.permission.BIND_DEVICE_ADMIN")]
[MetaData("android.app.device_admin", Resource = "@xml/device_admin")]
[IntentFilter(new[] { "android.app.action.DEVICE_ADMIN_ENABLED" })]
public class Admin : DeviceAdminReceiver { }

/// <summary>
/// The way back out from a computer, if Phoenix can't be reached on the phone itself:
/// adb shell am broadcast -a com.halcyon.player.RELEASE -n com.halcyon.player/.Release
/// Only the computer's command line (and Android itself) may send it.
/// </summary>
[BroadcastReceiver(Name = "com.halcyon.player.Release", Exported = true, Permission = "android.permission.DUMP")]
[IntentFilter(new[] { "com.halcyon.player.RELEASE" })]
public class Release : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) { if (context != null) LockDown.GiveUp(context); }
}

/// <summary>
/// A phone handed over to Phoenix entirely: a freshly reset phone, with no accounts on it, can make Phoenix its "device
/// owner" with one command from a computer (adb shell dpm set-device-owner com.halcyon.player/.Admin). Phoenix, as the
/// home screen, then switches Android's status bar, pull-down, notifications and app switcher off everywhere, in every
/// app, and its own take their place. The other apps still open.
/// </summary>
public static class LockDown
{
    static DevicePolicyManager Dpm(Context c) => (DevicePolicyManager)c.GetSystemService(Context.DevicePolicyService)!;
    static ComponentName Who(Context c) => new(c, Java.Lang.Class.FromType(typeof(Admin)));
    static ISharedPreferences Prefs(Context c) => c.GetSharedPreferences("home", FileCreationMode.Private)!;

    public const string SetUpCommand = "adb shell dpm set-device-owner com.halcyon.player/.Admin";

    public static bool Owner(Context c)
    {
        try { return Dpm(c).IsDeviceOwnerApp(c.PackageName); } catch { return false; }
    }

    public static bool Wanted(Context c) => Prefs(c).GetBoolean("lockdown", true);
    public static void SetWanted(Context c, bool on) => Prefs(c).Edit()!.PutBoolean("lockdown", on)!.Apply();

    static bool Locked(Context c)
    {
        try { return ((ActivityManager)c.GetSystemService(Context.ActivityService)!).LockTaskModeState != LockTaskMode.None; }
        catch { return false; }
    }

    /// <summary>Puts the phone in, or takes it out of, the locked-down state, as the switches say. Called whenever Phoenix comes to the front.</summary>
    public static void Apply(Activity a)
    {
        if (!Owner(a)) return;
        try
        {
            if (!HomeScreen.On || !Wanted(a))
            {
                if (Locked(a)) a.StopLockTask();
                return;
            }
            // every app that can be opened stays allowed, with the Android pieces Phoenix's own pages hand over to
            var allowed = HomeScreen.Packages(a).Append(a.PackageName!)
                .Concat(new[] { "com.android.settings", "com.android.systemui", "com.android.permissioncontroller", "com.google.android.permissioncontroller", "com.android.packageinstaller", "com.google.android.packageinstaller" })
                .Distinct().ToArray();
            var dpm = Dpm(a);
            dpm.SetLockTaskPackages(Who(a), allowed);
            // kept: the Home button, the power menu and the lock screen. Left out, and so switched off: the status bar
            // and its pull-down, notifications, and the app switcher.
            if (Build.VERSION.SdkInt >= BuildVersionCodes.P) dpm.SetLockTaskFeatures(Who(a), (LockTaskFeatures)(4 | 16 | 32));
            if (!Locked(a)) a.StartLockTask();
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("locking the phone down failed: " + ex.Message); }
    }

    /// <summary>Hands the phone back to Android for good: Phoenix stops being its device owner (and can be uninstalled again).</summary>
    public static void GiveUp(Context c)
    {
        try
        {
            SetWanted(c, false);
            if (c is Activity a && Locked(a)) a.StopLockTask();
#pragma warning disable CA1422
            if (Owner(c)) Dpm(c).ClearDeviceOwnerApp(c.PackageName);
#pragma warning restore CA1422
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Warn("handing the phone back failed: " + ex.Message); }
    }
}
