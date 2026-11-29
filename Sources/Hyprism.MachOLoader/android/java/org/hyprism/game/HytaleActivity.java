// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

package org.hyprism.game;

import android.content.Intent;
import android.os.Bundle;
import android.os.PowerManager;
import android.util.Log;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.widget.Toast;

import org.libsdl.app.SDLActivity;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;
import java.io.IOException;
import java.nio.file.Files;

/**
 * Hosts the macOS Hytale client, loaded natively by libmain.so. The Hyprism
 * launcher passes the authenticated client arguments in an intent extra.
 */
public class HytaleActivity extends SDLActivity {
    static final String ARGUMENTS_EXTRA = "org.hyprism.game.ARGUMENTS";
    /** The launcher instance to run; libmain.so reads it as HYPRISM_GAME_DIR (default: the files folder). */
    static final String GAME_DIR_EXTRA = "org.hyprism.game.GAME_DIR";
    private boolean batterySaver;
    private GameSettingsPanel settingsPanel;
    private android.widget.TextView performanceHud;
    private final Runnable hudTick = this::updatePerformanceHud;
    private PowerManager thermalManager;
    private boolean thermalCapped, foreground, deviceReported;
    private static native int nativeFrameTime10();
    private final android.os.Handler performanceHandler = new android.os.Handler(android.os.Looper.getMainLooper());
    private final Runnable thermalTick = new Runnable() {
        @Override public void run() {
            if (!foreground || !running) return;
            refreshThermalLimit();
            if (!deviceReported) {
                try {
                    String renderer = GameSettingsPanel.nativeRenderer();
                    if (renderer != null && !renderer.isEmpty()) {
                        DeviceCompatibility.saveReport(HytaleActivity.this, renderer);
                        deviceReported = true;
                    }
                } catch (UnsatisfiedLinkError ignored) { }
            }
            performanceHandler.postDelayed(this, 10000);
        }
    };
    private static native void nativeThermalFrameCap(int fps);
    private PowerManager.OnThermalStatusChangedListener thermalListener;
    private static volatile boolean running;

