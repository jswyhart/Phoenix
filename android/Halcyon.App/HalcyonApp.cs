using Android.OS;
using Android.Runtime;
using Android.Security.Keystore;
using Halcyon.Core;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Halcyon.Droid;

[Application(Label = "Phoenix", UsesCleartextTraffic = true, AllowBackup = false)]
public class HalcyonApp : Application
{
    public static ExoEngine Engine = null!;
    public static readonly Handler Main = new(Looper.MainLooper!);

    public HalcyonApp(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    /// <summary>This Phoenix's version, as the phone's settings show it.</summary>
    public static string AppVersion { get; private set; } = "1.0.0";

    /// <summary>
    /// Picks the ONNX Runtime for this phone (the app carries two, see Qualcomm.targets). On a Snapdragon the AI model
    /// runs on Qualcomm's NPU, through the QNN libraries packed with the app; the NPU's own half of them is fetched
    /// from the app's library folder, which it is pointed to here.
    /// </summary>
    void UseOnnxRuntime()
    {
        try
        {
            var maker = (OperatingSystem.IsAndroidVersionAtLeast(31) ? Build.SocManufacturer : null) ?? "";
            var qualcomm = maker.Equals("QTI", StringComparison.OrdinalIgnoreCase) || maker.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase)
                || (Build.Hardware ?? "").Equals("qcom", StringComparison.OrdinalIgnoreCase);
            var dir = ApplicationInfo?.NativeLibraryDir;
            if (dir == null) return;
            if (qualcomm) Android.Systems.Os.Setenv("ADSP_LIBRARY_PATH", dir + ";/system/lib/rfsa/adsp;/system/vendor/lib/rfsa/adsp;/dsp", true);
            Halcyon.Services.AutoEqAi.UseOnnxRuntime(dir, qualcomm);
            if (Halcyon.Services.AutoEqAi.Qualcomm) UnpackNpuModel();
            if (Halcyon.Services.AutoEqAi.Qualcomm) Halcyon.Services.AppLog.Info("The Qualcomm NPU is used for the AI model");
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Error("Couldn't set up the Qualcomm NPU", ex); }
    }

    /// <summary>
    /// The quantized YAMNet packed with the app (Assets/yamnet-npu.onnx), for the Snapdragons whose NPU doesn't do
    /// floating point: put where the model code looks for it, again after each update of the app.
    /// </summary>
    void UnpackNpuModel()
    {
        try
        {
            var target = Halcyon.Services.AutoEqAi.NpuModelFile;
            var updated = DateTimeOffset.FromUnixTimeMilliseconds(PackageManager!.GetPackageInfo(PackageName!, 0)!.LastUpdateTime).UtcDateTime;
            if (System.IO.File.Exists(target) && System.IO.File.GetLastWriteTimeUtc(target) >= updated) return;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            using (var from = Assets!.Open("yamnet-npu.onnx"))
            using (var to = System.IO.File.Create(target + ".part")) from.CopyTo(to);
            System.IO.File.Move(target + ".part", target, true);
        }
        catch (Exception ex) { Halcyon.Services.AppLog.Error("Couldn't unpack the NPU's model", ex); }
    }

    // ---------- starting safely ----------
    // As a phone's home screen, a Phoenix that can't start leaves the phone without one. So nothing that goes wrong
    // while starting may stop it: each step is tried by itself, a library that won't open is set aside for a new one,
    // and when Phoenix has stopped while starting several times in a row it starts in safe mode instead: a plain page
    // with the phone's apps and a way back in (SafeActivity).

    /// <summary>Phoenix started without its collection or player: only SafeActivity is shown.</summary>
    public static bool SafeMode { get; private set; }
    /// <summary>What went wrong while starting, in words (shown in safe mode, or once on the first page).</summary>
    public static string Trouble { get; private set; } = "";
    /// <summary>Starts in a row that stopped before settling; from this many on, safe mode.</summary>
    const int LoopAfter = 3;

    Android.Content.ISharedPreferences Health => GetSharedPreferences("health", Android.Content.FileCreationMode.Private)!;

