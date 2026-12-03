package com.halcyon.rescue;

import android.app.PendingIntent;
import android.content.Intent;
import android.os.Build;
import android.service.quicksettings.TileService;

/** A Quick Settings tile that opens Rescue: Android's own pull-down still works when the home screen doesn't. */
public class RescueTile extends TileService {
    @Override public void onClick() {
        Intent open = new Intent(this, RescueActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        if (Build.VERSION.SDK_INT >= 34)
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, open, PendingIntent.FLAG_IMMUTABLE));
        else
            startActivityAndCollapse(open);
    }
}
