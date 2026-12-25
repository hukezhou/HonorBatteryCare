package com.batterycare.findphone;

import android.app.Activity;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CameraManager;
import android.media.AudioAttributes;
import android.media.AudioManager;
import android.media.MediaPlayer;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

/**
 * BatteryCare 找手机辅助界面：循环响铃、后置闪光灯闪烁并循环变换屏幕颜色。
 * 仅在点击“找手机”时由 ADB 显式启动；停止广播、点按屏幕或 60 秒超时后退出。
 */
public class FindPhoneActivity extends Activity {
    private static final String TAG = "BatteryCareFindPhone";
    private static final String ACTION_STOP = "com.batterycare.findphone.ACTION_STOP";
    private static final long AUTO_STOP_MS = 60000L;
    private static final long TORCH_INTERVAL_MS = 300L;
    private static final long COLOR_INTERVAL_MS = 450L;

    private static final int[] COLORS = {
            0xFFE53935, // red
            0xFF43A047, // green
            0xFF1E88E5, // blue
            0xFFFDD835, // yellow
            0xFF8E24AA, // purple
            0xFFFFFFFF  // white
    };

    private final Handler handler = new Handler(Looper.getMainLooper());
    private FrameLayout root;
    private TextView titleView;
    private TextView hintView;

    private boolean active = false;
    private int colorIndex = 0;
    private boolean receiverRegistered = false;
    private String runId = "";

    private CameraManager cameraManager;
    private String torchCameraId;
    private boolean torchOn = false;

    private MediaPlayer mediaPlayer;
    private AudioManager audioManager;
    private int savedAlarmVolume = -1;
    private boolean alarmVolumeChanged = false;

