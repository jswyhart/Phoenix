using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Media;
using Android.OS;
using Android.Views;

namespace Halcyon.Droid;

/// <summary>
/// The quick switches of Phoenix's pull-down (while it is the phone's home screen): the flashlight, turning with the
/// phone, do not disturb, vibrate. These are the ones Android lets any app flip. Airplane mode and location belong
/// to the system's own apps: a system image's Phoenix has those too, through Phone.cs.
/// </summary>
public static class Quick
{
    // ---------- flashlight ----------

    static string? _torchId;
    static bool _torchLooked;
    static TorchWatch? _watch;
    static Action? _torchChanged;   // everyone who is told when the light goes on or off (each pull-down on screen)
    public static bool TorchOn { get; private set; }

    class TorchWatch : CameraManager.TorchCallback
    {
        public override void OnTorchModeChanged(string cameraId, bool enabled)
        {
            if (cameraId != _torchId) return;
            TorchOn = enabled;
            _torchChanged?.Invoke();
        }
    }

    static string? TorchId(Context c)
    {
        if (_torchLooked) return _torchId;
        _torchLooked = true;
        try
        {
            var cm = (CameraManager)c.GetSystemService(Context.CameraService)!;
            foreach (var id in cm.GetCameraIdList())
            {
                var ch = cm.GetCameraCharacteristics(id);
                var flash = ch.Get(CameraCharacteristics.FlashInfoAvailable) as Java.Lang.Boolean;
                var facing = ch.Get(CameraCharacteristics.LensFacing) as Java.Lang.Integer;
                if (flash?.BooleanValue() == true && facing?.IntValue() == (int)LensFacing.Back) { _torchId = id; break; }
            }
        }
        catch { }
        return _torchId;
    }

    public static bool HasTorch(Context c) => TorchId(c) != null;

    /// <summary>
    /// Keeps <see cref="TorchOn"/> true to the light itself, whoever switched it (Android's own pull-down too), and
    /// tells <paramref name="changed"/> when it changes, until <see cref="UnwatchTorch"/>. Android is asked once, for
    /// as long as Phoenix runs; who is told comes and goes with the windows of Phoenix. (It used to tell only the
    /// first pull-down ever made, for good: a later one wasn't told, and the first was never let go of.)
    /// </summary>
    public static void WatchTorch(Context c, Action changed)
    {
        if (TorchId(c) == null) return;
        _torchChanged -= changed;
        _torchChanged += changed;
        if (_watch != null) return;
        try
        {
            _watch = new TorchWatch();
            ((CameraManager)c.ApplicationContext!.GetSystemService(Context.CameraService)!).RegisterTorchCallback(_watch, HalcyonApp.Main);
        }
        catch { _watch = null; }
    }

    public static void UnwatchTorch(Action changed) => _torchChanged -= changed;

    public static void SetTorch(Context c, bool on)
    {
        try
        {
            if (TorchId(c) is { } id) ((CameraManager)c.GetSystemService(Context.CameraService)!).SetTorchMode(id, on);
            TorchOn = on;
        }
        catch (Exception ex) { Ui.Toast(c, "The flashlight can't be used now: " + ex.Message); }
    }

    // ---------- turning with the phone ----------

    public static bool Rotates(Context c)
    {
        try { return Android.Provider.Settings.System.GetInt(c.ContentResolver, Android.Provider.Settings.System.AccelerometerRotation, 0) == 1; }
        catch { return false; }
    }

