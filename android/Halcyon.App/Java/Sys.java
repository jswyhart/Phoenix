package com.halcyon.player;

import android.app.AlarmManager;
import android.app.NotificationManager;
import android.app.UiModeManager;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.location.LocationManager;
import android.media.Ringtone;
import android.media.RingtoneManager;
import android.net.ConnectivityManager;
import android.net.Uri;
import android.net.wifi.WifiConfiguration;
import android.net.wifi.WifiManager;
import android.nfc.NfcAdapter;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.Process;
import android.os.UserHandle;
import android.provider.Settings;
import android.telephony.TelephonyManager;

import java.lang.reflect.InvocationTargetException;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.List;
import java.util.TimeZone;

/**
 * The phone's own switches, the ones Android keeps for the system's apps: airplane mode, the Wi-Fi switch and joining
 * a network, mobile data, location, battery saver, Android's dark pages, stopping an app, an app's notifications, the
 * clock. Phoenix's settings pages (Phone.cs) ask through here. Each thing needs a permission Android gives only to
 * the system's own apps, so it works in a system image built around Phoenix; {@code get("can", thing)} says whether
 * this Phoenix may do that one thing, and where it may not Phone.cs opens Android's own page instead. It is asked
 * thing by thing because Android decides permission by permission: since Android 15 an update installed over the
 * image's own Phoenix is given only what the image's copy asked for, however it is signed, so a newer Phoenix put on
 * over USB can do what the image's could and no more until the image itself is rebuilt.
 *
 * Two doors, both with words in and words out, so that the C# side needs to know only two methods:
 * {@link #get} answers a question ("" when there is no answer), {@link #set} changes something ("" when done,
 * otherwise why not, in words that can be shown). Several answers come as lines, and the parts of one as tabs.
 *
 * Much of this is not in the Android an app is compiled against and is found by name. Each such step is tried and its
 * failure reported, never assumed: a later Android may have moved it.
 */
public final class Sys {
    private Sys() { }

    private static final String GESTURES = "com.android.internal.systemui.navbar.gestural";
    private static final String BUTTONS = "com.android.internal.systemui.navbar.threebutton";
    private static final String LISTENER = "com.halcyon.player.PhoneNotifications";
    private static final String KEYBOARD = "com.halcyon.player/.Keyboard";   // as Android names a keyboard: package/class

    private static boolean on(String value) { return "1".equals(value); }

    private static boolean has(Context c, String permission) {
        return c.checkSelfPermission("android.permission." + permission) == PackageManager.PERMISSION_GRANTED;
    }

    /** One of the apps the phone came with (a later version of it too). Android lets those flip the two radios' switches. */
    private static boolean builtIn(Context c) {
        return (c.getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_SYSTEM) != 0;
    }

    /** Whether this Phoenix may do one thing itself: the name of a switch, or of what a {@link #set} changes. */
    private static boolean can(Context c, String what) {
        switch (what) {
            case "ringtone": case "ringtone-hush": return true;   // any app, once allowed to change settings
            case "wifi": return has(c, "NETWORK_SETTINGS") || builtIn(c);
            case "wifi-join": case "wifi-connect": case "wifi-forget": case "wifi-saved": case "airplane": return has(c, "NETWORK_SETTINGS");
            case "bluetooth": return has(c, "BLUETOOTH_PRIVILEGED") || builtIn(c);
            case "bt-connect": case "bt-disconnect": case "bt-forget": case "bt-connected": return has(c, "BLUETOOTH_PRIVILEGED") && has(c, "MODIFY_PHONE_STATE");
            case "location": case "night-light": case "nfc": case "clock-auto": return has(c, "WRITE_SECURE_SETTINGS");
            case "data": return has(c, "MODIFY_PHONE_STATE");
            case "saver": return has(c, "DEVICE_POWER");
            case "night": return has(c, "MODIFY_DAY_NIGHT_MODE");
            case "nav": return has(c, "CHANGE_OVERLAY_PACKAGES");
            case "keyboard": return has(c, "WRITE_SECURE_SETTINGS");
            case "force-stop": return has(c, "FORCE_STOP_PACKAGES");
            case "notify": return has(c, "STATUS_BAR_SERVICE");
            case "listener": return has(c, "MANAGE_NOTIFICATION_LISTENERS");
            case "date": case "time": return has(c, "SET_TIME");
            case "zone": return has(c, "SET_TIME_ZONE");
        }
        return false;
    }
    private static String yes(boolean b) { return b ? "1" : "0"; }

