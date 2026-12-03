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
 * Phoenix's own navigation bar: back, home and the open apps, along the bottom of the screen in every app.
 *
 * Since Android 15 the three buttons are no longer drawn by Android's own interface but by the system's launcher
 * (Launcher3's "taskbar"), so a system image whose launcher and app switcher is Phoenix has no buttons at all unless
 * Phoenix draws them. This is that bar, put up when SystemUI connects to {@link RecentsService} and taken down when it
 * lets go. Like the rest of that side of Phoenix it needs the system's own key, and uses parts of Android that apps
 * aren't given names for (found by name as it runs): a window of the navigation bar's kind, the space it tells apps
 * to keep clear, and key presses sent as the system's.
 */
final class NavBar extends View {
    /** Phoenix's colours, kept up to date from the app's theme (see Recents.cs); dark until it says otherwise. */
    static volatile int background = 0xFF141414, foreground = 0xFFF2F2F2;
    private static NavBar showing;

    private final RecentsService service;
    private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG), fill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private int pressed = -1;

    private NavBar(RecentsService service) {
        super(service);
        this.service = service;
        line.setStyle(Paint.Style.STROKE);
        line.setStrokeCap(Paint.Cap.ROUND);
        line.setStrokeJoin(Paint.Join.ROUND);
    }

    static int height(Context c) { return (int) (48 * c.getResources().getDisplayMetrics().density + 0.5f); }

    /** Puts the bar up (once). */
    static void show(RecentsService service) {
        if (showing != null) return;
        try {
            NavBar bar = new NavBar(service);
            int h = height(service);
            WindowManager.LayoutParams lp = new WindowManager.LayoutParams(
                    WindowManager.LayoutParams.MATCH_PARENT, h,
                    2019 /* TYPE_NAVIGATION_BAR */,
                    WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
                            | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH,
                    PixelFormat.OPAQUE);
            lp.gravity = Gravity.BOTTOM;
            lp.setTitle("PhoenixNavigationBar");
            lp.setFitInsetsTypes(0);
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
            keepClear(lp, h);
            ((WindowManager) service.getSystemService(Context.WINDOW_SERVICE)).addView(bar, lp);
            showing = bar;
        } catch (Throwable t) {
            android.util.Log.e("Phoenix", "navigation bar: " + t);
        }
    }

    static void hide(Context c) {
        NavBar bar = showing;
        showing = null;
        if (bar == null) return;
        try { ((WindowManager) c.getSystemService(Context.WINDOW_SERVICE)).removeViewImmediate(bar); } catch (Throwable ignored) { }
    }

    /** Phoenix's theme changed: the bar is drawn again in it. */
    static void recolor(int bg, int fg) {
        background = bg;
        foreground = fg;
        final NavBar bar = showing;
        if (bar != null) bar.post(new Runnable() { public void run() { bar.invalidate(); } });
    }

    /** Tells Android how much of the screen's bottom the bar takes, so apps lay themselves out above it. */
    private static void keepClear(WindowManager.LayoutParams lp, int h) throws Exception {
        Class<?> provider = Class.forName("android.view.InsetsFrameProvider");
        Binder owner = new Binder();
        int[] kinds = { WindowInsets.Type.navigationBars(), WindowInsets.Type.tappableElement(), WindowInsets.Type.mandatorySystemGestures() };
        Object all = Array.newInstance(provider, kinds.length);
        for (int i = 0; i < kinds.length; i++) {
            Object one = make(provider, owner, kinds[i]);
            try { provider.getMethod("setInsetsSize", Insets.class).invoke(one, Insets.of(0, 0, 0, h)); } catch (Throwable ignored) { }
            Array.set(all, i, one);
        }
        WindowManager.LayoutParams.class.getField("providedInsets").set(lp, all);
    }

    /** The owner is an Object as of Android 14 and was an IBinder before. */
    private static Object make(Class<?> provider, Binder owner, int kind) throws Exception {
        try { return provider.getConstructor(Object.class, int.class, int.class).newInstance(owner, 0, kind); }
        catch (NoSuchMethodException older) { return provider.getConstructor(android.os.IBinder.class, int.class, int.class).newInstance(owner, 0, kind); }
    }

    // ---------- drawing: three thin signs, as in the rest of Phoenix ----------

    @Override protected void onDraw(Canvas c) {
        c.drawColor(background);
        float w = getWidth(), h = getHeight(), s = h * 0.20f;
        line.setColor(foreground);
        line.setStrokeWidth(Math.max(2f, h * 0.045f));
        for (int i = 0; i < 3; i++) {
            float cx = w * (i * 2 + 1) / 6f, cy = h / 2f;
            if (i == pressed) {
                fill.setColor((foreground & 0x00FFFFFF) | 0x26000000);
                c.drawCircle(cx, cy, h * 0.42f, fill);
            }
            if (i == 0) {            // back: an arrowhead
                c.drawLine(cx + s * 0.55f, cy - s, cx - s * 0.55f, cy, line);
                c.drawLine(cx - s * 0.55f, cy, cx + s * 0.55f, cy + s, line);
            } else if (i == 1) {     // home: a ring
                c.drawCircle(cx, cy, s, line);
            } else {                 // open apps: two sheets, one behind the other
                RectF front = new RectF(cx - s * 0.95f, cy - s * 0.65f, cx + s * 0.55f, cy + s * 0.95f);
                c.drawRect(front, line);
                c.drawLine(cx - s * 0.45f, cy - s * 0.95f, cx + s * 0.95f, cy - s * 0.95f, line);
                c.drawLine(cx + s * 0.95f, cy - s * 0.95f, cx + s * 0.95f, cy + s * 0.55f, line);
            }
        }
    }

    @Override public boolean onTouchEvent(MotionEvent e) {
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
            if (which == 0) key(KeyEvent.KEYCODE_BACK);
            else if (which == 1) key(KeyEvent.KEYCODE_HOME);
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