    /** Whether the game is open, so the world must not be pre-generated now. */
    static boolean isRunning() {
        return running;
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        String gameDir = getIntent() != null ? getIntent().getStringExtra(GAME_DIR_EXTRA) : null;
        try {
            if (gameDir != null)
                android.system.Os.setenv("HYPRISM_GAME_DIR", gameDir, true);
            else
                android.system.Os.unsetenv("HYPRISM_GAME_DIR");
        } catch (android.system.ErrnoException e) {
            Log.w("HytaleHost", "could not pass the game folder: " + e);
        }
        // The phone options come from the in-game panel (GameSettingsPanel).
        GameSettings.snapshot(this);
        batterySaver = GameSettings.batterySaver(this);
        setEnv("HYPRISM_TEXTURE_HALF", GameSettings.halfTextures(this) ? "1" : null);
        setEnv("HYPRISM_SHADOW_DIV", Integer.toString(GameSettings.shadowDivisor(this)));
        setEnv("HYPRISM_SERVER_AOT", GameSettings.lowMemoryMode(this) ? "0" : null);
        setEnv("HYPRISM_SWAP_INTERVAL", null);
        int limit = GameSettings.frameLimit(this);
        setEnv("HYPRISM_FRAME_LIMIT", !batterySaver && limit > 0 ? Integer.toString(limit) : null);
        recordLaunchPhase("host_initializing");
        clearLeftoverPregeneration();
        super.onCreate(savedInstanceState);
        running = true;
        recordLaunchPhase("host_started");
        // Draw under the camera cutout instead of leaving a black bar.
        getWindow().getAttributes().layoutInDisplayCutoutMode =
            WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        getWindow().setDecorFitsSystemWindows(false);
        tunePerformance();
        installServerLauncher();

        // On-screen gamepad over the game; the saved on/off state is restored
        // once the client has had time to initialise SDL.
        GamepadOverlay gamepad = new GamepadOverlay(this);
        addContentView(gamepad, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        gamepad.postDelayed(gamepad::restore, 15000);

        // The settings panel sits above the controls; the gear in their top bar opens it.
        settingsPanel = new GameSettingsPanel(this, gamepad);
        addContentView(settingsPanel, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        gamepad.setOnOpenSettings(settingsPanel::show);
        createPerformanceHud();
    }

    private void recordLaunchPhase(String phase) {
        try {
            PregenerateActivity.atomicWrite(new File(getFilesDir(), "mobile-launch-phase"),
                phase + "\n" + System.currentTimeMillis());
        } catch (Exception e) {
            Log.w("HytaleHost", "Could not record launch stage", e);
        }
    }

    private void createPerformanceHud() {
        performanceHud = new android.widget.TextView(this);
        performanceHud.setTextColor(0xFFFFFFFF);
        performanceHud.setTextSize(12);
        performanceHud.setBackgroundColor(0xB0181B20);
        performanceHud.setPadding(12, 6, 12, 6);
        performanceHud.setClickable(false);
        performanceHud.setFocusable(false);
        android.widget.FrameLayout.LayoutParams params = new android.widget.FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT,
            android.view.Gravity.TOP | android.view.Gravity.END);
        params.topMargin = 8;
        params.rightMargin = 12;
        addContentView(performanceHud, params);
        refreshPerformanceHud();
    }

    void refreshPerformanceHud() {
        if (performanceHud == null) return;
        performanceHud.removeCallbacks(hudTick);
        boolean show = GameSettings.showPerformanceHud(this);
        performanceHud.setVisibility(show ? android.view.View.VISIBLE : android.view.View.GONE);
        if (show && foreground) performanceHud.post(hudTick);
    }

    private void updatePerformanceHud() {
        if (performanceHud == null || !GameSettings.showPerformanceHud(this) || !running || !foreground) return;
        int fps = 0;
        try { fps = GameSettingsPanel.nativeFps10(); }
        catch (UnsatisfiedLinkError ignored) { }
        String value = fps > 0 ? String.format(java.util.Locale.ROOT, "%.1f FPS", fps / 10f) : "— FPS";
        try {
            int frame = nativeFrameTime10();
            if (frame > 0) value += String.format(java.util.Locale.ROOT, "  ·  %.1f ms", frame / 10f);
        } catch (UnsatisfiedLinkError ignored) { }
        android.app.ActivityManager manager = getSystemService(android.app.ActivityManager.class);
        if (manager != null) {
            android.app.ActivityManager.MemoryInfo memory = new android.app.ActivityManager.MemoryInfo();
            manager.getMemoryInfo(memory);
            value += String.format(java.util.Locale.ROOT, "  ·  RAM %.1f GB", memory.availMem / 1073741824.0);
        }
        if (android.os.Build.VERSION.SDK_INT >= 29 && thermalManager != null) {
            int thermal = thermalManager.getCurrentThermalStatus();
            value += "  ·  " + ("ru".equals(getResources().getConfiguration().getLocales().get(0).getLanguage()) ? "Нагрев " : "Thermal ") + thermal + "/6";
        }
        if (!value.contentEquals(performanceHud.getText())) performanceHud.setText(value);
        performanceHud.postDelayed(hudTick, 2000);
    }

    /** 
     * Restarts the game, to apply the options that are read at start. RestartActivity (another process)
     * stops the world server so it saves, ends this process and starts SetupActivity again with the same
     * extras, which carry the account's session.
     */
    void restartGame() {
        Intent next = new Intent(this, SetupActivity.class);
        if (getIntent() != null && getIntent().getExtras() != null)
            next.putExtras(getIntent().getExtras());
        next.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK);
        Intent restart = new Intent(this, RestartActivity.class);
        restart.putExtra(RestartActivity.PID_EXTRA, android.os.Process.myPid());
        restart.putExtra(RestartActivity.NEXT_EXTRA, next);
        restart.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(restart);
    }