    public static void ToggleRotate(Context c)
    {
        if (!Android.Provider.Settings.System.CanWrite(c))
        {
            // the same permission as the brightness slider: Android asks once, on a page of its own
            try { c.StartActivity(new Intent(Android.Provider.Settings.ActionManageWriteSettings, Android.Net.Uri.Parse("package:" + c.PackageName)).AddFlags(ActivityFlags.NewTask)); } catch { }
            return;
        }
        try { Android.Provider.Settings.System.PutInt(c.ContentResolver, Android.Provider.Settings.System.AccelerometerRotation, Rotates(c) ? 0 : 1); }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    // ---------- do not disturb ----------

    public static bool Quiet(Context c)
    {
        try { return ((NotificationManager)c.GetSystemService(Context.NotificationService)!).CurrentInterruptionFilter is not (InterruptionFilter.All or InterruptionFilter.Unknown); }
        catch { return false; }
    }

    public static void ToggleQuiet(Context c)
    {
        try
        {
            var nm = (NotificationManager)c.GetSystemService(Context.NotificationService)!;
            if (!nm.IsNotificationPolicyAccessGranted)
            {
                // Android asks first, on its "do not disturb access" page
                c.StartActivity(new Intent(Android.Provider.Settings.ActionNotificationPolicyAccessSettings).AddFlags(ActivityFlags.NewTask));
                return;
            }
            nm.SetInterruptionFilter(Quiet(c) ? InterruptionFilter.All : InterruptionFilter.Priority);
        }
        catch (Exception ex) { Ui.Toast(c, ex.Message); }
    }

    // ---------- vibrate instead of ringing ----------

    public static bool Vibrates(Context c)
    {
        try { return ((AudioManager)c.GetSystemService(Context.AudioService)!).RingerMode == RingerMode.Vibrate; }
        catch { return false; }
    }

    public static void ToggleVibrate(Context c)
    {
        try
        {
            var audio = (AudioManager)c.GetSystemService(Context.AudioService)!;
            audio.RingerMode = audio.RingerMode == RingerMode.Vibrate ? RingerMode.Normal : RingerMode.Vibrate;
        }
        catch (Exception ex) { Ui.Toast(c, "Android wouldn't change that (do not disturb may be on): " + ex.Message); }
    }
}

/// <summary>
/// The volume, shown in Phoenix's own look when the phone's volume buttons are pressed while Phoenix is on screen (as
/// the home screen), in place of Android's volume panel. In other apps Android's own panel still shows.
/// </summary>
public class VolumeHud : LinearLayout
{
    readonly ProgressBar _bar;
    readonly TextView _number;
    readonly Java.Lang.Runnable _hide;

    public VolumeHud(Context c) : base(c)
    {
        Orientation = Android.Widget.Orientation.Vertical;
        SetBackgroundColor(Th.BgAlt);
        Visibility = ViewStates.Gone;
        Clickable = true;
        var caption = Ui.Text(c, "VOLUME", 11, Th.FgDim, Th.Medium);
        caption.LetterSpacing = 0.12f;
        _number = Ui.Text(c, "", 30, Th.Fg, Th.Light);
        _number.SetIncludeFontPadding(false);
        var row = Ui.RowOf(c);
        row.AddView(caption, Ui.Weight());
        row.AddView(_number);
        _bar = new ProgressBar(c, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 100 };
        _bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Th.Accent);
        AddView(row, Ui.Fill());
        AddView(_bar, new LayoutParams(ViewGroup.LayoutParams.MatchParent, Th.Dp(3)) { TopMargin = Th.Dp(8) });
        SetTopRoom(0);
        _hide = new Java.Lang.Runnable(() => Animate()!.Alpha(0).SetDuration(200).WithEndAction(new Java.Lang.Runnable(() => Visibility = ViewStates.Gone)).Start());
    }

    public void SetTopRoom(int px) => SetPadding(Th.Dp(20), px + Th.Dp(10), Th.Dp(20), Th.Dp(16));

    public void Show(int level, int max)
    {
        _number.Text = level.ToString();
        _bar.Max = Math.Max(1, max) * 10;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.N) _bar.SetProgress(level * 10, Visibility == ViewStates.Visible);
        else _bar.Progress = level * 10;
        HalcyonApp.Main.RemoveCallbacks(_hide);
        Animate()?.Cancel();
        Alpha = 1;
        Visibility = ViewStates.Visible;
        HalcyonApp.Main.PostDelayed(_hide, 1600);
    }
}

/// <summary>
/// Phoenix's own code scanner: the camera's picture fills the screen, and the first QR code it sees is read. A web
/// address can then be opened, and any code copied.
/// </summary>
public class ScannerView : FrameLayout, TextureView.ISurfaceTextureListener
{
    const int W = 1280, H = 720;

