// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

package org.hyprism.game;

import android.app.Activity;
import android.content.Intent;
import android.graphics.Color;
import android.os.Bundle;
import android.util.Log;
import android.view.Gravity;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;

/**
 * The launcher's Play button lands here, in the game's process: it prepares the world server (see
 * {@link ServerSetup}), which takes a moment only after the app or the game was updated, and then
 * opens {@link HytaleActivity} with the launcher's arguments.
 */
public class SetupActivity extends Activity {
    private TextView status;
    private java.io.File instanceDirectory;
    private static final java.util.concurrent.atomic.AtomicBoolean PREPARING = new java.util.concurrent.atomic.AtomicBoolean();

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setGravity(Gravity.CENTER);
        layout.setBackgroundColor(Color.rgb(16, 18, 24));
        ProgressBar spinner = new ProgressBar(this);
        layout.addView(spinner);
        status = new TextView(this);
        status.setTextColor(Color.rgb(220, 224, 232));
        status.setTextSize(16);
        status.setGravity(Gravity.CENTER);
        status.setPadding(48, 32, 48, 0);
        status.setText(loc("Preparing game…", "Подготовка игры…", "Preparando o jogo…"));
        layout.addView(status);
        setContentView(layout);
        hideSystemBars();

        String language = getResources().getConfiguration().getLocales().get(0).getLanguage();
        String incompatible = DeviceCompatibility.check(this, language);
        if (incompatible != null) {
            spinner.setVisibility(ProgressBar.GONE);
            status.setText(incompatible);
            writePhase("device_incompatible");
            return;
        }
        String gameDir = getIntent() != null ? getIntent().getStringExtra(HytaleActivity.GAME_DIR_EXTRA) : null;
        instanceDirectory = gameDir == null ? getExternalFilesDir(null) : new java.io.File(gameDir);
        if (instanceDirectory == null || !instanceDirectory.isDirectory()) {
            spinner.setVisibility(ProgressBar.GONE);
            status.setText(loc("Game folder unavailable.", "Папка игры недоступна.", "Pasta do jogo indisponível."));
            writePhase("storage_unavailable");
            return;
        }
        if (HytaleActivity.isRunning() || PregenerateActivity.isPreparing() || PREPARING.get()) {
            spinner.setVisibility(ProgressBar.GONE);
            status.setText(loc("Game or world preparation is already active.", "Игра или подготовка мира уже запущена.", "Jogo ou preparação já em execução."));
            return;
        }
        ServerSetup setup = new ServerSetup(this, message -> runOnUiThread(() -> status.setText(message)), gameDir);
        if (!setup.client().isFile()) {
            spinner.setVisibility(ProgressBar.GONE);
            writePhase("client_missing");
            status.setText(loc("Hytale is not installed. Open the launcher and install it.",
                "Hytale не установлена. Откройте лаунчер и установите игру.",
                "O Hytale ainda não está instalado. Abra o launcher e toque em Instalar."));
            return;
        }
        if (!PREPARING.compareAndSet(false, true)) {
            spinner.setVisibility(ProgressBar.GONE);
            status.setText(loc("Preparation is already active.", "Подготовка уже выполняется.", "Preparação já em execução."));
            return;
        }
        Thread worker = new Thread(() -> {
            try {
                writePhase("preparing_server");
                DeviceCompatibility.saveReport(this, null);
                java.io.File recovery = new java.io.File(getFilesDir(), "mobile-recovery-next");
                if (recovery.isFile()) {
                    GameSettings.applyRecoveryProfile(this);
                    if (!recovery.delete()) Log.w("HytaleSetup", "Could not clear recovery request");
                }
                setup.run();
                applyRenderHeight();
                writePhase("server_prepared");
                java.io.File world = worldToPregenerate();
                runOnUiThread(() -> {
                    try {
                        if (isFinishing() || isDestroyed()) return;
                        if (world != null)
                            pregenerate(world);
                        else
                            startGame();
                    } finally {
                        PREPARING.set(false);
                    }
                });
            } catch (Exception e) {
                PREPARING.set(false);
                writePhase("setup_failed");
                Log.e("HytaleSetup", "setup failed", e);
                runOnUiThread(() -> {
                    spinner.setVisibility(ProgressBar.GONE);
                    status.setText(loc("Could not prepare the local server.", "Не удалось подготовить локальный сервер.",
                        "Não foi possível preparar o servidor do jogo:") + "\n" + e.getMessage());
                });
            }
        }, "HytaleSetup");
        try { worker.start(); }
        catch (RuntimeException e) {
            PREPARING.set(false);
            writePhase("setup_failed");
            spinner.setVisibility(ProgressBar.GONE);
            status.setText(loc("Could not start preparation.", "Не удалось запустить подготовку.", "Não foi possível iniciar a preparação."));
        }
    }

    /** The height the 3D view is drawn at comes from the in-game panel (0: the game's own render scale). */
    private static final java.util.regex.Pattern RENDER_SCALE =
        java.util.regex.Pattern.compile("(\"RenderScale\"\\s*:\\s*)(\\d+)");

    /**
     * Sets the game's RenderScale so its 3D view is drawn at the chosen height (the game takes values
     * below the 50% its menu offers), keeping the player's own value to put back when the launcher
     * setting returns to the game's.
     */
    private void applyRenderHeight() {
        int height = GameSettings.renderHeight(this);
        java.io.File settings = new java.io.File(instanceDirectory, "UserData/Settings.json");
        java.io.File saved = new java.io.File(instanceDirectory, "UserData/.hyprism-renderscale.player");
        try {
            if (!settings.isFile())
                return;
            String json = new String(java.nio.file.Files.readAllBytes(settings.toPath()), java.nio.charset.StandardCharsets.UTF_8);
            java.util.regex.Matcher m = RENDER_SCALE.matcher(json);
            if (!m.find())
                return;
            int current = Integer.parseInt(m.group(2));
            int wanted;
            if (height > 0) {
                android.graphics.Point size = new android.graphics.Point();
                getWindowManager().getDefaultDisplay().getRealSize(size);
                int screen = Math.min(size.x, size.y);
                wanted = Math.max(10, Math.min(100, Math.round(100f * height / screen)));
                if (!saved.exists())
                    java.nio.file.Files.write(saved.toPath(), String.valueOf(current).getBytes());
            } else if (saved.exists()) {
                wanted = Integer.parseInt(new String(java.nio.file.Files.readAllBytes(saved.toPath())).trim());
            } else {
                return;
            }
            if (wanted == current) {
                if (height == 0) java.nio.file.Files.deleteIfExists(saved.toPath());
                return;
            }
            json = m.replaceFirst(java.util.regex.Matcher.quoteReplacement(m.group(1) + wanted));
            PregenerateActivity.atomicWrite(settings, json);
            if (height == 0) java.nio.file.Files.deleteIfExists(saved.toPath());
            Log.i("HytaleSetup", "render scale " + current + "% -> " + wanted + "%");
        } catch (Exception e) {
            Log.w("HytaleSetup", "could not set the render scale: " + e);
        }
    }

    /**
     * A world created since the setting was on that has not been pre-generated (or skipped). The first
     * time, every existing world is marked done: only new worlds are pre-generated.
     */
    private java.io.File worldToPregenerate() {
        if (!GameSettings.pregenerate(this))
            return null;
        java.io.File[] saves = new java.io.File(instanceDirectory, "UserData/Saves").listFiles();
        if (saves == null)
            return null;
        java.io.File baseline = new java.io.File(instanceDirectory, "UserData/.hyprism-pregenerate.baseline");
        boolean first = !baseline.exists();
        java.io.File pick = null;
        for (java.io.File save : saves) {
            boolean played = new java.io.File(save, "universe/worlds/default/config.json").isFile()
                && new java.io.File(save, "universe/players").isDirectory();
            if (!played || new java.io.File(save, PregenerateActivity.MARKER).exists())
                continue;
            if (first)
                PregenerateActivity.mark(save);
            else if (pick == null || save.lastModified() > pick.lastModified())
                pick = save;
        }
        if (first)
            try {
                baseline.createNewFile();
            } catch (java.io.IOException e) {
                Log.w("HytaleSetup", "could not record the pre-generation baseline: " + e);
            }
        return pick;
    }

    private void pregenerate(java.io.File world) {
        Intent pregen = new Intent(this, PregenerateActivity.class);
        if (getIntent() != null && getIntent().getExtras() != null)
            pregen.putExtras(getIntent().getExtras());
        pregen.putExtra(PregenerateActivity.AUTO_EXTRA, true);
        pregen.putExtra(PregenerateActivity.WORLD_EXTRA, world.getPath());
        startActivity(pregen);
        finish();
    }

    private void startGame() {
        Intent game = new Intent(this, HytaleActivity.class);
        if (getIntent() != null && getIntent().getExtras() != null)
            game.putExtras(getIntent().getExtras());
        game.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        startActivity(game);
        finish();
    }

    private String loc(String en, String ru, String pt) {
        String language = getResources().getConfiguration().getLocales().get(0).getLanguage();
        return "ru".equals(language) ? ru : "pt".equals(language) ? pt : en;
    }

    private void writePhase(String phase) {
        try {
            android.util.AtomicFile file = new android.util.AtomicFile(new java.io.File(getFilesDir(), "mobile-launch-phase"));
            java.io.FileOutputStream stream = file.startWrite();
            try {
                stream.write((phase + "\n" + System.currentTimeMillis()).getBytes(java.nio.charset.StandardCharsets.UTF_8));
                file.finishWrite(stream);
            } catch (java.io.IOException e) {
                file.failWrite(stream);
            }
        } catch (Exception e) {
            Log.w("HytaleSetup", "Could not record diagnostic phase", e);
        }
    }

    private void hideSystemBars() {
        if (android.os.Build.VERSION.SDK_INT < 30) {
            getWindow().getDecorView().setSystemUiVisibility(
                android.view.View.SYSTEM_UI_FLAG_FULLSCREEN | android.view.View.SYSTEM_UI_FLAG_HIDE_NAVIGATION |
                android.view.View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
            return;
        }
        getWindow().setDecorFitsSystemWindows(false);
        WindowInsetsController controller = getWindow().getInsetsController();
        if (controller == null)
            return;
        controller.hide(WindowInsets.Type.systemBars());
        controller.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
    }
}
