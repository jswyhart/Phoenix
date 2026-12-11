package com.halcyon.player;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.RectF;
import android.os.Binder;
import android.os.SystemClock;
import android.view.Gravity;
import android.view.InputDevice;
import android.view.InputEvent;
import android.view.KeyCharacterMap;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowManager;

import java.lang.reflect.Array;

/**
 * Phoenix's own navigation bar: the open apps, home and back, along the bottom of the screen in every app (or the
 * other way round, back first as Android has them: see {@link #backOnLeft}). With Android set to gesture navigation
 * it is a thin handle instead: swipe up from it for home, swipe up and hold for the open apps, swipe along it for
 * the app used before. (Swiping in from the screen's sides for Back is Android's own interface's doing, in either
 * case.)
 *
 * Since Android 15 the three buttons are no longer drawn by Android's own interface but by the system's launcher
 * (Launcher3's "taskbar"), so a system image whose launcher and app switcher is Phoenix has no buttons at all unless
 * Phoenix draws them. This is that bar, put up when SystemUI connects to {@link RecentsService} and taken down when it
 * lets go. Like the rest of that side of Phoenix it needs the system's own key, and uses parts of Android that apps
 * aren't given names for (found by name as it runs): a window of the navigation bar's kind, the space it tells apps
 * to keep clear, and key presses sent as the system's.
 */
final class NavBar extends View {
    /**
     * Phoenix's colours, kept up to date from the app's theme (see Recents.cs); dark until it says otherwise. The
     * bar has no background of its own: only the three signs are drawn, over whatever app is in front. They take
     * the lighter of the theme's two colours over a dark app and the darker over a light one, and the theme's
     * accent colour marks the one being pressed.
     */
    static volatile int background = 0xFF141414, foreground = 0xFFF2F2F2, accent = 0xFFE0447C;
    /**
     * How dark the signs should be for the app in front, from 0 (light signs, over a dark app) to 1 (dark signs,
     * over a light one). Android works it out from what each app asks for and tells the system's launcher
     * (see {@link RecentsService}).
     */
    static volatile float darkness;
    /**
     * The order of the three buttons. As Phoenix has them the open apps are on the left and back is on the right;
     * this turns them round to Android's own order, back on the left. Chosen in Phoenix's home screen settings and
     * read from where they keep it (see {@link #storedOrder}) each time the bar is put up.
     */
    static volatile boolean backOnLeft;
    static final int BACK = 0, HOME = 1, OPEN_APPS = 2;
    private static NavBar showing;

