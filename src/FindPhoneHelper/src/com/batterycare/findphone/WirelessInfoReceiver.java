package com.batterycare.findphone;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.net.wifi.WifiInfo;
import android.net.wifi.WifiManager;
import android.util.Log;

import java.io.File;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;

/**
 * Returns the current Wi-Fi BSSID/SSID to BatteryCare over ADB shell.
 * The PC invokes this receiver explicitly and reads the small info file (or logcat).
 */
public class WirelessInfoReceiver extends BroadcastReceiver {
    public static final String ACTION_QUERY_BSSID = "com.batterycare.findphone.ACTION_QUERY_BSSID";
    public static final String INFO_FILE_NAME = "wireless-info.txt";
    private static final String TAG = "BatteryCareFindPhone";

    @Override
    public void onReceive(Context context, Intent intent) {
        writeWirelessInfo(context);
    }

    /** Reads the current Wi-Fi BSSID/SSID and writes wireless-info.txt + a log line. */
    public static void writeWirelessInfo(Context context) {
        if (context == null) return;
        String bssid = "";
        String ssid = "";
        try {
            WifiManager wm = (WifiManager) context.getApplicationContext()
                    .getSystemService(Context.WIFI_SERVICE);
            if (wm != null) {
                WifiInfo info = wm.getConnectionInfo();
                if (info != null) {
                    String b = info.getBSSID();
                    if (b != null) bssid = b;
                    String s = info.getSSID();
                    if (s != null) ssid = s;
                }
            }
        } catch (Throwable t) {
            Log.w(TAG, "WIRELESS_INFO failed", t);
        }

        String data = "bssid=" + bssid + "\nssid=" + ssid + "\n";
        try {
            File dir = context.getExternalFilesDir(null);
            if (dir != null) {
                if (!dir.exists()) dir.mkdirs();
                File file = new File(dir, INFO_FILE_NAME);
                FileOutputStream fos = new FileOutputStream(file, false);
                try {
                    fos.write(data.getBytes(StandardCharsets.UTF_8));
                    fos.flush();
                } finally {
                    fos.close();
                }
            }
        } catch (Throwable t) {
            Log.w(TAG, "WIRELESS_INFO write failed", t);
        }
        Log.i(TAG, "WIRELESS_INFO bssid=" + bssid + " ssid=" + ssid);
    }
}