    @Override
    public void onBackPressed() {
        if (settingsPanel != null && settingsPanel.isOpen()) {
            settingsPanel.hide();
            return;
        }
        super.onBackPressed();
    }

    /**
     * Keeps the phone out of the slow paths that were measured on a Galaxy S23: the battery saver
     * pinned the GPU at 220 MHz (out of 719) and cut the average frame rate by about a third, and a
     * hot SoC throttles it further. Nothing here changes what the game draws.
     */
    private void tunePerformance() {
        // Ask the vendor firmware for clocks it can hold, instead of short boosts that end in throttling.
        try {
            getWindow().setSustainedPerformanceMode(true);
        } catch (RuntimeException e) {
            Log.w("HytaleHost", "sustained performance mode unavailable: " + e);
        }
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        // A steady 60 Hz beats a 120 Hz panel that drops to 45 under load. HYPRISM_REFRESH=0 leaves it to the system.
        float hz = GameSettings.frameLimit(this);
        if (hz > 0 && hz < 60) hz = 60;
        try {
            String value = envValue("HYPRISM_REFRESH");
            if (value != null)
                hz = Float.parseFloat(value.trim());
        } catch (NumberFormatException e) {
            Log.w("HytaleHost", "ignoring a bad HYPRISM_REFRESH: " + e.getMessage());
        }
        if (!Float.isFinite(hz) || hz < 0 || hz > 240) hz = 0;
        if (batterySaver)
            applyBatterySaver();
        else {
            WindowManager.LayoutParams attributes = getWindow().getAttributes();
            attributes.preferredRefreshRate = hz;
            getWindow().setAttributes(attributes);
        }

        PowerManager power = getSystemService(PowerManager.class);
        if (power == null)
            return;
        if (power.isPowerSaveMode())
            Toast.makeText(this, "Battery saver is on: Hytale will run much slower. Turn it off for smooth play.",
                Toast.LENGTH_LONG).show();
        if (android.os.Build.VERSION.SDK_INT < 29)
            return;
        thermalManager = power;
        thermalListener = status -> {
            Log.i("HytaleHost", "thermal status " + status);
            applyThermalLimit(status);
        };
        power.addThermalStatusListener(getMainExecutor(), thermalListener);
        refreshThermalLimit();
    }

    void refreshThermalLimit() {
        if (android.os.Build.VERSION.SDK_INT >= 29 && thermalManager != null)
            applyThermalLimit(thermalManager.getCurrentThermalStatus());
    }

    private void applyThermalLimit(int status) {
        boolean next = GameSettings.thermalLimit(this) &&
            (status >= PowerManager.THERMAL_STATUS_SEVERE || (thermalCapped && status > PowerManager.THERMAL_STATUS_LIGHT));
        try { nativeThermalFrameCap(next ? 30 : 0); }
        catch (UnsatisfiedLinkError ignored) { return; }
        if (next && !thermalCapped) {
            Toast.makeText(this, "Thermal limit: 30 FPS maximum", Toast.LENGTH_SHORT).show();
        }
        thermalCapped = next;
    }

    /**
     * Battery mode: a display mode between 40 and 50 Hz when the panel has one (VSync then paces the
     * game there, smoothly), otherwise every other refresh of a 60 Hz mode, 30 FPS.
     */
    private void applyBatterySaver() {
        android.view.Display display = getWindowManager().getDefaultDisplay();
        android.view.Display.Mode current = display.getMode();
        android.view.Display.Mode best = null, sixty = null;
        for (android.view.Display.Mode mode : display.getSupportedModes()) {
            if (mode.getPhysicalWidth() != current.getPhysicalWidth() || mode.getPhysicalHeight() != current.getPhysicalHeight())
                continue;
            float rate = mode.getRefreshRate();
            if (rate >= 40 && rate <= 50 && (best == null || rate < best.getRefreshRate()))
                best = mode;
            if (Math.abs(rate - 60) < 1)
                sixty = mode;
        }
        WindowManager.LayoutParams attributes = getWindow().getAttributes();
        if (best != null) {
            attributes.preferredDisplayModeId = best.getModeId();
            Log.i("HytaleHost", "battery mode: display at " + best.getRefreshRate() + " Hz");
        } else {
            if (sixty != null)
                attributes.preferredDisplayModeId = sixty.getModeId();
            attributes.preferredRefreshRate = 60f;
            setEnv("HYPRISM_SWAP_INTERVAL", "2");
            Log.i("HytaleHost", "battery mode: 30 FPS (no display mode near 45 Hz)");
        }
        getWindow().setAttributes(attributes);
    }