    /** Why something failed, in a sentence. What a method found by name threw is inside another exception. */
    private static String why(Throwable t) {
        while (t instanceof InvocationTargetException && t.getCause() != null) t = t.getCause();
        String m = t.getMessage();
        if (t instanceof SecurityException) return "Android doesn't allow this Phoenix to change that." + (m == null ? "" : " (" + first(m) + ")");
        if (t instanceof NoSuchMethodException || t instanceof ClassNotFoundException) return "This version of Android does it another way, which Phoenix doesn't know yet.";
        return m == null || m.isEmpty() ? t.getClass().getSimpleName() : first(m);
    }

    private static String first(String message) {
        int line = message.indexOf('\n');
        String s = line < 0 ? message : message.substring(0, line);
        return s.length() > 160 ? s.substring(0, 160) + "…" : s;
    }

    private static Object call(Object target, String method) throws Exception {
        return target.getClass().getMethod(method).invoke(target);
    }

    private static Object notifications() throws Exception {
        return NotificationManager.class.getMethod("getService").invoke(null);
    }

    private static BluetoothAdapter bluetooth(Context c) {
        BluetoothManager m = (BluetoothManager) c.getSystemService(Context.BLUETOOTH_SERVICE);
        return m == null ? null : m.getAdapter();
    }

    private static WifiManager wifi(Context c) {
        return (WifiManager) c.getApplicationContext().getSystemService(Context.WIFI_SERVICE);
    }

    private static String unquoted(String ssid) {
        if (ssid == null) return "";
        return ssid.length() >= 2 && ssid.startsWith("\"") && ssid.endsWith("\"") ? ssid.substring(1, ssid.length() - 1) : ssid;
    }

    // ---------- questions ----------

