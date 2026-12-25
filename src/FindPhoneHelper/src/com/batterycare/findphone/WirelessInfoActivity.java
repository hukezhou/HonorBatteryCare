package com.batterycare.findphone;

import android.app.Activity;
import android.os.Bundle;

/**
 * Invisible helper activity launched by BatteryCare over ADB shell to query the
 * current Wi-Fi BSSID/SSID. Unlike a manifest broadcast receiver this reliably
 * runs on OEM builds that suppress implicit/explicit background broadcasts.
 */
public class WirelessInfoActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        WirelessInfoReceiver.writeWirelessInfo(getApplicationContext());
        finish();
    }
}
