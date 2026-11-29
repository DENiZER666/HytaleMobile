// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only
package org.hyprism.game;

import android.app.ActivityManager;
import android.content.Context;
import android.content.pm.ConfigurationInfo;
import android.os.Build;
import java.io.File;
import java.util.Arrays;

final class DeviceCompatibility {
    private DeviceCompatibility() {}
    // Match the NDK API used by build.sh, deps.sh and server/build-natives.sh.
    static final int NATIVE_MIN_API = 30;

    static int declaredGles(Context context) {
        ActivityManager manager = context.getSystemService(ActivityManager.class);
        ConfigurationInfo info = manager == null ? null : manager.getDeviceConfigurationInfo();
        return info == null ? 0 : info.reqGlEsVersion;
    }

    static String check(Context context, String language) {
        if (Build.VERSION.SDK_INT < NATIVE_MIN_API)
            return loc(language, "This game build requires Android 11 or later.",
                "Для запуска этой сборки игры необходим Android 11 или новее.",
                "Esta versão do jogo requer Android 11 ou posterior.");
        if (!Arrays.asList(Build.SUPPORTED_ABIS).contains("arm64-v8a"))
            return loc(language, "An ARM64 Android environment is required.",
                "Необходима 64-битная среда Android ARM64.", "É necessário Android ARM64.");
        int gles = declaredGles(context);
        if (gles != 0 && gles < 0x00030002)
            return loc(language, "The device reports less than OpenGL ES 3.2.",
                "Устройство сообщает о поддержке OpenGL ES ниже 3.2.",
                "O dispositivo informa OpenGL ES inferior a 3.2.");
        return null;
    }

    static String report(Context context, String renderer) {
        int gles = declaredGles(context);
        ActivityManager manager = context.getSystemService(ActivityManager.class);
        ActivityManager.MemoryInfo mem = new ActivityManager.MemoryInfo();
        if (manager != null) manager.getMemoryInfo(mem);
        String glesText = gles == 0 ? "unknown" : (gles >> 16) + "." + (gles & 0xffff);
        return "Android API: " + Build.VERSION.SDK_INT + "\n"
            + "ABI: " + String.join(", ", Build.SUPPORTED_ABIS) + "\n"
            + "Declared GLES: " + glesText + "\n"
            + "RAM MiB: " + mem.availMem / 1048576L + " / " + mem.totalMem / 1048576L + "\n"
            + "GPU renderer: " + (renderer == null || renderer.isEmpty() ? "not measured" :
                renderer.substring(0, Math.min(renderer.length(), 150)).replaceAll("[^\\x20-\\x7e]", "?"));
    }

    static void saveReport(Context context, String renderer) {
        try {
            PregenerateActivity.atomicWrite(new File(context.getFilesDir(), "mobile-device-report.txt"),
                report(context, renderer));
        } catch (Exception e) {
            android.util.Log.w("HytaleHost", "Could not write device report", e);
        }
    }

    private static String loc(String lang, String en, String ru, String pt) {
        return "ru".equals(lang) ? ru : "pt".equals(lang) ? pt : en;
    }
}
