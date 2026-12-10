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
    static final int TOGGLE = 7, SHOWN = 8, HIDDEN = 9;

    private final Binder binder = new Binder() {
        @Override protected boolean onTransact(int code, Parcel data, Parcel reply, int flags) {
            if (code == INTERFACE_TRANSACTION) { if (reply != null) reply.writeString(INTERFACE); return true; }
            try {
                if (code == TOGGLE || code == SHOWN) show();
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
        startActivity(open);
    }
}
