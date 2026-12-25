package com.batterycare.findphone;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.util.Log;

/**
 * Reschedules the wireless-debugging bring-up job after boot / package update.
 * Android 13+ remembers the approved Wi-Fi network and can re-enable wireless
 * debugging from the helper alone; Android 11-12 cannot (AOSP trust-store bug).
 */
public class BootReceiver extends BroadcastReceiver {
    private static final String TAG = "BatteryCareFindPhone";

    @Override
    public void onReceive(Context context, Intent intent) {
        if (context == null) return;
        String action = intent != null ? intent.getAction() : null;
        Log.i(TAG, "BootReceiver action=" + action);
        WirelessBootJobService.scheduleImmediate(context, 0, 0);
        WirelessBootJobService.schedulePeriodic(context);
    }
}