    public static String get(Context c, String what, String arg) {
        try {
            switch (what) {
                // arg: a switch, or something set() changes. Whether this Phoenix may do it itself.
                case "can":
                    return yes(can(c, arg));
                case "airplane":
                    return yes(Settings.Global.getInt(c.getContentResolver(), Settings.Global.AIRPLANE_MODE_ON, 0) == 1);
                case "location": {
                    LocationManager lm = (LocationManager) c.getSystemService(Context.LOCATION_SERVICE);
                    return lm == null ? "" : yes(lm.isLocationEnabled());
                }
                case "data": {
                    TelephonyManager tm = (TelephonyManager) c.getSystemService(Context.TELEPHONY_SERVICE);
                    return tm == null ? "" : yes(tm.isDataEnabled());
                }
                // "" for a phone that makes no calls; otherwise whether a SIM is in and ready, and whose it is
                case "sim": {
                    TelephonyManager tm = (TelephonyManager) c.getSystemService(Context.TELEPHONY_SERVICE);
                    if (tm == null || !c.getPackageManager().hasSystemFeature(PackageManager.FEATURE_TELEPHONY)) return "";
                    switch (tm.getSimState()) {
                        case TelephonyManager.SIM_STATE_READY: {
                            String name = tm.getSimOperatorName();
                            return name == null || name.isEmpty() ? "ready" : name;
                        }
                        case TelephonyManager.SIM_STATE_ABSENT: return "no SIM";
                        case TelephonyManager.SIM_STATE_PIN_REQUIRED:
                        case TelephonyManager.SIM_STATE_PUK_REQUIRED: return "SIM locked";
                        default: return "SIM not ready";
                    }
                }
                case "saver": {
                    PowerManager pm = (PowerManager) c.getSystemService(Context.POWER_SERVICE);
                    return pm == null ? "" : yes(pm.isPowerSaveMode());
                }
                // Android's own pages: 2 dark, 1 light, 0 and 3 by the clock
                case "night": {
                    UiModeManager um = (UiModeManager) c.getSystemService(Context.UI_MODE_SERVICE);
                    return um == null ? "" : String.valueOf(um.getNightMode());
                }
                // "" where the screen can't do it
                case "night-light": {
                    Object can = Class.forName("android.hardware.display.ColorDisplayManager").getMethod("isNightDisplayAvailable", Context.class).invoke(null, c);
                    if (!Boolean.TRUE.equals(can)) return "";
                    return yes(Settings.Secure.getInt(c.getContentResolver(), "night_display_activated", 0) == 1);
                }
                case "nfc": {
                    NfcAdapter nfc = NfcAdapter.getDefaultAdapter(c);
                    return nfc == null ? "" : yes(nfc.isEnabled());
                }
                case "nav":
                    return Settings.Secure.getInt(c.getContentResolver(), "navigation_mode", 0) == 2 ? "gestures" : "buttons";
                // whether the keyboard in use is Phoenix's own (Keyboard.java)
                case "keyboard":
                    return yes(KEYBOARD.equals(Settings.Secure.getString(c.getContentResolver(), "default_input_method")));
                // arg: package, tab, uid
                case "notify": {
                    String[] p = arg.split("\t");
                    Object n = notifications();
                    Object allowed = n.getClass().getMethod("areNotificationsEnabledForPackage", String.class, int.class).invoke(n, p[0], Integer.parseInt(p[1]));
                    return yes(Boolean.TRUE.equals(allowed));
                }
                // the networks Android remembers: its number for each, tab, the name
                case "wifi-saved": {
                    StringBuilder lines = new StringBuilder();
                    if (!can(c, what)) return "";
                    List<WifiConfiguration> saved = wifi(c).getConfiguredNetworks();
                    if (saved != null) for (WifiConfiguration w : saved) lines.append(w.networkId).append('\t').append(unquoted(w.SSID)).append('\n');
                    return lines.toString();
                }
                // arg: a paired device's address
                case "bt-connected": {
                    BluetoothAdapter adapter = bluetooth(c);
                    if (adapter == null || !can(c, what)) return "";
                    return yes(Boolean.TRUE.equals(call(adapter.getRemoteDevice(arg), "isConnected")));
                }
                // arg: 1 ringtone, 2 notification, 4 alarm. The first line is the one in use now ("" for none); then name, tab, address
                case "ringtones": {
                    int type = Integer.parseInt(arg);
                    StringBuilder lines = new StringBuilder();
                    Uri now = RingtoneManager.getActualDefaultRingtoneUri(c, type);
                    lines.append(now == null ? "" : now.toString()).append('\n');
                    RingtoneManager rm = new RingtoneManager(c);
                    rm.setType(type);
                    Cursor cur = rm.getCursor();
                    while (cur != null && cur.moveToNext()) {
                        String title = cur.getString(RingtoneManager.TITLE_COLUMN_INDEX);
                        Uri uri = rm.getRingtoneUri(cur.getPosition());
                        if (title != null && uri != null) lines.append(title.replace('\t', ' ')).append('\t').append(uri).append('\n');
                    }
                    return lines.toString();
                }
                // arg as for "ringtones": the name of the one in use now
                case "ringtone-name": {
                    Uri now = RingtoneManager.getActualDefaultRingtoneUri(c, Integer.parseInt(arg));
                    if (now == null) return "none";
                    Ringtone r = RingtoneManager.getRingtone(c, now);
                    String title = r == null ? null : r.getTitle(c);
                    return title == null ? "" : title;
                }
                // every place with a time zone of its own: its name ("Europe/Lisbon"), tab, minutes ahead of UTC now
                case "zones": {
                    StringBuilder lines = new StringBuilder();
                    long now = System.currentTimeMillis();
                    for (String id : android.icu.util.TimeZone.getAvailableIDs(android.icu.util.TimeZone.SystemTimeZoneType.CANONICAL_LOCATION, null, null)) {
                        if (id.indexOf('/') < 0) continue;
                        lines.append(id).append('\t').append(TimeZone.getTimeZone(id).getOffset(now) / 60000).append('\n');
                    }
                    return lines.toString();
                }
                case "zone":
                    return TimeZone.getDefault().getID() + "\t" + TimeZone.getDefault().getOffset(System.currentTimeMillis()) / 60000;
            }
        } catch (Throwable t) {
            android.util.Log.w("Phoenix", "asking the phone about " + what + ": " + t);
        }
        return "";
    }

    // ---------- changes ----------