    /// <summary>Phoenix has run long enough to count as started: the next start is an ordinary one again.</summary>
    public static void Settled()
    {
        try { ((HalcyonApp)Android.App.Application.Context).Health.Edit()!.PutInt("starts", 0)!.Apply(); } catch { }
    }

    /// <summary>What went wrong has been shown.</summary>
    public static void TroubleShown() => Trouble = "";

    /// <summary>Safe mode from here on (something a page needs failed while it was being put together).</summary>
    public static void EnterSafeMode(string why, Exception? ex = null)
    {
        SafeMode = true;
        Trouble = why + (ex == null ? "" : "\n\n" + ex.Message);
        try { Halcyon.Services.AppLog.Error(why, ex); } catch { }
    }

    /// <summary>One step of starting: if it fails, that is written down and the rest carries on.</summary>
    static void Step(string what, Action act)
    {
        try { act(); }
        catch (Exception ex)
        {
            try { Halcyon.Services.AppLog.Error("starting: " + what + " failed", ex); } catch { }
            try { Android.Util.Log.Error("Phoenix", $"starting: {what} failed: {ex}"); } catch { }
        }
    }

    /// <summary>The collection and settings, opened. A library file that can't be opened is kept under another name and a new one started.</summary>
    bool OpenCollection()
    {
        var dir = FilesDir!.AbsolutePath;
        try { App.Init(dir, Engine, DefaultSettings); return true; }
        catch (Exception first)
        {
            Step("writing down what happened", () => Halcyon.Services.AppLog.Error("the collection couldn't be opened", first));
            try { Android.Util.Log.Error("Phoenix", "the collection couldn't be opened: " + first); } catch { }
            try
            {
                var db = System.IO.Path.Combine(dir, "library.db");
                var aside = System.IO.Path.Combine(dir, $"library.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.db");
                if (System.IO.File.Exists(db)) System.IO.File.Move(db, aside, true);
                foreach (var extra in new[] { "-wal", "-shm", "-journal" }) { try { System.IO.File.Delete(db + extra); } catch { } }
                App.Init(dir, Engine, DefaultSettings);
                Trouble = "Phoenix couldn't open its collection, so it has started a new one. Your music files are untouched; the old collection " +
                          "(its likes, playlists and play counts) is kept as " + System.IO.Path.GetFileName(aside) + ".\n\n" + first.Message;
                return true;
            }
            catch (Exception second)
            {
                EnterSafeMode("Phoenix couldn't open or start its collection.", second);
                return false;
            }
        }
    }

    /// <summary>
    /// The phone has been switched on but not unlocked yet, so Phoenix's files can't be read: nothing was started, and
    /// only BootActivity is shown. Phoenix starts afresh when the phone is unlocked.
    /// </summary>
    public static bool Locked { get; private set; }

    class Unlocked(Action then) : Android.Content.BroadcastReceiver
    {
        public override void OnReceive(Android.Content.Context? context, Android.Content.Intent? intent) => then();
    }

    /// <summary>Unlocked: this Phoenix, which started without its files, ends, and Android starts it again as an ordinary one.</summary>
    void WaitForUnlock()
    {
        try
        {
            var filter = new Android.Content.IntentFilter(Android.Content.Intent.ActionUserUnlocked);
            var heard = new Unlocked(() => Process.KillProcess(Process.MyPid()));
            if (OperatingSystem.IsAndroidVersionAtLeast(33)) RegisterReceiver(heard, filter, Android.Content.ReceiverFlags.NotExported);
            else RegisterReceiver(heard, filter);
        }
        catch (Exception ex) { try { Android.Util.Log.Error("Phoenix", "waiting for the phone to be unlocked failed: " + ex); } catch { } }
    }

