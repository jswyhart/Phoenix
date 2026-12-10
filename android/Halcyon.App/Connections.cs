using Android.Bluetooth;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;

namespace Halcyon.Droid;

/// <summary>
/// Wi-Fi and Bluetooth as pages of Phoenix (while it is the phone's home screen), in place of Android's settings pages:
/// the networks nearby and joining one; the paired devices, and pairing a new one. In a system image built around
/// Phoenix (Phone.Can) all of it is Phoenix's own: the switches, joining and forgetting a network, connecting and
/// forgetting a device. As an ordinary app Android keeps a few steps for itself, which show as small Android dialogs:
/// switching Wi-Fi on or off, saving a network, switching Bluetooth on, and confirming a pairing.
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
        var page = new Page(a, "wi-fi") { FollowsPhone = true };
        var wifi = (WifiManager)a.ApplicationContext!.GetSystemService(Context.WifiService)!;
        // a system Phoenix: the switch is its own to flip, and so are seeing the networks as Android's settings do,
        // joining one and forgetting one
        bool flips = Phone.Can(a, "wifi"), system = Phone.Can(a, "wifi-join");

        void Later(int ms) => HalcyonApp.Main.PostDelayed(() => { if (page.IsAttachedToWindow) page.Reload(); }, ms);

        page.Actions(("look again", () =>
        {
#pragma warning disable CA1422
            try { wifi.StartScan(); } catch { }
#pragma warning restore CA1422
            Later(3500);
        }));

        // Android says when it has looked around, and when a network is joined or left: the list follows by itself
        var heard = new Heard(_ => { if (page.IsAttachedToWindow) page.Reload(); });
        var filter = new IntentFilter(WifiManager.ScanResultsAvailableAction);
        filter.AddAction(WifiManager.NetworkStateChangedAction);
        filter.AddAction(WifiManager.WifiStateChangedAction);
        try { a.RegisterReceiver(heard, filter); } catch { }
        page.Closed = () => { try { a.UnregisterReceiver(heard); } catch { } };

        void Do(string what, string value, string done)
        {
            var why = Phone.Set(a, what, value);
            Ui.Toast(a, why != "" ? why : done);
            Later(600); Later(2500); Later(7000);
        }

        void Join(string ssid, string capabilities)
        {
            var secured = capabilities.Contains("WPA") || capabilities.Contains("SAE") || capabilities.Contains("WEP");
            // networks that sign in with a user name (offices, universities), and phones before Android 11: Android's page
            if (Build.VERSION.SdkInt < BuildVersionCodes.R || capabilities.Contains("EAP") || capabilities.Contains("WEP"))
            {
                Open(a, Android.Provider.Settings.ActionWifiSettings);
                return;
            }
            void Ask(string? password)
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
            void Save(string? password)
            {
                if (system)
                {
                    var kind = password == null ? "open" : capabilities.Contains("SAE") && !capabilities.Contains("PSK") ? "sae" : "psk";
                    var why = Phone.Set(a, "wifi-join", $"{ssid}\t{kind}\t{password}");
                    if (why == "")
                    {
                        Ui.Toast(a, $"Joining {ssid}… If it doesn't connect, the password may be wrong: tap it again to forget it, and start over.");
                        Later(2500); Later(7000);
                        return;
                    }
                    // Android wouldn't take it straight from Phoenix: its own question instead, as on any other phone
                    Halcyon.Services.AppLog.Warn("joining a Wi-Fi network from Phoenix itself failed: " + why);
                }
                Ask(password);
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
                Title = "wi-fi", Trail = state, Sub = flips ? "" : "Android keeps the switch for itself: tap to open it",
                Click = () =>
                {
                    if (!flips) { Open(a, Build.VERSION.SdkInt >= BuildVersionCodes.Q ? "android.settings.panel.action.WIFI" : Android.Provider.Settings.ActionWifiSettings); return; }
                    var why = Phone.Set(a, "wifi", state == "off" ? "1" : "0");
                    if (why != "") Ui.Toast(a, why);
                    Later(600); Later(2500);
                }
            });
            if (state == "off") { rows.Add(Row.Note("Wi-Fi is off.")); return rows; }

            // a system Phoenix may see the networks as Android's own settings do; any other must first be allowed to
            if (!system && !WifiPermissions.All(p => Has(a, p)))
                rows.Add(new Row
                {
                    Title = "show the networks nearby…",
                    Sub = "Android counts seeing Wi-Fi networks as knowing where the phone is, so it asks first. Phoenix doesn't keep or send it.",
                    Click = () => a.RequestPermissions(WifiPermissions, MainActivity.ReqConnections)
                });
            else
            {
                // the networks Android remembers (their passwords stay with Android): Android's number for each, by name
                var saved = new Dictionary<string, string>();
                if (system)
                    foreach (var line in Phone.Get(a, "wifi-saved").Split('\n'))
                        if (line.Split('\t') is { Length: 2 } p && p[1] != "") saved.TryAdd(p[1], p[0]);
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
                    var known = saved.TryGetValue(ssid, out var id);
                    rows.Add(new Row
                    {
                        Title = ssid, Trail = joined ? "connected" : Signal(n.Level), Sub = (open ? "open" : "secured") + (known ? "  ·  saved" : ""),
                        IsCurrent = () => joined,
                        Click = () =>
                        {
                            if (known && joined) Ui.Menu(a, ssid, ("forget this network", () => Do("wifi-forget", id!, $"{ssid} is forgotten.")));
                            else if (known) Ui.Menu(a, ssid, ("join", () => Do("wifi-connect", id!, $"Joining {ssid}…")), ("forget this network", () => Do("wifi-forget", id!, $"{ssid} is forgotten.")));
                            else if (!joined) Join(ssid, caps);
                        }
                    });
                }
                if (nets.Count == 0)
                {
                    var location = true;
                    try { if (!system && Build.VERSION.SdkInt >= BuildVersionCodes.P) location = ((Android.Locations.LocationManager)a.GetSystemService(Context.LocationService)!).IsLocationEnabled; } catch { }
                    rows.Add(Row.Note(location ? "No networks found yet. Tap “look again” in a moment."
                        : "Android only lists Wi-Fi networks while Location is switched on. Switch it on in Android's settings, then look again."));
                }
                var away = saved.Where(s => nets.All(n => n.Ssid != s.Key)).OrderBy(s => s.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (away.Count > 0)
                {
                    rows.Add(Row.Caption("SAVED, NOT IN REACH NOW"));
                    foreach (var (ssid, id) in away)
                        rows.Add(new Row { Title = ssid, Sub = "joined by itself when it is near", Click = () => Ui.Menu(a, ssid, ("forget this network", () => Do("wifi-forget", id, $"{ssid} is forgotten."))) });
                }
            }
            rows.Add(new Row
            {
                Title = "Android's Wi-Fi page…", Sub = system ? "networks that sign in with a user name, and the rest" : "saved networks, forgetting one, and the rest", Dim = true,
                Click = () => Open(a, Android.Provider.Settings.ActionWifiSettings)
            });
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
        var page = new Page(a, "bluetooth") { FollowsPhone = true };
        var adapter = ((BluetoothManager?)a.GetSystemService(Context.BluetoothService))?.Adapter;
        // a system Phoenix: the switch is its own to flip, and so are connecting to a device and forgetting one
        bool flips = Phone.Can(a, "bluetooth"), system = Phone.Can(a, "bt-connect");

        void Do(string what, string value)
        {
            var why = Phone.Set(a, what, value);
            if (why != "") Ui.Toast(a, why);
            foreach (var ms in new[] { 700, 2500, 6000 }) HalcyonApp.Main.PostDelayed(() => { if (page.IsAttachedToWindow) page.Reload(); }, ms);
        }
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
        filter.AddAction(BluetoothDevice.ActionAclConnected);
        filter.AddAction(BluetoothDevice.ActionAclDisconnected);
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
                Sub = flips ? "" : on ? "Android keeps the switch for itself: tap to open it" : "tap to switch it on (Android asks to confirm)",
                Click = () =>
                {
                    if (flips)
                    {
                        // Android asks once whether Phoenix may use Bluetooth at all, as it asks any app
                        if (!allowed) a.RequestPermissions(BluetoothPermissions, MainActivity.ReqConnections);
                        else Do("bluetooth", on ? "0" : "1");
                        return;
                    }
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
                var address = d.Address ?? "";
                var connected = system && address != "" ? Phone.Get(a, "bt-connected", address) == "1" : name == playing;
                rows.Add(new Row
                {
                    Title = name, Trail = connected ? "connected" : "", IsCurrent = () => connected,
                    Click = () =>
                    {
                        if (!system || address == "") { Ui.Menu(a, name, ("Android's page for it (connect, rename, forget)…", () => Open(a, Android.Provider.Settings.ActionBluetoothSettings))); return; }
                        Ui.Menu(a, name,
                            (connected ? "disconnect" : "connect", () => Do(connected ? "bt-disconnect" : "bt-connect", address)),
                            ("forget it", () => Ui.Confirm(a, $"Forget {name}?\n\nIt has to be paired again before it can be used with this phone.", "Forget", () => Do("bt-forget", address))),
                            ("Android's page for it (rename, what it is used for)…", () => Open(a, Android.Provider.Settings.ActionBluetoothSettings)));
                    }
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
