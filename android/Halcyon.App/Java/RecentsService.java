package com.halcyon.player;

import android.app.Service;
import android.content.Intent;
import android.os.Binder;
import android.os.IBinder;
import android.os.Parcel;

/**
 * Phoenix as the system's app switcher. Android's own interface (SystemUI) connects to this service when a system
 * image names Phoenix as its recents component (config_recentsComponentName), and tells it when the recents button is
 * pressed; Phoenix then shows its own page of open apps. In any other Phoenix nothing ever connects to this.
 *
 * What SystemUI sends is an interface apps aren't given (ILauncherProxy, as of Android 16), so it is answered by its
 * numbers. They belong to one Android version: these were read out of Android 16's own Launcher3 (BE2A.250530), and
 * a different version needs its own.
 */
public class RecentsService extends Service {
    static final String INTERFACE = "com.android.systemui.shared.recents.ILauncherProxy";
    static final int TOGGLE = 7, SHOWN = 8, HIDDEN = 9, DARKNESS = 23;

    private final Binder binder = new Binder() {
        @Override protected boolean onTransact(int code, Parcel data, Parcel reply, int flags) {
            if (code == INTERFACE_TRANSACTION) { if (reply != null) reply.writeString(INTERFACE); return true; }
            try {
                if (code == TOGGLE || code == SHOWN) show();
                // how dark the navigation signs should be over the app in front: one number, 0 to 1
                else if (code == DARKNESS && data != null && data.dataAvail() >= 4) {
                    data.enforceInterface(INTERFACE);
                    if (data.dataAvail() == 4) NavBar.darken(data.readFloat());
                }
            } catch (Throwable t) {
                android.util.Log.e("Phoenix", "recents: " + t);
            }
            // everything else SystemUI tells its launcher (bar colours, rotation, the assistant…) is taken and left
            if (reply != null) reply.writeNoException();
            return true;
        }
    };

    /** SystemUI has connected: Phoenix is this system's launcher and app switcher, and so draws its navigation bar too. */
    @Override public IBinder onBind(Intent intent) {
        new android.os.Handler(android.os.Looper.getMainLooper()).post(new Runnable() { public void run() { NavBar.show(RecentsService.this); } });
        return binder;
    }

    @Override public boolean onUnbind(Intent intent) { NavBar.hide(this); return false; }

    /** Android's navigation setting changed (three buttons, or gestures): the bar is put up again as the other kind. */
    @Override public void onConfigurationChanged(android.content.res.Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        NavBar.refresh(this);
    }

    @Override public void onDestroy() { NavBar.hide(this); super.onDestroy(); }

    /** Phoenix's theme, for the navigation bar (called from the app's own side when the theme is set). */
    public static void theme(int background, int foreground) { NavBar.recolor(background, foreground); }

    /** Which way round the navigation bar's buttons go: back on the left, or (as Phoenix has them) on the right. */
    public static void order(boolean backOnLeft) { NavBar.reorder(backOnLeft); }

    /** The app used before this one (the sideways swipe along the gesture bar). */
    void previous() {
        if (!RecentsBridge.previous(this)) show();
    }

    /** Phoenix's own page of open apps (pressed again while it shows, it switches to the last app: see MainActivity). */
    void show() {
        Intent open = new Intent(Intent.ACTION_MAIN);
        open.setClassName(getPackageName(), "com.halcyon.player.MainActivity");
        open.putExtra("recents", true);
        open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(open, fromTheLeft());
    }

    /**
     * The page slides in from the left, over the app being left. Between two apps Android only uses an animation of
     * the app's own when it is asked for as a "task" animation, which it keeps for the system's app switcher; if
     * that isn't to be had, the ordinary kind is asked for, and Android may then use its own.
     */
    private android.os.Bundle fromTheLeft() {
        try {
            int in = getResources().getIdentifier("recents_in", "anim", getPackageName());
            int hold = getResources().getIdentifier("recents_hold", "anim", getPackageName());
            if (in == 0 || hold == 0) return null;
            try {
                for (java.lang.reflect.Method m : android.app.ActivityOptions.class.getMethods()) {
                    if (!m.getName().equals("makeCustomTaskAnimation")) continue;
                    Object[] args = new Object[m.getParameterCount()];
                    args[0] = this; args[1] = in; args[2] = hold;   // the rest: no handler, no listeners
                    return ((android.app.ActivityOptions) m.invoke(null, args)).toBundle();
                }
            } catch (Throwable t) {
                android.util.Log.w("Phoenix", "recents: no task animation: " + t);
            }
            return android.app.ActivityOptions.makeCustomAnimation(this, in, hold).toBundle();
        } catch (Throwable t) {
            return null;
        }
    }
}