    private final BroadcastReceiver stopReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (intent != null && ACTION_STOP.equals(intent.getAction())) {
                stopAndFinish("pc stop");
            }
        }
    };

    private final Runnable colorRunnable = new Runnable() {
        @Override
        public void run() {
            if (!active) return;
            colorIndex = (colorIndex + 1) % COLORS.length;
            applyColor();
            handler.postDelayed(this, COLOR_INTERVAL_MS);
        }
    };

    private final Runnable torchRunnable = new Runnable() {
        @Override
        public void run() {
            if (!active || torchCameraId == null || cameraManager == null) return;
            boolean next = !torchOn;
            try {
                cameraManager.setTorchMode(torchCameraId, next);
                torchOn = next;
                Log.d(TAG, "torch " + (torchOn ? "on" : "off"));
            } catch (Exception e) {
                Log.w(TAG, "torch toggle failed: " + e);
                torchOn = false;
                torchCameraId = null;
                return;
            }
            handler.postDelayed(this, TORCH_INTERVAL_MS);
        }
    };

    private final Runnable autoStopRunnable = new Runnable() {
        @Override
        public void run() {
            stopAndFinish("timeout");
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        String action = getIntent() != null ? getIntent().getStringExtra("action") : null;
        if ("stop".equals(action)) {
            finish();
            return;
        }
        String run = getIntent() != null ? getIntent().getStringExtra("run") : null;
        if (run != null) runId = run;

        registerStopReceiver();
        applyWindowFlags();
        buildUi();
        startFindPhone();
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        String action = intent != null ? intent.getStringExtra("action") : null;
        String run = intent != null ? intent.getStringExtra("run") : null;
        if (run != null) runId = run;
        if ("stop".equals(action)) {
            stopAndFinish("pc stop intent");
            return;
        }
        if (!active) startFindPhone();
    }

    @Override
    protected void onStop() {
        super.onStop();
        if (active) stopFindPhone("activity stopped");
        if (!isFinishing()) finish();
    }

    @Override
    protected void onDestroy() {
        stopFindPhone("destroy");
        unregisterStopReceiver();
        handler.removeCallbacksAndMessages(null);
        super.onDestroy();
    }

    private void registerStopReceiver() {
        if (receiverRegistered) return;
        try {
            IntentFilter filter = new IntentFilter(ACTION_STOP);
            if (Build.VERSION.SDK_INT >= 33) {
                registerReceiver(stopReceiver, filter, Context.RECEIVER_EXPORTED);
            } else {
                registerReceiver(stopReceiver, filter);
            }
            receiverRegistered = true;
        } catch (Exception e) {
            Log.w(TAG, "register stop receiver failed: " + e);
        }
    }

    private void unregisterStopReceiver() {
        if (!receiverRegistered) return;
        try {
            unregisterReceiver(stopReceiver);
        } catch (Exception ignored) {
        }
        receiverRegistered = false;
    }

    private void applyWindowFlags() {
        Window window = getWindow();
        if (window == null) return;
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        if (Build.VERSION.SDK_INT >= 27) {
            setShowWhenLocked(true);
            setTurnScreenOn(true);
        } else {
            window.addFlags(WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
                    | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        }
        try {
            WindowManager.LayoutParams lp = window.getAttributes();
            lp.screenBrightness = 1.0f;
            window.setAttributes(lp);
        } catch (Exception e) {
            Log.w(TAG, "set brightness failed: " + e);
        }
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private void buildUi() {
        root = new FrameLayout(this);
        root.setBackgroundColor(COLORS[0]);
        root.setClickable(true);
        root.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                stopAndFinish("screen tap");
            }
        });

        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER);
        root.addView(box, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT));

        titleView = new TextView(this);
        titleView.setText("正在找手机");
        titleView.setTextSize(36);
        titleView.setGravity(Gravity.CENTER);
        titleView.setShadowLayer(8f, 0f, 0f, Color.BLACK);
        box.addView(titleView, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT));

        hintView = new TextView(this);
        hintView.setText("手机正在响铃，闪光灯闪烁\n点按屏幕任意位置停止\n60 秒后自动停止");
        hintView.setTextSize(18);
        hintView.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams hintLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT);
        hintLp.topMargin = dp(18);
        box.addView(hintView, hintLp);

        Button stopButton = new Button(this);
        stopButton.setText("停止找手机");
        stopButton.setTextSize(20);
        stopButton.setTextColor(Color.WHITE);
        stopButton.setAllCaps(false);
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(0xCC000000);
        bg.setCornerRadius(dp(28));
        bg.setStroke(dp(2), Color.WHITE);
        stopButton.setBackground(bg);
        stopButton.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                stopAndFinish("stop button");
            }
        });
        LinearLayout.LayoutParams btnLp = new LinearLayout.LayoutParams(dp(220), dp(58));
        btnLp.topMargin = dp(36);
        btnLp.gravity = Gravity.CENTER_HORIZONTAL;
        box.addView(stopButton, btnLp);

        setContentView(root);
        applyColor();
    }

    private void applyColor() {
        if (root == null) return;
        root.setBackgroundColor(COLORS[colorIndex]);
        boolean light = colorIndex == 3 || colorIndex == 5;
        if (titleView != null) {
            titleView.setTextColor(light ? Color.BLACK : Color.WHITE);
            titleView.setShadowLayer(8f, 0f, 0f, light ? Color.WHITE : Color.BLACK);
        }
        if (hintView != null) {
            hintView.setTextColor(light ? 0xCC000000 : 0xE6FFFFFF);
        }
    }

    private void startFindPhone() {
        if (active) return;
        active = true;
        colorIndex = 0;
        applyColor();
        startSound();
        initTorch();
        handler.postDelayed(colorRunnable, COLOR_INTERVAL_MS);
        handler.postDelayed(torchRunnable, TORCH_INTERVAL_MS);
        handler.postDelayed(autoStopRunnable, AUTO_STOP_MS);
        Log.i(TAG, "find phone started run=" + runId);
    }

    private void startSound() {
        try {
            audioManager = (AudioManager) getSystemService(Context.AUDIO_SERVICE);
            int max = 0;
            if (audioManager != null) {
                savedAlarmVolume = audioManager.getStreamVolume(AudioManager.STREAM_ALARM);
                max = audioManager.getStreamMaxVolume(AudioManager.STREAM_ALARM);
                if (max > 0 && savedAlarmVolume >= 0 && savedAlarmVolume < max) {
                    audioManager.setStreamVolume(AudioManager.STREAM_ALARM, max, 0);
                    alarmVolumeChanged = true;
                }
            }
            AudioAttributes attrs = new AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_ALARM)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                    .build();
            mediaPlayer = MediaPlayer.create(this, R.raw.findphone_siren, attrs, 0);
            if (mediaPlayer != null) {
                mediaPlayer.setLooping(true);
                mediaPlayer.start();
                Log.i(TAG, "sound started, alarmVolume=" + savedAlarmVolume
                        + " max=" + max + " raised=" + alarmVolumeChanged);
            } else {
                Log.w(TAG, "sound create failed");
            }
        } catch (Exception e) {
            Log.w(TAG, "sound failed: " + e);
        }
    }

    private void initTorch() {
        try {
            cameraManager = (CameraManager) getSystemService(Context.CAMERA_SERVICE);
            if (cameraManager == null) return;
            for (String id : cameraManager.getCameraIdList()) {
                CameraCharacteristics cc = cameraManager.getCameraCharacteristics(id);
                Boolean flash = cc.get(CameraCharacteristics.FLASH_INFO_AVAILABLE);
                if (!Boolean.TRUE.equals(flash)) continue;
                Integer facing = cc.get(CameraCharacteristics.LENS_FACING);
                boolean back = facing != null
                        && facing == CameraCharacteristics.LENS_FACING_BACK;
                if (torchCameraId == null || back) {
                    torchCameraId = id;
                    if (back) break;
                }
            }
            if (torchCameraId != null) {
                Log.i(TAG, "torch camera " + torchCameraId);
            } else {
                Log.w(TAG, "no flash camera found");
            }
        } catch (Exception e) {
            Log.w(TAG, "torch init failed: " + e);
            torchCameraId = null;
        }
    }

    private void stopFindPhone(String reason) {
        if (!active) return;
        active = false;
        handler.removeCallbacks(colorRunnable);
        handler.removeCallbacks(torchRunnable);
        handler.removeCallbacks(autoStopRunnable);

        if (torchCameraId != null && cameraManager != null) {
            try {
                cameraManager.setTorchMode(torchCameraId, false);
            } catch (Exception e) {
                Log.w(TAG, "torch off failed: " + e);
            }
        }
        torchOn = false;

        if (mediaPlayer != null) {
            try {
                if (mediaPlayer.isPlaying()) mediaPlayer.stop();
            } catch (Exception ignored) {
            }
            try {
                mediaPlayer.release();
            } catch (Exception ignored) {
            }
            mediaPlayer = null;
        }

        if (audioManager != null && alarmVolumeChanged && savedAlarmVolume >= 0) {
            try {
                audioManager.setStreamVolume(AudioManager.STREAM_ALARM, savedAlarmVolume, 0);
                Log.i(TAG, "alarm volume restored=" + savedAlarmVolume
                        + " current=" + audioManager.getStreamVolume(AudioManager.STREAM_ALARM));
            } catch (Exception e) {
                Log.w(TAG, "restore alarm volume failed: " + e);
            }
            alarmVolumeChanged = false;
        }
        Log.i(TAG, "find phone stopped run=" + runId + " reason=" + reason);
    }

    private void stopAndFinish(String reason) {
        stopFindPhone(reason);
        finish();
    }
}
