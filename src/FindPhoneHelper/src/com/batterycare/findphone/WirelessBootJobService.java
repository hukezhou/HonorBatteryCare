package com.batterycare.findphone;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;
import android.net.wifi.WifiInfo;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.PersistableBundle;
import android.provider.Settings;
import android.util.Log;

/**
 * Re-enables Android's native Wireless debugging (global "adb_wifi_enabled")
 * after boot and periodically (e.g. after a Wi-Fi reconnect). Only runs on
 * Android 13+ where the trusted-network list survives a reboot.
 */
public class WirelessBootJobService extends JobService {
    private static final String TAG = "BatteryCareFindPhone";
    private static final String SETTING_ADB_WIFI_ENABLED = "adb_wifi_enabled";
    private static final int JOB_ID_ENABLE = 4201;
    private static final int JOB_ID_PERIODIC = 4202;
    private static final long PERIOD_MS = 15L * 60L * 1000L;
    private static final String KEY_ATTEMPT = "attempt";

    private Handler handler;

    @Override
    public void onCreate() {
        super.onCreate();
        handler = new Handler(Looper.getMainLooper());
    }

    public static void scheduleImmediate(Context context, long delayMs, int attempt) {
        schedule(context, false, delayMs, attempt);
    }

    public static void schedulePeriodic(Context context) {
        schedule(context, true, 0, 0);
    }

    private static void schedule(Context context, boolean periodic, long delayMs, int attempt) {
        if (Build.VERSION.SDK_INT < 33) {
            Log.i(TAG, "WirelessBootJob skipped on SDK " + Build.VERSION.SDK_INT);
            return;
        }
        try {
            JobScheduler js = (JobScheduler) context.getSystemService(Context.JOB_SCHEDULER_SERVICE);
            if (js == null) return;
            ComponentName component = new ComponentName(context, WirelessBootJobService.class);
            if (periodic) {
                JobInfo job = new JobInfo.Builder(JOB_ID_PERIODIC, component)
                        .setPeriodic(PERIOD_MS)
                        .build();
                js.schedule(job);
            } else {
                JobInfo.Builder builder = new JobInfo.Builder(JOB_ID_ENABLE, component)
                        .setMinimumLatency(Math.max(0L, delayMs))
                        .setOverrideDeadline(Math.max(1000L, delayMs + 2000L));
                PersistableBundle extras = new PersistableBundle();
                extras.putInt(KEY_ATTEMPT, attempt);
                builder.setExtras(extras);
                js.schedule(builder.build());
            }
        } catch (Throwable t) {
            Log.w(TAG, "WirelessBootJob schedule failed", t);
        }
    }

    @Override
    public boolean onStartJob(final JobParameters params) {
        if (Build.VERSION.SDK_INT < 33) {
            Log.i(TAG, "WirelessBootJob skipped on SDK " + Build.VERSION.SDK_INT);
            return false;
        }
        final boolean periodic = params != null && params.getJobId() == JOB_ID_PERIODIC;
        final int attempt = params != null && params.getExtras() != null
                ? params.getExtras().getInt(KEY_ATTEMPT, 0) : 0;
        final Context app = getApplicationContext();
        Thread thread = new Thread(new Runnable() {
            @Override
            public void run() {
                boolean reschedule = false;
                int nextAttempt = attempt;
                long delayMs = 5000L;
                try {
                    boolean wifiReady = waitForWifi(app, periodic ? 1500L : 20000L);
                    if (!wifiReady) {
                        Log.i(TAG, "WirelessBootJob: Wi-Fi not connected yet");
                        if (!periodic && attempt < 12) {
                            reschedule = true;
                            nextAttempt = attempt + 1;
                            delayMs = 5000L;
                        }
                    } else {
                        int current = Settings.Global.getInt(app.getContentResolver(),
                                SETTING_ADB_WIFI_ENABLED, 0);
                        if (current == 1) {
                            Log.i(TAG, "WirelessBootJob: wireless debugging already enabled");
                        } else {
                            Settings.Global.putInt(app.getContentResolver(),
                                    SETTING_ADB_WIFI_ENABLED, 1);
                            Log.i(TAG, "WirelessBootJob: requested adb_wifi_enabled=1");
                            Thread.sleep(1500L);
                            int after = Settings.Global.getInt(app.getContentResolver(),
                                    SETTING_ADB_WIFI_ENABLED, 0);
                            if (after == 1) {
                                Log.i(TAG, "WirelessBootJob: wireless debugging enabled");
                            } else {
                                Log.w(TAG, "WirelessBootJob: setting reverted to " + after
                                        + " (network not trusted?)");
                                if (!periodic && attempt < 2) {
                                    reschedule = true;
                                    nextAttempt = attempt + 1;
                                    delayMs = 10000L;
                                }
                            }
                        }
                    }
                } catch (Throwable t) {
                    Log.w(TAG, "WirelessBootJob failed", t);
                } finally {
                    if (reschedule) scheduleImmediate(app, delayMs, nextAttempt);
                    if (handler != null) {
                        handler.post(new Runnable() {
                            @Override
                            public void run() {
                                jobFinished(params, false);
                            }
                        });
                    }
                }
            }
        }, "BatteryCareWirelessBoot");
        thread.start();
        return true;
    }

    private static boolean isWifiConnected(Context context) {
        try {
            WifiManager wm = (WifiManager) context.getSystemService(Context.WIFI_SERVICE);
            if (wm == null || wm.getWifiState() != WifiManager.WIFI_STATE_ENABLED) return false;
            WifiInfo info = wm.getConnectionInfo();
            return info != null && info.getNetworkId() != -1;
        } catch (Throwable t) {
            return false;
        }
    }

    private static boolean waitForWifi(Context context, long timeoutMs)
            throws InterruptedException {
        long deadline = System.currentTimeMillis() + timeoutMs;
        while (true) {
            if (isWifiConnected(context)) return true;
            if (System.currentTimeMillis() >= deadline) return false;
            Thread.sleep(500L);
        }
    }

    @Override
    public boolean onStopJob(JobParameters params) {
        return false;
    }
}