    private static void setEnv(String name, String value) {
        try {
            if (value != null)
                android.system.Os.setenv(name, value, true);
            else
                android.system.Os.unsetenv(name);
        } catch (android.system.ErrnoException e) {
            Log.w("HytaleHost", "could not set " + name + ": " + e);
        }
    }

    /** Brings files/java up to date when the game is opened without SetupActivity (adb, old shortcuts). */
    private void installServerLauncher() {
        new ServerSetup(this, message -> { }).installServerLauncher();
    }

    @Override
    protected void onResume() {
        super.onResume();
        foreground = true;
        refreshPerformanceHud();
        performanceHandler.removeCallbacks(thermalTick);
        performanceHandler.post(thermalTick);
    }

    @Override
    protected void onPause() {
        foreground = false;
        performanceHandler.removeCallbacks(thermalTick);
        if (performanceHud != null) performanceHud.removeCallbacks(hudTick);
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        running = false;
        foreground = false;
        performanceHandler.removeCallbacks(thermalTick);
        if (performanceHud != null) performanceHud.removeCallbacks(hudTick);
        if (android.os.Build.VERSION.SDK_INT >= 29 && thermalManager != null && thermalListener != null)
            thermalManager.removeThermalStatusListener(thermalListener);
        super.onDestroy();
    }

    /**
     * PregenerateActivity sets ChunkConfig.PregenerateRegion only while it runs; if it was killed, the
     * region would stay and the server would generate it during play. Remove any that was left.
     */
    private void clearLeftoverPregeneration() {
        String dir = getIntent() == null ? null : getIntent().getStringExtra(GAME_DIR_EXTRA);
        File root = dir == null ? getExternalFilesDir(null) : new File(dir);
        if (root == null) return;
        File[] saves = new File(root, "UserData/Saves").listFiles();
        if (saves == null)
            return;
        for (File save : saves) {
            File config = new File(save, "universe/worlds/default/config.json");
            try {
                if (!config.isFile())
                    continue;
                PregenerateActivity.restoreOwnedRegion(config);
            } catch (Exception e) {
                Log.w("HytaleHost", "could not check " + config + ": " + e);
            }
        }
    }

    /** Reads NAME=value from the same env.txt the native loader reads, or null when it is absent. */
    private String envValue(String name) {
        File file = new File(getExternalFilesDir(null), "env.txt");
        try (BufferedReader reader = new BufferedReader(new FileReader(file))) {
            String line;
            while ((line = reader.readLine()) != null)
                if (line.startsWith(name + "="))
                    return line.substring(name.length() + 1);
        } catch (java.io.IOException e) {
            // No env.txt: use the default.
        }
        return null;
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus)
            hideSystemBars();
    }

    // The status and navigation bars come back for a moment on a swipe from the edge.
    private void hideSystemBars() {
        WindowInsetsController controller = getWindow().getInsetsController();
        if (controller == null)
            return;
        controller.hide(WindowInsets.Type.systemBars());
        controller.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
    }

    @Override
    protected String[] getLibraries() {
        return new String[] { "SDL3", "main" };
    }

    @Override
    protected String[] getArguments() {
        String[] arguments = getIntent() != null ? getIntent().getStringArrayExtra(ARGUMENTS_EXTRA) : null;
        return arguments != null ? arguments : new String[0];
    }
}