    private final RecentsService service;
    private final boolean gestures;   // Android is set to gesture navigation: a handle, not three buttons
    private final float dp;
    private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG), fill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private int pressed = -1;

    private NavBar(RecentsService service, boolean gestures) {
        super(service);
        this.service = service;
        this.gestures = gestures;
        this.dp = service.getResources().getDisplayMetrics().density;
        line.setStyle(Paint.Style.STROKE);
        line.setStrokeCap(Paint.Cap.ROUND);
        line.setStrokeJoin(Paint.Join.ROUND);
    }

    static int height(Context c, boolean gestures) { return (int) ((gestures ? 24 : 48) * c.getResources().getDisplayMetrics().density + 0.5f); }

    /** Android's navigation setting: gestures (2) rather than buttons. It is one of Android's own values, found by name. */
    static boolean gestures(Context c) {
        try {
            int id = c.getResources().getIdentifier("config_navBarInteractionMode", "integer", "android");
            return id != 0 && c.getResources().getInteger(id) == 2;
        } catch (Throwable t) {
            return false;
        }
    }

    /**
     * Which way round the buttons go, as chosen in Phoenix's settings (HomeScreen.cs keeps it). It is kept in the
     * small store Android leaves open before the phone is first unlocked, which is when the bar is first put up.
     */
    static boolean storedOrder(Context c) {
        try {
            return c.createDeviceProtectedStorageContext().getSharedPreferences("boot", Context.MODE_PRIVATE).getBoolean("navBackLeft", false);
        } catch (Throwable t) {
            return false;
        }
    }

    /** The button a third of the bar stands for, counted from the left. */
    private static int button(int place) { return backOnLeft ? place : 2 - place; }

    /** The navigation setting may have changed: if so the bar is taken down and put up as the other kind. */
    static void refresh(RecentsService service) {
        NavBar bar = showing;
        if (bar == null || bar.gestures == gestures(service)) return;
        hide(service);
        show(service);
    }

    /** Puts the bar up (once). */
    static void show(RecentsService service) {
        if (showing != null) return;
        try {
            boolean gestures = gestures(service);
            backOnLeft = storedOrder(service);
            storedTheme(service);
            final NavBar bar = new NavBar(service, gestures);
            int h = height(service, gestures);
            WindowManager.LayoutParams lp = new WindowManager.LayoutParams(
                    WindowManager.LayoutParams.MATCH_PARENT, h,
                    2019 /* TYPE_NAVIGATION_BAR */,
                    WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
                            | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH,
                    PixelFormat.TRANSLUCENT);   // the handle lies over the app, which shows through; on the lock screen the bar is empty
            lp.gravity = Gravity.BOTTOM;
            lp.setTitle("PhoenixNavigationBar");
            lp.setFitInsetsTypes(0);
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
            keepClear(lp, h, gestures, service.getResources().getDisplayMetrics().density);
            ((WindowManager) service.getSystemService(Context.WINDOW_SERVICE)).addView(bar, lp);
            showing = bar;
            // drawn again when the phone is locked or unlocked: on the lock screen there is nothing to go back or home to
            android.content.IntentFilter lockChanges = new android.content.IntentFilter(android.content.Intent.ACTION_SCREEN_OFF);
            lockChanges.addAction(android.content.Intent.ACTION_SCREEN_ON);
            lockChanges.addAction(android.content.Intent.ACTION_USER_PRESENT);
            service.registerReceiver(bar.lockChanged, lockChanges);
            bar.post(new Runnable() { public void run() { bar.lockState(); } });
        } catch (Throwable t) {
            android.util.Log.e("Phoenix", "navigation bar: " + t);
        }
    }

    static void hide(Context c) {
        NavBar bar = showing;
        showing = null;
        if (bar == null) return;
        bar.removeCallbacks(bar.held);
        if (bar.speed != null) { bar.speed.recycle(); bar.speed = null; }
        try { c.unregisterReceiver(bar.lockChanged); } catch (Throwable ignored) { }
        try { ((WindowManager) c.getSystemService(Context.WINDOW_SERVICE)).removeViewImmediate(bar); } catch (Throwable ignored) { }
    }

    /** The app in front wants lighter or darker signs: the bar is drawn again. */
    static void darken(float amount) {
        if (!(amount >= 0f && amount <= 1f) || amount == darkness) return;
        darkness = amount;
        final NavBar bar = showing;
        if (bar != null) bar.post(new Runnable() { public void run() { bar.invalidate(); } });
    }

    /** The accent colour, from where Phoenix keeps its theme for the parts that run before the phone is unlocked. */
    static void storedTheme(Context c) {
        try {
            android.content.SharedPreferences kept = c.createDeviceProtectedStorageContext().getSharedPreferences("boot", Context.MODE_PRIVATE);
            if (!kept.contains("bg")) return;
            background = kept.getInt("bg", background) | 0xFF000000;
            foreground = kept.getInt("fg", foreground) | 0xFF000000;
            accent = kept.getInt("accent", accent) | 0xFF000000;
        } catch (Throwable ignored) { }
    }

    private static float light(int colour) {
        return (0.299f * ((colour >> 16) & 0xFF) + 0.587f * ((colour >> 8) & 0xFF) + 0.114f * (colour & 0xFF)) / 255f;
    }

    private static int blend(int a, int b, float t) {
        int r = (int) (((a >> 16) & 0xFF) + (((b >> 16) & 0xFF) - ((a >> 16) & 0xFF)) * t);
        int g = (int) (((a >> 8) & 0xFF) + (((b >> 8) & 0xFF) - ((a >> 8) & 0xFF)) * t);
        int bl = (int) ((a & 0xFF) + ((b & 0xFF) - (a & 0xFF)) * t);
        return 0xFF000000 | (r << 16) | (g << 8) | bl;
    }

    /** Phoenix's theme changed: the bar is drawn again in it. */
    static void recolor(int bg, int fg) {
        background = bg;
        foreground = fg;
        if (showing != null) storedTheme(showing.getContext());
        final NavBar bar = showing;
        if (bar != null) bar.post(new Runnable() { public void run() { bar.invalidate(); } });
    }

    /** The order of the buttons was changed in Phoenix's settings: the bar is drawn again that way round. */
    static void reorder(boolean left) {
        backOnLeft = left;
        final NavBar bar = showing;
        if (bar != null) bar.post(new Runnable() { public void run() { bar.pressed = -1; bar.invalidate(); } });
    }

    /** Tells Android how much of the screen's bottom the bar takes, so apps lay themselves out above it. */
    private static void keepClear(WindowManager.LayoutParams lp, int h, boolean gestures, float dp) throws Exception {
        Class<?> provider = Class.forName("android.view.InsetsFrameProvider");
        Binder owner = new Binder();
        int[] kinds = { WindowInsets.Type.navigationBars(), WindowInsets.Type.tappableElement(), WindowInsets.Type.mandatorySystemGestures() };
        Object all = Array.newInstance(provider, kinds.length);
        for (int i = 0; i < kinds.length; i++) {
            Object one = make(provider, owner, kinds[i]);
            // as a handle: nothing there to tap, and a little more than its height where swipes are the system's
            int size = !gestures ? h : i == 1 ? 0 : i == 2 ? (int) (32 * dp + 0.5f) : h;
            try { provider.getMethod("setInsetsSize", Insets.class).invoke(one, Insets.of(0, 0, 0, size)); } catch (Throwable ignored) { }
            if (i == 0) forKeyboards(provider, one, h);
            Array.set(all, i, one);
        }
        WindowManager.LayoutParams.class.getField("providedInsets").set(lp, all);
    }

    /**
     * A keyboard is told the bar's height by name. Its window reaches to the bottom of the screen, under the bar,
     * and since Android 15 it has to keep its own keys clear; without being told, it is given nothing to keep clear
     * of, and its bottom row ends up under the buttons.
     */
    private static void forKeyboards(Class<?> provider, Object one, int h) {
        try {
            Class<?> override = Class.forName("android.view.InsetsFrameProvider$InsetsSizeOverride");
            Object forIme = override.getConstructor(int.class, Insets.class).newInstance(WindowManager.LayoutParams.TYPE_INPUT_METHOD, Insets.of(0, 0, 0, h));
            Object list = Array.newInstance(override, 1);
            Array.set(list, 0, forIme);
            provider.getMethod("setInsetsSizeOverrides", list.getClass()).invoke(one, list);
        } catch (Throwable t) {
            android.util.Log.w("Phoenix", "navigation bar: the keyboard isn't told its height: " + t);
        }
    }

    /** The owner is an Object as of Android 14 and was an IBinder before. */
    private static Object make(Class<?> provider, Binder owner, int kind) throws Exception {
        try { return provider.getConstructor(Object.class, int.class, int.class).newInstance(owner, 0, kind); }
        catch (NoSuchMethodException older) { return provider.getConstructor(android.os.IBinder.class, int.class, int.class).newInstance(owner, 0, kind); }
    }

    // ---------- drawing: three thin signs, as in the rest of Phoenix ----------

    private final android.content.BroadcastReceiver lockChanged = new android.content.BroadcastReceiver() {
        @Override public void onReceive(Context context, android.content.Intent intent) {
            lockState();
            postDelayed(new Runnable() { public void run() { lockState(); } }, 600);   // the lock screen comes and goes a moment later
        }
    };

    /** Locked or unlocked: drawn again, and while locked touches go through the bar to the lock screen under it. */
    private void lockState() {
        lockedNow = askLocked();
        invalidate();
        try {
            WindowManager.LayoutParams lp = (WindowManager.LayoutParams) getLayoutParams();
            int flags = lockedNow ? lp.flags | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE : lp.flags & ~WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
            if (flags == lp.flags) return;
            lp.flags = flags;
            ((WindowManager) getContext().getSystemService(Context.WINDOW_SERVICE)).updateViewLayout(this, lp);
        } catch (Throwable ignored) { }
    }

    /**
     * The lock screen is up: the bar shows nothing and does nothing until the phone is unlocked. Android is asked when
     * the screen goes off or on and when the phone is unlocked, and once as a touch begins, not at every movement of a
     * finger and every drawing (each asking is a call to another program).
     */
    private volatile boolean lockedNow;
    private boolean locked() { return lockedNow; }

    private boolean askLocked() {
        try {
            android.app.KeyguardManager guard = (android.app.KeyguardManager) getContext().getSystemService(Context.KEYGUARD_SERVICE);
            return guard != null && guard.isKeyguardLocked();
        } catch (Throwable t) {
            return false;
        }
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight(), s = h * 0.20f;
        if (locked()) return;
        if (gestures) {
            // the handle: a short thin line, in a grey that shows over an app of any colour
            fill.setColor(pressed >= 0 ? 0xFFB0B0B0 : 0xE08A8A8A);
            float half = Math.min(w * 0.16f, 54 * dp), thick = 2f * dp;
            c.drawRoundRect(new RectF(w / 2 - half, h / 2 - thick, w / 2 + half, h / 2 + thick), thick, thick, fill);
            return;
        }
        // no background: the app in front shows through, and draws its own strip there if it wants one
        boolean bgLighter = light(background) > light(foreground);
        int lightSign = bgLighter ? background : foreground, darkSign = bgLighter ? foreground : background;
        int sign = blend(lightSign, darkSign, darkness);
        float stroke = Math.max(2f, h * 0.045f);
        for (int pass = 0; pass < 2; pass++) {
            // first a faint edge in the opposite shade, so the signs can be made out over a picture or a mid grey
            line.setColor(pass == 0 ? (blend(darkSign, lightSign, darkness) & 0x00FFFFFF) | 0x30000000 : sign);
            line.setStrokeWidth(pass == 0 ? stroke + 2f * dp : stroke);
        for (int i = 0; i < 3; i++) {
            float cx = w * (i * 2 + 1) / 6f, cy = h / 2f;
            if (i == pressed && pass == 0) {
                fill.setColor((accent & 0x00FFFFFF) | 0x59000000);
                c.drawCircle(cx, cy, h * 0.42f, fill);
            }
            int what = button(i);
            if (what == BACK) {            // back: an arrowhead (pointing left wherever it stands)
                c.drawLine(cx + s * 0.55f, cy - s, cx - s * 0.55f, cy, line);
                c.drawLine(cx - s * 0.55f, cy, cx + s * 0.55f, cy + s, line);
            } else if (what == HOME) {     // home: a ring
                c.drawCircle(cx, cy, s, line);
            } else {                       // open apps: two sheets, one behind the other
                RectF front = new RectF(cx - s * 0.95f, cy - s * 0.65f, cx + s * 0.55f, cy + s * 0.95f);
                c.drawRect(front, line);
                c.drawLine(cx - s * 0.45f, cy - s * 0.95f, cx + s * 0.95f, cy - s * 0.95f, line);
                c.drawLine(cx + s * 0.95f, cy - s * 0.95f, cx + s * 0.95f, cy + s * 0.55f, line);
            }
        }
        }
    }

    // ---------- as a handle: swipes ----------

    private float downX, downY, restX, restY;
    private boolean opened;   // this swipe has already opened the open apps (held still partway up)
    private android.view.VelocityTracker speed;
    private final Runnable held = new Runnable() { public void run() {
        if (pressed < 0 || opened) return;
        opened = true;
        performHapticFeedback(android.view.HapticFeedbackConstants.LONG_PRESS);
        try { service.show(); } catch (Throwable t) { android.util.Log.e("Phoenix", "gesture bar: " + t); }
    } };

    private boolean swipe(MotionEvent e) {
        float x = e.getRawX(), y = e.getRawY();
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                downX = restX = x; downY = restY = y; opened = false; pressed = 1; invalidate();
                if (speed != null) speed.recycle();
                speed = android.view.VelocityTracker.obtain();
                speed.addMovement(e);
                return true;
            case MotionEvent.ACTION_MOVE:
                if (speed != null) speed.addMovement(e);
                // still moving: the wait for the finger to come to rest starts again
                if (Math.abs(x - restX) > 6 * dp || Math.abs(y - restY) > 6 * dp) {
                    restX = x; restY = y;
                    removeCallbacks(held);
                    if (!opened && downY - y > 56 * dp) postDelayed(held, 260);
                }
                return true;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_CANCEL:
                removeCallbacks(held);
                boolean wasOpened = opened, up = e.getActionMasked() == MotionEvent.ACTION_UP;
                float rise = downY - y, across = x - downX, upward = 0;
                if (speed != null) {
                    speed.addMovement(e);
                    speed.computeCurrentVelocity(1000);
                    upward = -speed.getYVelocity();
                    speed.recycle(); speed = null;
                }
                pressed = -1; invalidate();
                if (!up || wasOpened) return true;
                try {
                    if (Math.abs(across) > 64 * dp && Math.abs(across) > rise * 1.5f) service.previous();
                    else if (rise > 40 * dp || (rise > 14 * dp && upward > 500 * dp)) key(KeyEvent.KEYCODE_HOME);
                } catch (Throwable t) {
                    android.util.Log.e("Phoenix", "gesture bar: " + t);
                }
                return true;
        }
        return true;
    }

    @Override public boolean onTouchEvent(MotionEvent e) {
        if (e.getActionMasked() == MotionEvent.ACTION_DOWN) lockedNow = askLocked();
        if (locked()) { if (pressed != -1) { pressed = -1; invalidate(); } return true; }
        if (gestures) return swipe(e);
        int which = (int) Math.min(2, Math.max(0, e.getX() * 3 / Math.max(1, getWidth())));
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                pressed = which; invalidate();
                performHapticFeedback(android.view.HapticFeedbackConstants.VIRTUAL_KEY);
                return true;
            case MotionEvent.ACTION_UP:
                boolean same = which == pressed && e.getY() >= 0 && e.getY() <= getHeight();
                pressed = -1; invalidate();
                if (same) act(which);
                return true;
            case MotionEvent.ACTION_CANCEL:
                pressed = -1; invalidate();
                return true;
        }
        return true;
    }

    private void act(int which) {
        try {
            int what = button(which);
            if (what == BACK) key(KeyEvent.KEYCODE_BACK);
            else if (what == HOME) key(KeyEvent.KEYCODE_HOME);
            else service.show();
        } catch (Throwable t) {
            android.util.Log.e("Phoenix", "navigation bar button: " + t);
        }
    }

    /** A key press sent as the system's own, as the usual navigation buttons send theirs. */
    private void key(int code) throws Exception {
        android.hardware.input.InputManager input = (android.hardware.input.InputManager) getContext().getSystemService(Context.INPUT_SERVICE);
        java.lang.reflect.Method inject = android.hardware.input.InputManager.class.getMethod("injectInputEvent", InputEvent.class, int.class);
        long now = SystemClock.uptimeMillis();
        int flags = KeyEvent.FLAG_FROM_SYSTEM | KeyEvent.FLAG_VIRTUAL_HARD_KEY;
        inject.invoke(input, new KeyEvent(now, now, KeyEvent.ACTION_DOWN, code, 0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, flags, InputDevice.SOURCE_KEYBOARD), 0);
        inject.invoke(input, new KeyEvent(now, now, KeyEvent.ACTION_UP, code, 0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, flags, InputDevice.SOURCE_KEYBOARD), 0);
    }
}