    public override void OnCreate()
    {
        base.OnCreate();
        if (BootActivity.Locked(this)) { Locked = true; WaitForUnlock(); return; }
        // how many starts in a row haven't settled (see Settled, called ten seconds into a start that is still running)
        var starts = 1;
        try { starts = Health.GetInt("starts", 0) + 1; Health.Edit()!.PutInt("starts", starts)!.Commit(); } catch { }
        Main.PostDelayed(Settled, 10000);

        Step("the keys", () => App.Secrets = new KeystoreSecrets());
        try { AppVersion = PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? AppVersion; } catch { }
        App.DeviceName = $"{Build.Manufacturer} {Build.Model}";
        App.Ui = RunOnMain;
        App.ArtInvalidate = Art.Invalidate;
        // Music copied from the PC lives in the shared Music folder, so other players and file managers see it too.
        Step("the music folder", () => App.SyncDir = System.IO.Path.Combine(Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryMusic!)!.AbsolutePath, "Halcyon"));
        Step("the log", () => Halcyon.Services.AppLog.Start(FilesDir!.AbsolutePath, "Phoenix for Android", $"{AppVersion} · {Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release}"));
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => { try { Halcyon.Services.AppLog.Error("Phoenix stopped with an error", e.Exception); } catch { } };
        if (starts > LoopAfter)
        {
            EnterSafeMode($"Phoenix stopped while starting, {starts - 1} times in a row, so it has started in safe mode.");
            return;
        }
        try { Engine = new ExoEngine(this); }
        catch (Exception ex) { EnterSafeMode("Phoenix couldn't start its player.", ex); return; }
        // what this device is, for the computer it syncs with: its model, and a tablet (short side 600 dp or more) or a phone
        Step("what this device is", () =>
        {
            var dm = Resources!.DisplayMetrics!;
            App.DeviceKind = Math.Min(dm.WidthPixels, dm.HeightPixels) / dm.Density >= 600 ? "tablet" : "phone";
            App.DeviceName = SyncScreen.PhoneName;
        });
        if (!OpenCollection()) return;
        Step("the AI model's library", UseOnnxRuntime);
        // a theme never chosen by hand is dark (it used to start out light, and later to follow the phone, which is
        // still there to be chosen: settings → display → theme)
        Step("the theme", () => { if (!App.Settings.ThemePicked && App.Settings.Theme != "dark") { App.Settings.Theme = "dark"; App.Settings.Save(); } });
        Step("downloads", () => DownloadScreens.Start(this));   // music being downloaded from a server carries on, when the phone is on Wi-Fi
        Step("picking up where you left off", () =>
        {
            App.Resume();   // the queue, paused where it was
            DropDeletedSongs();   // less what has been deleted since
        });
        // and kept up to date as it goes, since Android may end Phoenix without warning (a new version installed, memory short)
        App.Player.CurrentChanged += KeepQueue;
        App.Lib.Changed += () => Main.Post(DropDeletedSongs);
        App.Player.StateChanged += () => { if (!App.Player.IsPlaying) KeepQueue(); };
        Step("the equalizer", () => Engine.ApplyEqualizer());
        // the auto equalizer: songs are measured with the phone's own decoders, the first time they play if not before
        Step("the auto equalizer", () =>
        {
            Halcyon.Services.AutoEq.Decode = AudioDecode.Mono;
            App.Player.CurrentChanged += () => Halcyon.Services.AutoEq.EnsureMeasured(App.Settings, App.Player.Current?.Track);
            Halcyon.Services.AutoEq.Measured += t => Main.Post(() => { if (App.Player.Current?.Track == t) Engine.ApplyEqualizer(); });
        });
        Step("the look", () => Th.Apply(App.Settings.Theme, this));
        Step("the media controls", () => PlaybackService.Watch(this));
        Step("the phone's apps", () => HomeScreen.Warm(this));
    }

    /// <summary>
    /// Songs whose files have been deleted leave a paused queue, so the bar at the bottom doesn't go on showing a song
    /// that can't be played. (While music plays the queue is left alone; a missing song is skipped when its turn comes.)
    /// </summary>
    static void DropDeletedSongs()
    {
        var player = App.Player;
        if (player.IsPlaying || player.Queue.Count == 0) return;
        static bool Gone(PlayItem i) { try { return i.Track is { IsLocal: true, Location.Length: > 0 } t && !t.Location.StartsWith("content:") && !System.IO.File.Exists(t.Location); } catch { return false; } }
        var changed = false;
        for (var i = player.Queue.Count - 1; i >= 0; i--)
            if (Gone(player.Queue[i]) && (player.Queue[i] != player.Current || player.Queue.Count == 1)) { player.RemoveAt(i); changed = true; }
        // the song it was paused on went last of all: with nothing else left, it goes too
        if (player.Queue.Count == 1 && Gone(player.Queue[0])) { player.RemoveAt(0); changed = true; }
        if (!changed) return;
        if (player.Queue.Count == 0) App.Settings.ResumeTracks = new(); else App.RememberQueue();
        try { App.Settings.Save(); } catch { }
    }

    static int _tidying;

    /// <summary>
    /// A window of Phoenix has closed (the theme or size was changed, the page of open apps was put away for good). Its
    /// views are Android's objects, each held by .NET until .NET next tidies its own memory, and it does that only
    /// when its own memory fills, which a home screen left running for days seldom does: every closed window stayed
    /// in memory, pictures and all. So both are asked to tidy up, a moment after the window has gone, off the main thread.
    /// </summary>
    public static void TidyUpSoon()
    {
        if (Interlocked.Exchange(ref _tidying, 1) == 1) return;
        Main.PostDelayed(() => Task.Run(() =>
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Java.Lang.Runtime.GetRuntime()?.Gc();
            }
            catch { }
            finally { Interlocked.Exchange(ref _tidying, 0); }
        }), 2500);
    }

    static long _keptAt;
    static void KeepQueue()
    {
        if (App.Player.Current == null || App.Player.IsCued || System.Environment.TickCount64 - _keptAt < 1500) return;
        _keptAt = System.Environment.TickCount64;
        App.RememberQueue();
        try { App.Settings.Save(); } catch { }
    }

    static Settings DefaultSettings()
    {
        static string Dir(string type) => Android.OS.Environment.GetExternalStoragePublicDirectory(type)!.AbsolutePath;
        var s = new Settings { Theme = "dark" };   // dark, until chosen otherwise
        s.MusicFolders.Add(Dir(Android.OS.Environment.DirectoryMusic!));
        s.VideoFolders.Add(Dir(Android.OS.Environment.DirectoryMovies!));
        s.PictureFolders.Add(Dir(Android.OS.Environment.DirectoryPictures!));
        s.PictureFolders.Add(Dir(Android.OS.Environment.DirectoryDcim!));
        return s;
    }

    /// <summary>Runs on the main thread and waits, like Dispatcher.Invoke on Windows.</summary>
    static void RunOnMain(Action a)
    {
        if (Looper.MyLooper() == Looper.MainLooper) { a(); return; }
        using var done = new ManualResetEventSlim();
        Main.Post(() => { try { a(); } finally { done.Set(); } });
        done.Wait();
    }
}