    public static String set(Context c, String what, String value) {
        try {
            if (!can(c, what)) return "Android keeps that for its own apps.";
            switch (what) {
                case "airplane": {
                    ConnectivityManager cm = (ConnectivityManager) c.getSystemService(Context.CONNECTIVITY_SERVICE);
                    ConnectivityManager.class.getMethod("setAirplaneMode", boolean.class).invoke(cm, on(value));
                    return "";
                }
                case "wifi":
                    return wifi(c).setWifiEnabled(on(value)) ? "" : "Android wouldn't switch Wi-Fi " + (on(value) ? "on." : "off.");
                // value: the network's name, tab, open | psk | sae, tab, the password
                case "wifi-join": {
                    String[] p = value.split("\t", 3);
                    WifiConfiguration w = new WifiConfiguration();
                    w.SSID = "\"" + p[0] + "\"";
                    if (p[1].equals("open")) w.setSecurityParams(WifiConfiguration.SECURITY_TYPE_OPEN);
                    else {
                        w.setSecurityParams(p[1].equals("sae") ? WifiConfiguration.SECURITY_TYPE_SAE : WifiConfiguration.SECURITY_TYPE_PSK);
                        w.preSharedKey = "\"" + p[2] + "\"";
                    }
                    WifiManager wifi = wifi(c);
                    int id = wifi.addNetwork(w);
                    if (id < 0) return "Android wouldn't save that network.";
                    return wifi.enableNetwork(id, true) ? "" : "The network is saved, but Android wouldn't join it now.";
                }
                // value: Android's number for a remembered network
                case "wifi-connect":
                    return wifi(c).enableNetwork(Integer.parseInt(value), true) ? "" : "Android wouldn't join it now.";
                case "wifi-forget":
                    return wifi(c).removeNetwork(Integer.parseInt(value)) ? "" : "Android wouldn't forget it.";
                case "bluetooth": {
                    BluetoothAdapter adapter = bluetooth(c);
                    if (adapter == null) return "This phone has no Bluetooth.";
                    boolean done = on(value) ? adapter.enable() : adapter.disable();
                    return done ? "" : "Android wouldn't switch Bluetooth " + (on(value) ? "on." : "off.");
                }
                // value: a paired device's address
                case "bt-connect":
                case "bt-disconnect": {
                    BluetoothAdapter adapter = bluetooth(c);
                    if (adapter == null) return "This phone has no Bluetooth.";
                    Object result = call(adapter.getRemoteDevice(value), what.equals("bt-connect") ? "connect" : "disconnect");
                    return result instanceof Integer && (Integer) result != 0 ? "Bluetooth wouldn't do that now (" + result + ")." : "";
                }
                case "bt-forget": {
                    BluetoothAdapter adapter = bluetooth(c);
                    if (adapter == null) return "This phone has no Bluetooth.";
                    return Boolean.TRUE.equals(call(adapter.getRemoteDevice(value), "removeBond")) ? "" : "Android wouldn't forget it.";
                }
                case "location": {
                    LocationManager lm = (LocationManager) c.getSystemService(Context.LOCATION_SERVICE);
                    LocationManager.class.getMethod("setLocationEnabledForUser", boolean.class, UserHandle.class).invoke(lm, on(value), Process.myUserHandle());
                    return "";
                }
                case "data": {
                    TelephonyManager tm = (TelephonyManager) c.getSystemService(Context.TELEPHONY_SERVICE);
                    tm.setDataEnabledForReason(TelephonyManager.DATA_ENABLED_REASON_USER, on(value));
                    return "";
                }
                case "saver": {
                    PowerManager pm = (PowerManager) c.getSystemService(Context.POWER_SERVICE);
                    Object done = PowerManager.class.getMethod("setPowerSaveModeEnabled", boolean.class).invoke(pm, on(value));
                    return Boolean.FALSE.equals(done) ? "Android wouldn't change battery saver now (it stays off while the phone charges on some phones)." : "";
                }
                // value: 2 dark, 1 light
                case "night": {
                    UiModeManager um = (UiModeManager) c.getSystemService(Context.UI_MODE_SERVICE);
                    um.setNightMode(Integer.parseInt(value));
                    return "";
                }
                case "night-light":
                    return Settings.Secure.putInt(c.getContentResolver(), "night_display_activated", on(value) ? 1 : 0) ? "" : "Android wouldn't change it.";
                case "nfc": {
                    NfcAdapter nfc = NfcAdapter.getDefaultAdapter(c);
                    if (nfc == null) return "This phone has no NFC.";
                    return Boolean.TRUE.equals(call(nfc, on(value) ? "enable" : "disable")) ? "" : "Android wouldn't switch NFC " + (on(value) ? "on." : "off.");
                }
                // value: gestures | buttons. Android keeps each kind of navigation as an overlay of its own, one in use at a time
                case "nav": {
                    Object overlays = c.getSystemService("overlay");
                    if (overlays == null) return "This Android has no way to change it.";
                    overlays.getClass().getMethod("setEnabledExclusiveInCategory", String.class, UserHandle.class)
                            .invoke(overlays, value.equals("gestures") ? GESTURES : BUTTONS, Process.myUserHandle());
                    return "";
                }
                // Phoenix's keyboard as the one in use, or the first other keyboard that is switched on. Android keeps
                // both the keyboards that are switched on (a list with colons between) and the one in use as settings.
                case "keyboard": {
                    android.content.ContentResolver r = c.getContentResolver();
                    String enabled = Settings.Secure.getString(r, "enabled_input_methods");
                    if (enabled == null) enabled = "";
                    if (on(value)) {
                        boolean listed = false;
                        for (String id : enabled.split(":")) if (id.split(";")[0].equals(KEYBOARD)) listed = true;
                        if (!listed) Settings.Secure.putString(r, "enabled_input_methods", enabled.isEmpty() ? KEYBOARD : enabled + ":" + KEYBOARD);
                        return Settings.Secure.putString(r, "default_input_method", KEYBOARD) ? "" : "Android wouldn't change the keyboard.";
                    }
                    for (String id : enabled.split(":")) {
                        String other = id.split(";")[0];
                        if (!other.isEmpty() && !other.equals(KEYBOARD))
                            return Settings.Secure.putString(r, "default_input_method", other) ? "" : "Android wouldn't change the keyboard.";
                    }
                    return "No other keyboard is switched on in Android's settings.";
                }
                // value: an app's package
                case "force-stop": {
                    Object am = c.getSystemService(Context.ACTIVITY_SERVICE);
                    am.getClass().getMethod("forceStopPackage", String.class).invoke(am, value);
                    return "";
                }
                // value: package, tab, uid, tab, 1 | 0
                case "notify": {
                    String[] p = value.split("\t");
                    Object n = notifications();
                    n.getClass().getMethod("setNotificationsEnabledForPackage", String.class, int.class, boolean.class).invoke(n, p[0], Integer.parseInt(p[1]), on(p[2]));
                    return "";
                }
                // the phone's notifications in Phoenix's pull-down: what Android's "notification access" page switches
                case "listener": {
                    NotificationManager nm = (NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE);
                    NotificationManager.class.getMethod("setNotificationListenerAccessGranted", ComponentName.class, boolean.class)
                            .invoke(nm, new ComponentName(c.getPackageName(), LISTENER), on(value));
                    return "";
                }
                // value: 1 ringtone, 2 notification, 4 alarm, tab, the sound's address ("" for none). It is played once, to hear it.
                case "ringtone": {
                    String[] p = value.split("\t", 2);
                    int type = Integer.parseInt(p[0]);
                    Uri uri = p.length < 2 || p[1].isEmpty() ? null : Uri.parse(p[1]);
                    RingtoneManager.setActualDefaultRingtoneUri(c, type, uri);
                    hush();
                    if (uri != null) play(c, uri);
                    return "";
                }
                case "ringtone-hush":
                    hush();
                    return "";
                // value: 2026-12-10 (the time of day stays as it is)
                case "date": {
                    String[] p = value.split("-");
                    Calendar when = Calendar.getInstance();
                    when.set(Integer.parseInt(p[0]), Integer.parseInt(p[1]) - 1, Integer.parseInt(p[2]));
                    return clock(c, when);
                }
                // value: 14:35 (the date stays as it is)
                case "time": {
                    String[] p = value.split(":");
                    Calendar when = Calendar.getInstance();
                    when.set(Calendar.HOUR_OF_DAY, Integer.parseInt(p[0]));
                    when.set(Calendar.MINUTE, Integer.parseInt(p[1]));
                    when.set(Calendar.SECOND, 0);
                    when.set(Calendar.MILLISECOND, 0);
                    return clock(c, when);
                }
                // value: Europe/Lisbon
                case "zone": {
                    ((AlarmManager) c.getSystemService(Context.ALARM_SERVICE)).setTimeZone(value);
                    return "";
                }
            }
            return "Phoenix doesn't know how to change that (" + what + ").";
        } catch (Throwable t) {
            android.util.Log.w("Phoenix", "changing the phone's " + what + ": " + t);
            return why(t);
        }
    }

    private static String clock(Context c, Calendar when) {
        ((AlarmManager) c.getSystemService(Context.ALARM_SERVICE)).setTime(when.getTimeInMillis());
        return "";
    }

    // ---------- hearing a ringtone as it is chosen ----------

    private static Ringtone playing;
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final Runnable hushLater = new Runnable() { public void run() { hush(); } };

    private static synchronized void play(Context c, Uri uri) {
        try {
            Ringtone r = RingtoneManager.getRingtone(c.getApplicationContext(), uri);
            if (r == null) return;
            r.play();
            playing = r;
            main.removeCallbacks(hushLater);
            main.postDelayed(hushLater, 6000);   // an alarm sound goes on for a long while
        } catch (Throwable t) { android.util.Log.w("Phoenix", "playing a ringtone: " + t); }
    }

    private static synchronized void hush() {
        main.removeCallbacks(hushLater);
        try { if (playing != null) playing.stop(); } catch (Throwable ignored) { }
        playing = null;
    }
}
