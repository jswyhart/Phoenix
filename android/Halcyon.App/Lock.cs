using Android.Content;
using Android.OS;
using Android.Views;
using Halcyon.Core;

namespace Halcyon.Droid;

/// <summary>
/// Phoenix's own lock screen, while it is the phone's home screen: put up when the screen turns off, so that turning
/// it on again shows the time, the date, the battery and what is playing, in Phoenix's theme. A swipe up puts it away.
/// It is drawn over Android's own lock screen; if the phone has a PIN or pattern, Android asks for it after the swipe.
/// It is not a lock of its own: with no PIN set on the phone, anyone can swipe it away.
/// </summary>
public class LockView : LinearLayout
{
    readonly MainActivity _a;
    readonly TextView _time, _date, _battery, _title, _sub;
    readonly ImageView _play;
    readonly View _playing;
    float _downY = -1;

    static Player P => App.Player;

    public LockView(MainActivity a) : base(a)
    {
        _a = a;
        Orientation = Android.Widget.Orientation.Vertical;
        SetBackgroundColor(Th.Bg);
        Clickable = true;
        Visibility = ViewStates.Gone;
        SetPadding(Th.Dp(24), Th.Dp(40), Th.Dp(24), Th.Dp(24));

        AddView(new View(a), new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _time = Ui.Text(a, "", 108, Th.Fg, Th.Light);
        _time.SetIncludeFontPadding(false);
        _date = Ui.Text(a, "", 22, Th.FgDim, Th.Light);
        _battery = Ui.Text(a, "", 14, Th.FgDim);
        _battery.SetPadding(0, Th.Dp(4), 0, 0);
        AddView(_time, Ui.Fill());
        AddView(_date, Ui.Fill());
        AddView(_battery, Ui.Fill());

        _title = Ui.Text(a, "", 22, Th.Fg, Th.Light, 2);
        _sub = Ui.Text(a, "", 14, Th.FgDim);
        _play = Ui.Icon(a, IconKind.Play, Th.Fg, 32, P.Toggle, 14);
        var buttons = Ui.RowOf(a, Ui.Icon(a, IconKind.Prev, Th.Fg, 28, P.Previous, 14), _play, Ui.Icon(a, IconKind.Next, Th.Fg, 28, () => P.Next(), 14));
        var playing = Ui.Column(a, _title, _sub, buttons);
        playing.SetPadding(0, Th.Dp(36), 0, 0);
        _playing = playing;
        AddView(playing, Ui.Fill());

        AddView(new View(a), new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 2));
        var hint = Ui.Text(a, "swipe up to unlock", 13, Th.FgFaint);
        hint.Gravity = GravityFlags.Center;
        AddView(hint, Ui.Fill());
    }

    public bool Locked => Visibility == ViewStates.Visible;

    public void Show()
    {
        Animate()?.Cancel();
        TranslationY = 0;
        Alpha = 1;
        Visibility = ViewStates.Visible;
        _a.NoKeyboardWhileLocked(true);
        Update();
    }

    void Unlock()
    {
        Animate()!.TranslationY(-Height).SetDuration(180).WithEndAction(new Java.Lang.Runnable(() =>
        {
            Visibility = ViewStates.Gone;
            TranslationY = 0;
            _a.NoKeyboardWhileLocked(false);
            // Android's own lock, if the phone has one, takes over from here (it asks for the PIN or pattern)
            try
            {
                if (_a.GetSystemService(Context.KeyguardService) is KeyguardManager k && k.IsKeyguardLocked) k.RequestDismissKeyguard(_a, null);
            }
            catch { }
        })).Start();
    }

    public void Update()
    {
        if (!Locked) return;
        var now = DateTime.Now;
        var time = now.ToString(Android.Text.Format.DateFormat.Is24HourFormat(_a) ? "H:mm" : "h:mm");
        if (_time.Text != time) _time.Text = time;
        var date = now.ToString("dddd, MMMM d").ToLowerInvariant();
        if (_date.Text != date) _date.Text = date;
        var battery = HomeScreen.Battery(_a);
        battery = battery == "" ? "" : "battery " + battery;
        if (_battery.Text != battery) _battery.Text = battery;
        var cur = P.Current;
        _playing.Visibility = cur == null ? ViewStates.Invisible : ViewStates.Visible;
        if (cur != null)
        {
            _title.Text = cur.Title;
            _sub.Text = Fmt.Join(cur.Subtitle, cur.Album);
            Ui.SetIcon(_play, P.IsPlaying ? IconKind.Pause : IconKind.Play, Th.Fg);
        }
    }

    // the screen follows the finger up, and goes once it has been pushed far enough
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return true;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down: _downY = e.RawY; break;
            case MotionEventActions.Move:
                if (_downY >= 0) TranslationY = Math.Min(0, e.RawY - _downY);
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                var moved = _downY >= 0 ? _downY - e.RawY : 0;
                _downY = -1;
                if (e.ActionMasked == MotionEventActions.Up && moved > Th.Dp(120)) Unlock();
                else Animate()!.TranslationY(0).SetDuration(120).Start();
                break;
        }
        return true;
    }
}

/// <summary>Tells Phoenix the screen has turned off, which is when its lock screen goes up.</summary>
public class ScreenOffReceiver(Action off) : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => off();
}
