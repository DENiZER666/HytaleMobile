// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

package org.hyprism.game;

import android.content.Context;
import android.content.SharedPreferences;

/**
 * The phone options of the game, kept in the game's own process and changed from the in-game panel
 * (GameSettingsPanel). Resolution, battery mode and lighter textures are read when the game starts,
 * so changing them asks for a restart; the control size and the pre-generation apply at once.
 */
final class GameSettings {
    /** The 3D view heights the panel offers; 0 keeps the game's own render scale. */
    static final int[] RESOLUTIONS = { 0, 540, 480, 360, 240 };

    static final int[] FRAME_LIMITS = { 0, 30, 45, 60, 90, 120 };
    static final int[] SHADOW_DIVISORS = { 1, 2, 4 };
    private static int startedHeight = -1, startedFrameLimit, startedShadowDivisor;
    private static boolean startedBattery, startedHalf, startedLowMemory;

    private GameSettings() {
    }

    private static SharedPreferences prefs(Context c) {
        return c.getApplicationContext().getSharedPreferences("game-settings", Context.MODE_PRIVATE);
    }

    static int renderHeight(Context c) {
        int value = prefs(c).getInt("renderHeight", 0);
        for (int height : RESOLUTIONS)
            if (height == value) return value;
        return 0;
    }

    static int frameLimit(Context c) {
        int value = prefs(c).getInt("frameLimit", 60);
        for (int limit : FRAME_LIMITS)
            if (limit == value) return value;
        return 60;
    }

    static void setFrameLimit(Context c, int value) {
        for (int limit : FRAME_LIMITS)
            if (limit == value) {
                prefs(c).edit().putInt("frameLimit", value).apply();
                return;
            }
    }

    static int shadowDivisor(Context c) {
        int value = prefs(c).getInt("shadowDivisor", 2);
        for (int divisor : SHADOW_DIVISORS)
            if (divisor == value) return value;
        return 2;
    }

    static void setShadowDivisor(Context c, int value) {
        for (int divisor : SHADOW_DIVISORS)
            if (divisor == value) {
                prefs(c).edit().putInt("shadowDivisor", value).apply();
                return;
            }
    }

    static void applyGraphicsCompatibility(Context c) {
        prefs(c).edit().putBoolean("halfTextures", false).putInt("shadowDivisor", 1)
            .putInt("renderHeight", 360).putInt("frameLimit", 30)
            .putBoolean("batterySaver", false).apply();
    }

    static boolean lowMemoryMode(Context c) { return prefs(c).getBoolean("lowMemoryMode", false); }
    static void setLowMemoryMode(Context c, boolean on) { prefs(c).edit().putBoolean("lowMemoryMode", on).apply(); }
    static boolean thermalLimit(Context c) { return prefs(c).getBoolean("thermalLimit", true); }
    static void setThermalLimit(Context c, boolean on) { prefs(c).edit().putBoolean("thermalLimit", on).apply(); }

    static boolean batterySaver(Context c) {
        return prefs(c).getBoolean("batterySaver", false);
    }

    static boolean halfTextures(Context c) {
        return prefs(c).getBoolean("halfTextures", false);
    }

    static boolean pregenerate(Context c) {
        return prefs(c).getBoolean("pregenerate", true);
    }

    /** Bedrock-style touch: a tap anywhere uses or places at the crosshair, holding breaks or attacks. */
    static boolean touchAim(Context c) {
        return prefs(c).getBoolean("touchAim", false);
    }

    /** Scale of the touch controls, 0.6 to 1.6. */
    static float controlSize(Context c) {
        return Math.max(0.6f, Math.min(1.6f, prefs(c).getFloat("controlSize", 1f)));
    }

    static int cameraSensitivity(Context c) {
        return Math.max(25, Math.min(200, prefs(c).getInt("cameraSensitivity", 100)));
    }

    static int stickDeadzone(Context c) {
        return Math.max(0, Math.min(30, prefs(c).getInt("stickDeadzone", 0)));
    }

    static boolean showPerformanceHud(Context c) { return prefs(c).getBoolean("performanceHud", false); }
    static void setShowPerformanceHud(Context c, boolean on) { prefs(c).edit().putBoolean("performanceHud", on).apply(); }
    static boolean leftHanded(Context c) { return prefs(c).getBoolean("leftHanded", false); }
    static void setLeftHanded(Context c, boolean on) { prefs(c).edit().putBoolean("leftHanded", on).apply(); }
    static boolean haptics(Context c) { return prefs(c).getBoolean("haptics", true); }
    static void setHaptics(Context c, boolean on) { prefs(c).edit().putBoolean("haptics", on).apply(); }

    static boolean invertCameraY(Context c) {
        return prefs(c).getBoolean("invertCameraY", false);
    }

    static void setCameraSensitivity(Context c, int value) {
        prefs(c).edit().putInt("cameraSensitivity", Math.max(25, Math.min(200, value))).apply();
    }

    static void setStickDeadzone(Context c, int value) {
        prefs(c).edit().putInt("stickDeadzone", Math.max(0, Math.min(30, value))).apply();
    }

    static void setInvertCameraY(Context c, boolean value) {
        prefs(c).edit().putBoolean("invertCameraY", value).apply();
    }

    static void resetTouchTuning(Context c) {
        prefs(c).edit().remove("cameraSensitivity").remove("stickDeadzone").remove("invertCameraY").apply();
    }

    static void applyRecoveryProfile(Context c) {
        // Only phone preferences; do not remove game files, worlds, profiles or mods.
        if (!prefs(c).edit().putInt("renderHeight", 360).putInt("frameLimit", 30)
            .putBoolean("batterySaver", false).putBoolean("halfTextures", false).putInt("shadowDivisor", 1)
            .putBoolean("pregenerate", false).commit())
            throw new IllegalStateException("Could not save recovery settings");
    }

    static void setRenderHeight(Context c, int height) {
        for (int allowed : RESOLUTIONS)
            if (allowed == height) {
                prefs(c).edit().putInt("renderHeight", height).apply();
                return;
            }
    }

    static void setBatterySaver(Context c, boolean on) {
        prefs(c).edit().putBoolean("batterySaver", on).apply();
    }

    static void setHalfTextures(Context c, boolean on) {
        prefs(c).edit().putBoolean("halfTextures", on).apply();
    }

    static void setPregenerate(Context c, boolean on) {
        prefs(c).edit().putBoolean("pregenerate", on).apply();
    }

    static void setTouchAim(Context c, boolean on) {
        prefs(c).edit().putBoolean("touchAim", on).apply();
    }

    static void setControlSize(Context c, float size) {
        prefs(c).edit().putFloat("controlSize", size).apply();
    }

    /** Remembers what this run of the game started with, to tell later whether a restart is needed. */
    static void snapshot(Context c) {
        startedHeight = renderHeight(c);
        startedFrameLimit = frameLimit(c);
        startedShadowDivisor = shadowDivisor(c);
        startedLowMemory = lowMemoryMode(c);
        startedBattery = batterySaver(c);
        startedHalf = halfTextures(c);
    }

    static boolean restartNeeded(Context c) {
        return startedHeight >= 0
            && (renderHeight(c) != startedHeight || batterySaver(c) != startedBattery
                || halfTextures(c) != startedHalf || frameLimit(c) != startedFrameLimit
                || shadowDivisor(c) != startedShadowDivisor || lowMemoryMode(c) != startedLowMemory);
    }
}