    readonly MainActivity _a;
    readonly TextureView _preview;
    readonly ZXing.BarcodeReaderGeneric _reader = new() { AutoRotate = true };
    CameraDevice? _camera;
    CameraCaptureSession? _session;
    ImageReader? _frames;
    HandlerThread? _thread;
    Handler? _bg;
    long _lastLook;
    volatile bool _found;

    public ScannerView(MainActivity a) : base(a)
    {
        _a = a;
        SetBackgroundColor(Color.Black);
        Clickable = true;
        Visibility = ViewStates.Gone;
        _reader.Options.PossibleFormats = new List<ZXing.BarcodeFormat> { ZXing.BarcodeFormat.QR_CODE };
        _reader.Options.TryInverted = true;

        _preview = new TextureView(a) { SurfaceTextureListener = this };
        // the camera's picture is 16:9 on its side: as wide as the screen, and as tall as that makes it
        var w = a.Resources!.DisplayMetrics!.WidthPixels;
        AddView(_preview, new LayoutParams(w, w * W / H, GravityFlags.Center));

        var caption = Ui.Caption(a, "SCAN A CODE");
        caption.SetTextColor(Color.White);
        var top = Ui.RowOf(a, Ui.Icon(a, IconKind.Down, Color.White, 22, Close, 12));
        top.AddView(caption, Ui.Weight());
        AddView(top, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));
        var hint = Ui.Text(a, "point the camera at a QR code", 14, Color.White);
        hint.Gravity = GravityFlags.Center;
        hint.SetPadding(0, 0, 0, Th.Dp(28));
        AddView(hint, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));
    }

    public void SetTopRoom(int px) => SetPadding(0, px, 0, 0);

    public bool IsOpen => Visibility == ViewStates.Visible;

    public void Open()
    {
        if (_a.CheckSelfPermission(Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            _a.RequestPermissions(new[] { Android.Manifest.Permission.Camera }, MainActivity.ReqCamera);
            return;
        }
        if (IsOpen) return;
        _found = false;
        Visibility = ViewStates.Visible;
        _a.Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        _thread = new HandlerThread("scanner");
        _thread.Start();
        _bg = new Handler(_thread.Looper!);
        if (_preview.IsAvailable) StartCamera();
    }

    public void Close()
    {
        if (!IsOpen) return;
        Visibility = ViewStates.Gone;
        _a.Window!.ClearFlags(WindowManagerFlags.KeepScreenOn);
        StopCamera();
    }

    void StopCamera()
    {
        try { _session?.Close(); } catch { }
        try { _camera?.Close(); } catch { }
        try { _frames?.Close(); } catch { }
        _session = null; _camera = null; _frames = null;
        try { _thread?.QuitSafely(); } catch { }
        _thread = null; _bg = null;
    }

    void StartCamera()
    {
        try
        {
            var cm = (CameraManager)_a.GetSystemService(Context.CameraService)!;
            var id = cm.GetCameraIdList().FirstOrDefault(i => (cm.GetCameraCharacteristics(i).Get(CameraCharacteristics.LensFacing) as Java.Lang.Integer)?.IntValue() == (int)LensFacing.Back)
                     ?? cm.GetCameraIdList().FirstOrDefault();
            if (id == null) { Ui.Toast(_a, "This phone has no camera."); Close(); return; }
            cm.OpenCamera(id, new Opened(this), _bg);
        }
        catch (Exception ex) { Ui.Toast(_a, "The camera can't be used now: " + ex.Message); Close(); }
    }

    void Begin(CameraDevice camera)
    {
        _camera = camera;
        try
        {
            var texture = _preview.SurfaceTexture!;
            texture.SetDefaultBufferSize(W, H);
            var show = new Surface(texture);
            _frames = ImageReader.NewInstance(W, H, ImageFormatType.Yuv420888, 2);
            _frames.SetOnImageAvailableListener(new Frames(this), _bg);
            var request = camera.CreateCaptureRequest(CameraTemplate.Preview);
            request.AddTarget(show);
            request.AddTarget(_frames.Surface!);
            request.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));
#pragma warning disable CA1422
            camera.CreateCaptureSession(new List<Surface> { show, _frames.Surface! }, new Configured(this, request), _bg);
#pragma warning restore CA1422
        }
        catch (Exception ex) { _a.RunOnUiThread(() => { Ui.Toast(_a, "The camera can't be used now: " + ex.Message); Close(); }); }
    }

    /// <summary>One picture from the camera, a few times a second: is there a code in it?</summary>
    void Look(ImageReader reader)
    {
        Image? image = null;
        try
        {
            image = reader.AcquireLatestImage();
            if (image == null || _found || SystemClock.ElapsedRealtime() - _lastLook < 220) return;
            _lastLook = SystemClock.ElapsedRealtime();
            var plane = image.GetPlanes()![0];   // the brightness of each dot is all a code needs
            var buffer = plane.Buffer!;
            int w = image.Width, h = image.Height, stride = plane.RowStride;
            var grey = new byte[w * h];
            if (stride == w) buffer.Get(grey, 0, Math.Min(buffer.Remaining(), grey.Length));
            else
            {
                var row = new byte[stride];
                for (var y = 0; y < h; y++)
                {
                    buffer.Position(y * stride);
                    buffer.Get(row, 0, Math.Min(stride, buffer.Remaining()));
                    System.Buffer.BlockCopy(row, 0, grey, y * w, w);
                }
            }
            var result = _reader.Decode(new ZXing.PlanarYUVLuminanceSource(grey, w, h, 0, 0, w, h, false));
            if (result?.Text is { Length: > 0 } text)
            {
                _found = true;
                _a.RunOnUiThread(() => { Close(); Found(text); });
            }
        }
        catch { }
        finally { try { image?.Close(); } catch { } }
    }

    void Found(string text)
    {
        var address = Android.Net.Uri.Parse(text);
        // The code in the computer's Phoenix settings (http://192.168.1.20:47800/pair#t=…): pair with it here, rather
        // than opening its page in a browser only to be sent back.
        if (address?.Scheme is "http" or "https" && address.Path is "/pair" or "/pair/" && address.Fragment?.StartsWith("t=") == true
            && !string.IsNullOrEmpty(address.Authority))
        {
            SyncScreen.PairFromLink(_a, address.Authority!, address.Fragment![2..]);
            return;
        }
        // ...and the link that page hands over, should a code hold it directly
        if (address?.Scheme == "phoenix" && address.Host == "pair" && address.GetQueryParameter("host") is { Length: > 0 } host
            && address.GetQueryParameter("t") is { Length: > 0 } token)
        {
            SyncScreen.PairFromLink(_a, host, token);
            return;
        }
        var link = !text.Contains(' ') && !string.IsNullOrEmpty(address?.Scheme);
        var b = Ui.Dialog(_a).SetMessage(text)!
            .SetNeutralButton("Copy", (_, _) =>
            {
                ((ClipboardManager)_a.GetSystemService(Context.ClipboardService)!).PrimaryClip = ClipData.NewPlainText("code", text);
                Ui.Toast(_a, "Copied.");
            })!
            .SetNegativeButton("Close", (_, _) => { })!;
        if (link)
            b.SetPositiveButton("Open", (_, _) =>
            {
                try { _a.StartActivity(new Intent(Intent.ActionView, address)); }
                catch { Ui.Toast(_a, "Nothing on this phone opens that."); }
            });
        b.Show();
    }

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) { if (IsOpen && _camera == null) StartCamera(); }
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { StopCamera(); return true; }
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    class Opened(ScannerView s) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => s.Begin(camera);
        public override void OnDisconnected(CameraDevice camera) { try { camera.Close(); } catch { } }
        public override void OnError(CameraDevice camera, CameraError error) { try { camera.Close(); } catch { } }
    }

    class Configured(ScannerView s, CaptureRequest.Builder request) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session)
        {
            s._session = session;
            try { session.SetRepeatingRequest(request.Build(), null, s._bg); } catch { }
        }
        public override void OnConfigureFailed(CameraCaptureSession session) { }
    }

    class Frames(ScannerView s) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) { if (reader != null) s.Look(reader); }
    }
}
