package com.halcyon.player;

import android.app.ActivityManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.ColorSpace;
import android.hardware.HardwareBuffer;
import android.os.Process;

import java.io.File;
import java.io.FileOutputStream;
import java.lang.reflect.Method;
import java.util.ArrayList;
import java.util.List;

/**
 * The apps that are open, for Phoenix's own app switcher: Android's list of recent tasks, a picture of each, and
 * switching to one or closing it. Android keeps all of this for the system: it works only in a Phoenix that is
 * signed with the system's own key (a system image built with Phoenix as its home screen and app switcher). In any
 * other Phoenix every call here fails quietly and {@link #works} says so.
 *
 * The calls are to parts of Android that apps aren't given names for, so they are found by name as it runs.
 */
public final class RecentsBridge {
    private RecentsBridge() { }

    private static Object taskManager() throws Exception {
        return Class.forName("android.app.ActivityTaskManager").getMethod("getInstance").invoke(null);
    }

    private static Object taskService() throws Exception {
        return Class.forName("android.app.ActivityTaskManager").getMethod("getService").invoke(null);
    }

    private static Method named(Object on, String name) throws NoSuchMethodException {
        for (Method m : on.getClass().getMethods()) if (m.getName().equals(name)) return m;
        throw new NoSuchMethodException(name);
    }

    @SuppressWarnings("unchecked")
    private static List<ActivityManager.RecentTaskInfo> tasks(int max) throws Exception {
        Object tm = taskManager();
        int user = Process.myUserHandle().hashCode();
        // 2: leave out tasks whose app is no longer installed or available
        return (List<ActivityManager.RecentTaskInfo>) tm.getClass().getMethod("getRecentTasks", int.class, int.class, int.class).invoke(tm, max, 2, user);
    }

    /** Whether this Phoenix is allowed to see the open apps at all. */
    public static boolean works() {
        try { tasks(1); return true; } catch (Throwable t) { return false; }
    }

    /**
     * The open apps, the most recent first, Phoenix itself and other home screens left out. One line each:
     * the task's number, its app's package, its name, and the file its picture was written to (empty if none),
     * separated by tabs.
     */
    public static String[] list(Context c, int max) {
        ArrayList<String> lines = new ArrayList<String>();
        try {
            PackageManager pm = c.getPackageManager();
            File dir = new File(c.getCacheDir(), "recents");
            dir.mkdirs();
            ArrayList<String> kept = new ArrayList<String>();
            for (ActivityManager.RecentTaskInfo task : tasks(max + 4)) {
                Intent base = task.baseIntent;
                ComponentName component = base != null ? base.getComponent() : null;
                if (component == null) component = task.topActivity;
                if (component == null) continue;
                String pkg = component.getPackageName();
                if (pkg.equals(c.getPackageName())) continue;
                if (base != null && base.hasCategory(Intent.CATEGORY_HOME)) continue;
                int id = task.taskId;
                String label = null;
                try { if (task.taskDescription != null) label = task.taskDescription.getLabel(); } catch (Throwable ignored) { }
                if (label == null || label.isEmpty()) {
                    try { label = String.valueOf(pm.getApplicationLabel(pm.getApplicationInfo(pkg, 0))); } catch (Throwable t) { label = pkg; }
                }
                String picture = picture(dir, id);
                if (!picture.isEmpty()) kept.add(new File(picture).getName());
                lines.add(id + "\t" + pkg + "\t" + label.replace('\t', ' ').replace('\n', ' ') + "\t" + picture);
                if (lines.size() >= max) break;
            }
            // pictures of tasks that have gone are cleared away
            File[] old = dir.listFiles();
            if (old != null) for (File f : old) if (!kept.contains(f.getName())) f.delete();
        } catch (Throwable t) {
            // not a system-signed Phoenix: no list
        }
        return lines.toArray(new String[0]);
    }

