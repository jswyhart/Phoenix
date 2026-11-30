using Android.Bluetooth;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;

namespace Halcyon.Droid;

/// <summary>
/// Wi-Fi and Bluetooth as pages of Phoenix (while it is the phone's home screen), in place of Android's settings pages:
/// the networks nearby and joining one; the paired devices, and pairing a new one. Android keeps a few steps for
/// itself, which show as small Android dialogs: switching Wi-Fi on or off, saving a network, switching Bluetooth on,
/// and confirming a pairing.
/// </summary>
public static class Connections
{
    static bool Has(Context c, string permission) => c.CheckSelfPermission(permission) == Permission.Granted;

    static void Open(Context c, string action)
    {
        try { c.StartActivity(new Intent(action).AddFlags(ActivityFlags.NewTask)); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    // ---------- Wi-Fi ----------

    static string[] WifiPermissions => Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu
        ? new[] { Android.Manifest.Permission.AccessFineLocation, "android.permission.NEARBY_WIFI_DEVICES" }
        : new[] { Android.Manifest.Permission.AccessFineLocation };

    static string Signal(int level) => level >= -60 ? "strong" : level >= -72 ? "good" : level >= -82 ? "fair" : "weak";

    public static Page WifiPage(MainActivity a)
    {
        var page = new Page(a, "wi-fi");
        var wifi = (WifiManager)a.ApplicationContext!.GetSystemService(Context.WifiService)!;
        page.Actions(("look again", () =>
        {
#pragma warning disable CA1422
            try { wifi.StartScan(); } catch { }
#pragma warning restore CA1422
            HalcyonApp.Main.PostDelayed(page.Reload, 3500);
        }));

        void Join(string ssid, string capabilities)
        {
            var secured = capabilities.Contains("WPA") || capabilities.Contains("SAE") || capabilities.Contains("WEP");
            // networks that sign in with a user name (offices, universities), and phones before Android 11: Android's page
            if (Build.VERSION.SdkInt < BuildVersionCodes.R || capabilities.Contains("EAP") || capabilities.Contains("WEP"))
            {
                Open(a, Android.Provider.Settings.ActionWifiSettings);
                return;
            }
            void Save(string? password)
            {
                try
                {
#pragma warning disable CA1416
                    var b = new WifiNetworkSuggestion.Builder().SetSsid(ssid);
                    if (password != null)
                    {
                        if (capabilities.Contains("SAE") && !capabilities.Contains("PSK")) b.SetWpa3Passphrase(password);
                        else b.SetWpa2Passphrase(password);
                    }
                    var list = new List<IParcelable> { b.Build() };
                    var ask = new Intent(Android.Provider.Settings.ActionWifiAddNetworks);
                    ask.PutParcelableArrayListExtra(Android.Provider.Settings.ExtraWifiNetworkList, list);
                    a.StartActivityForResult(ask, MainActivity.ReqConnections);   // Android asks to save it, then joins by itself
#pragma warning restore CA1416
                }
                catch (Exception ex) { Ui.Alert(a, "Couldn't join " + ssid + ".\n\n" + ex.Message); }
            }
            if (!secured) { Save(null); return; }
            Ui.Ask(a, ssid, "password", "", pw => { if (pw.Length >= 8) Save(pw); else Ui.Toast(a, "A Wi-Fi password has at least 8 characters."); }, true);
        }

        return page.List(() =>
        {
            var rows = new List<Row>();
            var state = HomeScreen.WifiState(a);
            rows.Add(new Row
            {
                Title = "wi-fi", Trail = state, Sub = "Android keeps the switch for itself: tap to open it",
                Click = () => Open(a, Build.VERSION.SdkInt >= BuildVersionCodes.Q ? "android.settings.panel.action.WIFI" : Android.Provider.Settings.ActionWifiSettings)
            });
            if (state == "off") { rows.Add(Row.Note("Wi-Fi is off.")); return rows; }

            if (!WifiPermissions.All(p => Has(a, p)))
                rows.Add(new Row
                {
                    Title = "show the networks nearby…",
                    Sub = "Android counts seeing Wi-Fi networks as knowing where the phone is, so it asks first. Phoenix doesn't keep or send it.",
                    Click = () => a.RequestPermissions(WifiPermissions, MainActivity.ReqConnections)
                });
            else
            {
                var current = "";
#pragma warning disable CA1422
                try { current = (wifi.ConnectionInfo?.SSID ?? "").Trim('"'); } catch { }
                var found = new List<ScanResult>();
                try { found = wifi.ScanResults?.Where(r => !string.IsNullOrEmpty(r.Ssid)).ToList() ?? found; } catch { }
#pragma warning restore CA1422
                var nets = found.GroupBy(r => r.Ssid!).Select(g => g.OrderByDescending(r => r.Level).First())
                    .OrderByDescending(r => r.Ssid == current).ThenByDescending(r => r.Level).ToList();
                rows.Add(Row.Caption("NETWORKS"));
                foreach (var n in nets)
                {
                    var ssid = n.Ssid!;
                    var caps = n.Capabilities ?? "";
                    var open = !(caps.Contains("WPA") || caps.Contains("SAE") || caps.Contains("WEP") || caps.Contains("EAP"));
                    var joined = ssid == current && state == "connected";
                    rows.Add(new Row
                    {
                        Title = ssid, Trail = joined ? "connected" : Signal(n.Level), Sub = open ? "open" : "secured",
                        IsCurrent = () => joined,
                        Click = () => { if (!joined) Join(ssid, caps); }
                    });
                }
                if (nets.Count == 0)
                {
                    var location = true;
                    try { if (Build.VERSION.SdkInt >= BuildVersionCodes.P) location = ((Android.Locations.LocationManager)a.GetSystemService(Context.LocationService)!).IsLocationEnabled; } catch { }
                    rows.Add(Row.Note(location ? "No networks found yet. Tap “look again” in a moment."
                        : "Android only lists Wi-Fi networks while Location is switched on. Switch it on in Android's settings, then look again."));
                }
            }
            rows.Add(new Row { Title = "Android's Wi-Fi page…", Sub = "saved networks, forgetting one, and the rest", Dim = true, Click = () => Open(a, Android.Provider.Settings.ActionWifiSettings) });
            return rows;
        });
    }

    // ---------- Bluetooth ----------

    static string[] BluetoothPermissions => Build.VERSION.SdkInt >= BuildVersionCodes.S
        ? new[] { "android.permission.BLUETOOTH_CONNECT", "android.permission.BLUETOOTH_SCAN" }
        : new[] { Android.Manifest.Permission.AccessFineLocation };

    class Heard(Action<Intent> act) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) { if (intent != null) act(intent); }
    }

