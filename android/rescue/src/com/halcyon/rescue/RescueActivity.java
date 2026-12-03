package com.halcyon.rescue;

import android.app.Activity;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.LauncherActivityInfo;
import android.content.pm.LauncherApps;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.os.UserHandle;
import android.provider.Settings;
import android.util.TypedValue;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** The whole of Phoenix Rescue: a page of the phone's apps, with Phoenix and Android's settings at the top. */
public class RescueActivity extends Activity {
    static final String PHOENIX = "com.halcyon.player";
    static final int BG = 0xFF141414, FG = 0xFFF2F2F2, DIM = 0xFFA6A6A6, ACCENT = 0xFFE0447C;

    LinearLayout list;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        list = new LinearLayout(this);
        list.setOrientation(LinearLayout.VERTICAL);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(BG);
        scroll.setFitsSystemWindows(true);
        scroll.addView(list);
        setContentView(scroll);
    }

    /** Drawn again each time it comes to the front, so apps added or removed meanwhile are right. */
    @Override protected void onResume() {
        super.onResume();
        list.removeAllViews();
        int pad = dp(28);
        list.setPadding(0, pad, 0, pad);
        TextView title = line("rescue", 40, FG, null);
        title.setTypeface(Typeface.create("sans-serif-light", Typeface.NORMAL));
        list.addView(title);
        list.addView(line("PHOENIX RESCUE", 12, DIM, null));
        list.addView(line("A plain home screen for when Phoenix can't be used. Nothing here changes Phoenix or your music.", 15, DIM, null));

        final Intent phoenix = getPackageManager().getLaunchIntentForPackage(PHOENIX);
        if (phoenix != null) list.addView(line("open Phoenix", 18, ACCENT, new Runnable() { public void run() {
            startActivity(phoenix.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        }}));
        list.addView(line("Android's settings", 18, FG, new Runnable() { public void run() {
            startActivity(new Intent(Settings.ACTION_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        }}));
        list.addView(line("choose the home app…", 18, FG, new Runnable() { public void run() {
            startActivity(new Intent(Settings.ACTION_HOME_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        }}));
        if (phoenix != null) list.addView(line("about Phoenix (update, disable or remove it)…", 18, FG, new Runnable() { public void run() {
            startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + PHOENIX)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        }}));

        list.addView(line("APPS", 12, DIM, null));
        final LauncherApps launcher = (LauncherApps) getSystemService(Context.LAUNCHER_APPS_SERVICE);
        List<Object[]> apps = new ArrayList<Object[]>();
        try {
            for (UserHandle profile : launcher.getProfiles())
                for (LauncherActivityInfo info : launcher.getActivityList(null, profile)) {
                    ComponentName component = info.getComponentName();
                    if (component.getPackageName().equals(getPackageName())) continue;
                    apps.add(new Object[] { String.valueOf(info.getLabel()), component, profile });
                }
        } catch (Exception e) {
            list.addView(line("The phone's apps couldn't be listed: " + e.getMessage(), 15, DIM, null));
        }
        Collections.sort(apps, new java.util.Comparator<Object[]>() { public int compare(Object[] a, Object[] b) {
            return ((String) a[0]).compareToIgnoreCase((String) b[0]);
        }});
        for (final Object[] app : apps)
            list.addView(line((String) app[0], 18, FG, new Runnable() { public void run() {
                launcher.startMainActivity((ComponentName) app[1], (UserHandle) app[2], null, null);
            }}));
    }

    int dp(float v) { return (int) (v * getResources().getDisplayMetrics().density + 0.5f); }

    TextView line(String text, float sp, int color, final Runnable tap) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        t.setTextColor(color);
        t.setPadding(dp(20), dp(11), dp(20), dp(11));
        if (tap != null) {
            t.setClickable(true);
            t.setOnClickListener(new android.view.View.OnClickListener() { public void onClick(android.view.View v) {
                try { tap.run(); } catch (Exception e) { Toast.makeText(RescueActivity.this, String.valueOf(e.getMessage()), Toast.LENGTH_LONG).show(); }
            }});
        }
        return t;
    }

    /** As a home screen, Back has nowhere to go. */
    @Override public void onBackPressed() { }
}