    /**
     * Switches to the app used before the one on screen (or, from Phoenix, to the one used last): the sideways swipe
     * along the gesture bar. False when there is no such app.
     */
    public static boolean previous(Context c) {
        try {
            ArrayList<Integer> ids = new ArrayList<Integer>();
            boolean firstShowing = false;
            for (ActivityManager.RecentTaskInfo task : tasks(8)) {
                Intent base = task.baseIntent;
                ComponentName component = base != null ? base.getComponent() : null;
                if (component == null) component = task.topActivity;
                if (component == null || component.getPackageName().equals(c.getPackageName())) continue;
                if (base != null && base.hasCategory(Intent.CATEGORY_HOME)) continue;
                if (ids.isEmpty()) {
                    // whether it is on screen now: a value Android keeps under one name or another
                    try { firstShowing = android.app.TaskInfo.class.getField("isVisible").getBoolean(task); }
                    catch (Throwable older) { try { firstShowing = (Boolean) android.app.TaskInfo.class.getMethod("isVisible").invoke(task); } catch (Throwable none) { } }
                }
                ids.add(task.taskId);
            }
            if (firstShowing) return ids.size() > 1 && open(ids.get(1));
            return !ids.isEmpty() && open(ids.get(0));
        } catch (Throwable t) {
            return false;
        }
    }

    /** The picture Android keeps of a task as it was last seen, written small to a file; "" when there is none. */
    private static String picture(File dir, int id) {
        try {
            Object service = taskService();
            Method get = named(service, "getTaskSnapshot");
            Object[] args = new Object[get.getParameterCount()];
            args[0] = id;
            for (int i = 1; i < args.length; i++) args[i] = Boolean.FALSE;   // full size; don't take a new one
            Object snapshot = get.invoke(service, args);
            if (snapshot == null) {
                // none kept (the app was only just left): Android is asked to take one now
                try {
                    Method take = named(service, "takeTaskSnapshot");
                    Object[] how = new Object[take.getParameterCount()];
                    how[0] = id;
                    for (int i = 1; i < how.length; i++) how[i] = Boolean.TRUE;   // and keep it
                    snapshot = take.invoke(service, how);
                } catch (Throwable ignored) { }
            }
            if (snapshot == null) { android.util.Log.w("Phoenix", "recents: Android has no picture of task " + id); return ""; }
            // the picture's own number goes into the file's name: one already written for this very picture is used
            // as it is (opening the page again costs nothing), and a new picture gets a new name, so it is shown afresh
            String stamp;
            try { stamp = String.valueOf(snapshot.getClass().getMethod("getId").invoke(snapshot)); }
            catch (Throwable none) { stamp = String.valueOf(System.currentTimeMillis() / 1000); }
            File file = new File(dir, id + "-" + stamp + ".jpg");
            HardwareBuffer buffer = (HardwareBuffer) snapshot.getClass().getMethod("getHardwareBuffer").invoke(snapshot);
            if (buffer == null) return file.length() > 0 ? file.getAbsolutePath() : "";
            Bitmap hard = null, soft = null, small = null;
            try {
                if (file.length() > 0) return file.getAbsolutePath();
                ColorSpace space = null;
                try { space = (ColorSpace) snapshot.getClass().getMethod("getColorSpace").invoke(snapshot); } catch (Throwable ignored) { }
                hard = Bitmap.wrapHardwareBuffer(buffer, space);
                if (hard == null) return "";
                soft = hard.copy(Bitmap.Config.ARGB_8888, false);
                int w = 360, h = Math.max(1, soft.getHeight() * w / Math.max(1, soft.getWidth()));
                small = Bitmap.createScaledBitmap(soft, w, h, true);
                FileOutputStream out = new FileOutputStream(file);
                try { small.compress(Bitmap.CompressFormat.JPEG, 82, out); } finally { out.close(); }
                return file.getAbsolutePath();
            } finally {
                // a full-screen picture is some ten megabytes: given back at once, not whenever Android next tidies up
                if (small != null && small != soft) small.recycle();
                if (soft != null) soft.recycle();
                if (hard != null) hard.recycle();
                try { buffer.close(); } catch (Throwable ignored) { }
            }
        } catch (Throwable t) {
            android.util.Log.w("Phoenix", "recents: no picture of task " + id + ": " + (t.getCause() != null ? t.getCause() : t));
            return "";
        }
    }

    /** Brings an open app back to the front. */
    public static boolean open(int id) {
        try {
            Object service = taskService();
            Method start = named(service, "startActivityFromRecents");
            Object[] args = new Object[start.getParameterCount()];
            args[0] = id;   // the rest: no options
            start.invoke(service, args);
            return true;
        } catch (Throwable t) { return false; }
    }

    /** Closes an open app (takes it out of the list; Android ends it when it sees fit). */
    public static boolean close(int id) {
        try {
            Object service = taskService();
            named(service, "removeTask").invoke(service, id);
            return true;
        } catch (Throwable t) { return false; }
    }
}