/// <summary>Encrypts tokens with an AES-256-GCM key that never leaves the Android Keystore.</summary>
public class KeystoreSecrets : ISecretProtector
{
    const string Alias = "halcyon.secrets.v1", Store = "AndroidKeyStore";

    static IKey Key()
    {
        var ks = KeyStore.GetInstance(Store)!;
        ks.Load(null);
        if (!ks.ContainsAlias(Alias))
        {
            var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
            gen.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)!
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
                .SetKeySize(256)!
                .Build());
            gen.GenerateKey();
        }
        return ks.GetKey(Alias, null)!;
    }

    public string Protect(string plain)
    {
        var c = Cipher.GetInstance("AES/GCM/NoPadding")!;
        c.Init(CipherMode.EncryptMode, Key());
        var iv = c.GetIV()!;
        var ct = c.DoFinal(System.Text.Encoding.UTF8.GetBytes(plain))!;
        var all = new byte[1 + iv.Length + ct.Length];
        all[0] = (byte)iv.Length;
        iv.CopyTo(all, 1);
        ct.CopyTo(all, 1 + iv.Length);
        return Convert.ToBase64String(all);
    }

    public string Unprotect(string stored)
    {
        var all = Convert.FromBase64String(stored);
        int ivLen = all[0];
        var c = Cipher.GetInstance("AES/GCM/NoPadding")!;
        c.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, all, 1, ivLen));
        return System.Text.Encoding.UTF8.GetString(c.DoFinal(all, 1 + ivLen, all.Length - 1 - ivLen)!);
    }
}