    public static Page BluetoothPage(MainActivity a)
    {
        var page = new Page(a, "bluetooth");
        var adapter = ((BluetoothManager?)a.GetSystemService(Context.BluetoothService))?.Adapter;
        var nearby = new List<BluetoothDevice>();
        var looking = false;

        string Name(BluetoothDevice d) { try { return d.Name is { Length: > 0 } n ? n : d.Address ?? "device"; } catch { return d.Address ?? "device"; } }

        // devices that answer while Phoenix is looking, and pairings as they finish
        var heard = new Heard(i =>
        {
            if (i.Action == BluetoothDevice.ActionFound)
            {
#pragma warning disable CA1422
                if (i.GetParcelableExtra(BluetoothDevice.ExtraDevice) is BluetoothDevice d && nearby.All(x => x.Address != d.Address))
#pragma warning restore CA1422
                {
                    try { if (string.IsNullOrEmpty(d.Name) || d.BondState == Bond.Bonded) return; } catch { return; }
                    nearby.Add(d);
                }
            }
            else if (i.Action == BluetoothAdapter.ActionDiscoveryFinished) looking = false;
            page.Reload();
        });
        var filter = new IntentFilter(BluetoothDevice.ActionFound);
        filter.AddAction(BluetoothAdapter.ActionDiscoveryFinished);
        filter.AddAction(BluetoothDevice.ActionBondStateChanged);
        filter.AddAction(BluetoothAdapter.ActionStateChanged);
        a.RegisterReceiver(heard, filter);
        page.Closed = () =>
        {
            try { a.UnregisterReceiver(heard); } catch { }
            try { if (BluetoothPermissions.All(p => Has(a, p))) adapter?.CancelDiscovery(); } catch { }
        };

        page.Actions(("look for devices", () =>
        {
            if (adapter == null) return;
            if (!BluetoothPermissions.All(p => Has(a, p))) { a.RequestPermissions(BluetoothPermissions, MainActivity.ReqConnections); return; }
            try
            {
                if (!adapter.IsEnabled) { Ui.Toast(a, "Bluetooth is off."); return; }
                nearby.Clear();
                adapter.CancelDiscovery();
                looking = adapter.StartDiscovery();
            }
            catch (Exception ex) { Ui.Toast(a, ex.Message); }
            page.Reload();
        }));

        return page.List(() =>
        {
            var rows = new List<Row>();
            if (adapter == null) { rows.Add(Row.Note("This phone has no Bluetooth.")); return rows; }
            var allowed = BluetoothPermissions.All(p => Has(a, p));
            var on = false;
            try { on = adapter.IsEnabled; } catch { }
            rows.Add(new Row
            {
                Title = "bluetooth", Trail = on ? "on" : "off",
                Sub = on ? "Android keeps the switch for itself: tap to open it" : "tap to switch it on (Android asks to confirm)",
                Click = () =>
                {
                    if (on) { Open(a, Android.Provider.Settings.ActionBluetoothSettings); return; }
                    if (!allowed) { a.RequestPermissions(BluetoothPermissions, MainActivity.ReqConnections); return; }
                    try { a.StartActivityForResult(new Intent(BluetoothAdapter.ActionRequestEnable), MainActivity.ReqConnections); }
                    catch { Open(a, Android.Provider.Settings.ActionBluetoothSettings); }
                }
            });
            if (!on) return rows;
            if (!allowed)
            {
                rows.Add(new Row
                {
                    Title = "show paired and nearby devices…", Sub = "Android asks first",
                    Click = () => a.RequestPermissions(BluetoothPermissions, MainActivity.ReqConnections)
                });
                return rows;
            }

            var playing = HomeScreen.BluetoothState(a);   // the name of the speaker or headphones music goes to now, if any
            var paired = new List<BluetoothDevice>();
            try { paired = adapter.BondedDevices?.ToList() ?? paired; } catch { }
            rows.Add(Row.Caption("PAIRED"));
            foreach (var d in paired.OrderBy(Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var name = Name(d);
                var connected = name == playing;
                rows.Add(new Row
                {
                    Title = name, Trail = connected ? "connected" : "", IsCurrent = () => connected,
                    Click = () => Ui.Menu(a, name, ("Android's page for it (connect, rename, forget)…", () => Open(a, Android.Provider.Settings.ActionBluetoothSettings)))
                });
            }
            if (paired.Count == 0) rows.Add(Row.Note("Nothing is paired yet. Put the speaker or headphones in pairing mode, then tap “look for devices”."));
            else rows.Add(Row.Note("Paired speakers and headphones connect by themselves when they are switched on."));

            if (looking || nearby.Count > 0)
            {
                rows.Add(Row.Caption(looking ? "NEARBY  ·  LOOKING…" : "NEARBY"));
                foreach (var d in nearby)
                {
                    var device = d;
                    var pairing = false;
                    try { pairing = d.BondState == Bond.Bonding; } catch { }
                    rows.Add(new Row
                    {
                        Title = Name(d), Trail = pairing ? "pairing…" : "", Sub = "tap to pair",
                        Click = () =>
                        {
                            try { adapter.CancelDiscovery(); if (!device.CreateBond()) Ui.Toast(a, "Couldn't start pairing."); }
                            catch (Exception ex) { Ui.Toast(a, ex.Message); }
                            page.Reload();
                        }
                    });
                }
                if (nearby.Count == 0) rows.Add(Row.Note("Looking for devices in pairing mode…"));
            }
            return rows;
        });
    }
}
