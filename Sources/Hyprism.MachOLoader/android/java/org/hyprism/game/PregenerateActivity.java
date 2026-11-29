// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

package org.hyprism.game;

import android.app.Activity;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Color;
import android.graphics.Typeface;
import android.os.BatteryManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Gravity;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Generates the land around the player before playing, so exploring it later only loads chunks.
 * The world server runs alone (no client), with the world's ChunkConfig.PregenerateRegion set to a
 * square around the player; when it reports the last chunks it is stopped normally, so it saves,
 * and the region is taken out of the config again (left in, the server would check it on every start).
 */
public class PregenerateActivity extends Activity {
    private static final String TAG = "HytalePregen";
    /** Started by SetupActivity for a new world: generate 1 km around the player, then open the game. */
    static final String AUTO_EXTRA = "org.hyprism.game.PREGEN_AUTO";
    static final String WORLD_EXTRA = "org.hyprism.game.PREGEN_WORLD";
    /** A save that has been pre-generated (or skipped) has this file. */
    static final String MARKER = ".hyprism-pregenerated";
    private static final Pattern PROGRESS = Pattern.compile("Pregenerated (\\d+)/(\\d+) chunks");

    private final Handler ui = new Handler(Looper.getMainLooper());
    private TextView status, detail;
    private ProgressBar bar;
    private LinearLayout sizes;
    private volatile Process server;
    private static volatile boolean active;
    private boolean ownsPreparation, destroyed, forcedStop;
    private Button skipButton;
    private static final String REGION_MARKER = ".hyprism-region-owner.json";
    private File worldConfig;
    private volatile long lastProgressAt;
    private volatile int done, total;
    private volatile boolean stopping;
    private boolean auto, skipped;
    private File autoWorld;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        int pad = (int) (24 * getResources().getDisplayMetrics().density);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(pad * 2, pad, pad * 2, pad);
        root.setBackgroundColor(0xFF08090A);
        root.setGravity(Gravity.CENTER_VERTICAL);

        TextView title = text(28, Color.WHITE);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setText("Pré-gerar mundo");
        status = text(17, 0xFFF7F7F8);
        detail = text(14, 0xFF9A9CA3);
        bar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        bar.setMax(1000);
        sizes = new LinearLayout(this);
        sizes.setOrientation(LinearLayout.HORIZONTAL);
        for (int side : new int[] { 1024, 2048, 4096 }) {
            Button b = new Button(this);
            b.setText((side / 1024) + " × " + (side / 1024) + " km");
            b.setOnClickListener(v -> start(side / 2, latestWorld()));
            sizes.addView(b);
        }
        root.addView(title);
        root.addView(status);
        root.addView(sizes);
        root.addView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT));
        root.addView(detail);
        setContentView(root);

        auto = getIntent() != null && getIntent().getBooleanExtra(AUTO_EXTRA, false);
        if (auto) {
            String requested = getIntent().getStringExtra(WORLD_EXTRA);
            autoWorld = requested == null ? null : new File(requested);
            sizes.setVisibility(android.view.View.GONE);
            skipButton = new Button(this);
            skipButton.setText(loc("Skip and play", "Пропустить и играть", "Pular e jogar"));
            skipButton.setOnClickListener(v -> skip());
            root.addView(skipButton);
            title.setText("Preparando o mundo novo");
            detail.setText("Gerando 1 × 1 km em volta do personagem: explorar essa área depois fica bem mais leve. "
                + "Leva alguns minutos. " + chargingHint());
            start(512, autoWorld);
            return;
        }

        if (HytaleActivity.isRunning()) {
            status.setText("Feche o jogo antes: o mundo não pode estar aberto em dois lugares.");
            sizes.setEnabled(false);
            sizes.setVisibility(android.view.View.GONE);
            return;
        }
        File world = latestWorld();
        if (world == null) {
            status.setText("Nenhum mundo encontrado. Entre num mundo pelo jogo uma vez antes.");
            sizes.setVisibility(android.view.View.GONE);
            return;
        }
        status.setText("Mundo \"" + world.getName() + "\". Escolha o tamanho da área em volta do seu personagem.");
        detail.setText(chargingHint());
    }

    private TextView text(int sp, int color) {
        TextView t = new TextView(this);
        t.setTextSize(sp);
        t.setTextColor(color);
        t.setPadding(0, 8, 0, 8);
        return t;
    }

    private String chargingHint() {
        Intent battery = registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        int plugged = battery != null ? battery.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) : 0;
        return plugged != 0
            ? "Carregando. Pode deixar a tela ligada e o celular parado até terminar."
            : "Dica: deixe o celular carregando; gerar terreno usa bastante CPU e leva vários minutos.";
    }

    private File files() {
        return getExternalFilesDir(null);
    }

    /** The instance folder with the server and assets (the launcher's choice, or the files folder). */
    private File game() {
        String dir = getIntent() != null ? getIntent().getStringExtra(HytaleActivity.GAME_DIR_EXTRA) : null;
        return dir != null ? new File(dir) : files();
    }

    /** The save folder used most recently. */
    private File latestWorld() {
        File[] saves = new File(game(), "UserData/Saves").listFiles();
        File best = null;
        if (saves == null)
            return null;
        for (File s : saves) {
            File config = new File(s, "universe/worlds/default/config.json");
            if (config.isFile() && (best == null || config.lastModified() > best.lastModified()))
                best = s;
        }
        return best;
    }

    private void start(int radius, File world) {
        sizes.setVisibility(android.view.View.GONE);
        if (world == null || HytaleActivity.isRunning() || active) {
            status.setText(loc("World unavailable or game already running.", "Мир недоступен или игра уже запущена.", "Mundo indisponível ou jogo em execução."));
            return;
        }
        active = true;
        ownsPreparation = true;
        worldConfig = new File(world, "universe/worlds/default/config.json");
        try {
            File saves = new File(game(), "UserData/Saves").getCanonicalFile();
            if (!saves.equals(world.getCanonicalFile().getParentFile()) ||
                !worldConfig.isFile() || Files.isSymbolicLink(worldConfig.toPath()))
                throw new IOException("Invalid world configuration path");
            restoreOwnedRegion(worldConfig);
            double[] at = playerPosition(new File(world, "universe/players"));
            setRegion(at[0] - radius, at[1] - radius, at[0] + radius, at[1] + radius);
            status.setText(String.format("Gerando %d × %d m em volta de (%.0f, %.0f)…", radius * 2, radius * 2,
                at[0], at[1]));
            launchServer(world);
        } catch (Exception e) {
            Log.e(TAG, "could not start", e);
            status.setText("Não deu para começar: " + e.getMessage());
            removeRegion();
            active = false;
            ownsPreparation = false;
        }
    }

    static boolean isPreparing() { return active; }

    private String loc(String en, String ru, String pt) {
        String language = getResources().getConfiguration().getLocales().get(0).getLanguage();
        return "ru".equals(language) ? ru : "pt".equals(language) ? pt : en;
    }

    private static double[] playerPosition(File players) throws IOException {
        File[] list = players.listFiles((d, n) -> n.endsWith(".json"));
        if (list != null)
            for (File f : list) {
                try {
                    JSONObject pos = new JSONObject(read(f)).getJSONObject("Components").getJSONObject("Transform")
                        .getJSONObject("Position");
                    return new double[] { pos.getDouble("X"), pos.getDouble("Z") };
                } catch (Exception e) {
                    // try the next file
                }
            }
        return new double[] { 0, 0 };
    }

    private static String read(File f) throws IOException {
        return new String(Files.readAllBytes(f.toPath()), StandardCharsets.UTF_8);
    }

    private void setRegion(double minX, double minZ, double maxX, double maxZ) throws Exception {
        JSONObject config = new JSONObject(read(worldConfig));
        JSONObject chunk = config.optJSONObject("ChunkConfig");
        if (chunk == null)
            chunk = new JSONObject();
        JSONObject region = new JSONObject();
        region.put("Min", new JSONObject().put("X", Math.floor(minX)).put("Y", Math.floor(minZ)));
        region.put("Max", new JSONObject().put("X", Math.ceil(maxX)).put("Y", Math.ceil(maxZ)));
        if (chunk.has("PregenerateRegion"))
            throw new IOException("World already has its own PregenerateRegion");
        File owner = new File(worldConfig.getParentFile(), REGION_MARKER);
        atomicWrite(owner, region.toString());
        chunk.put("PregenerateRegion", region);
        config.put("ChunkConfig", chunk);
        atomicWrite(worldConfig, config.toString(2));
    }

    static void atomicWrite(File path, String value) throws IOException {
        android.util.AtomicFile file = new android.util.AtomicFile(path);
        java.io.FileOutputStream stream = file.startWrite();
        try {
            stream.write(value.getBytes(StandardCharsets.UTF_8));
            file.finishWrite(stream);
        } catch (IOException e) {
            file.failWrite(stream);
            throw e;
        }
    }

    static void restoreOwnedRegion(File configFile) throws Exception {
        File owner = new File(configFile.getParentFile(), REGION_MARKER);
        if (!owner.isFile() || !configFile.isFile()) return;
        if (Files.isSymbolicLink(owner.toPath()) || Files.isSymbolicLink(configFile.toPath()))
            throw new IOException("Linked configuration files are not supported");
        JSONObject recorded = new JSONObject(read(owner));
        JSONObject config = new JSONObject(read(configFile));
        JSONObject chunk = config.optJSONObject("ChunkConfig");
        JSONObject current = chunk == null ? null : chunk.optJSONObject("PregenerateRegion");
        if (current != null && current.toString().equals(recorded.toString())) {
            chunk.remove("PregenerateRegion");
            atomicWrite(configFile, config.toString(2));
        }
        // Preserve any region subsequently edited by the user or another tool.
        Files.deleteIfExists(owner.toPath());
    }

    private void removeRegion() {
        if (worldConfig == null) return;
        try { restoreOwnedRegion(worldConfig); }
        catch (Exception e) { Log.e(TAG, "could not clear owned PregenerateRegion", e); }
    }

    private void launchServer(File world) throws IOException {
        File files = files();
        File game = game();
        List<String> cmd = new ArrayList<>();
        cmd.add(new File(getFilesDir(), "java").getAbsolutePath());
        cmd.add("-jar");
        cmd.add(new File(game, "Server/HytaleServer.jar").getAbsolutePath());
        cmd.add("--assets");
        cmd.add(new File(game, "Assets.zip").getAbsolutePath());
        cmd.add("--auth-mode");
        cmd.add("insecure");
        cmd.add("--singleplayer");
        cmd.add("--disable-sentry");
        cmd.add("--bind");
        cmd.add("127.0.0.1:5599");
        cmd.add("--universe");
        cmd.add(new File(world, "universe").getAbsolutePath());
        ProcessBuilder pb = new ProcessBuilder(cmd).directory(world).redirectErrorStream(true);
        Map<String, String> env = pb.environment();
        File envFile = new File(files, "env.txt");
        if (envFile.isFile())
            try (BufferedReader r = new BufferedReader(new FileReader(envFile))) {
                for (String line; (line = r.readLine()) != null; ) {
                    int eq = line.indexOf('=');
                    if (eq > 0 && !line.startsWith("#"))
                        env.put(line.substring(0, eq), line.substring(eq + 1));
                }
            }
        env.put("HYPRISM_SERVER_AOT", "0");
        server = pb.start();
        lastProgressAt = android.os.SystemClock.elapsedRealtime();
        new Thread(this::readOutput, "pregen-log").start();
        ui.postDelayed(this::watch, 5000);
    }

    private void readOutput() {
        List<String> tail = new ArrayList<>();
        try (BufferedReader r = new BufferedReader(new InputStreamReader(server.getInputStream()))) {
            for (String line; (line = r.readLine()) != null; ) {
                Matcher m = PROGRESS.matcher(line);
                if (m.find()) {
                    done = Integer.parseInt(m.group(1));
                    total = Integer.parseInt(m.group(2));
                    lastProgressAt = android.os.SystemClock.elapsedRealtime();
                    ui.post(this::showProgress);
                }
                tail.add(line);
                if (tail.size() > 12)
                    tail.remove(0);
            }
        } catch (IOException e) {
            Log.w(TAG, "server output: " + e);
        }
        int exit;
        try {
            exit = server.waitFor();
        } catch (InterruptedException e) {
            exit = -1;
        }
        removeRegion();
        final int code = exit;
        final String last = String.join("\n", tail);
        ui.post(() -> finished(code, last));
    }

    private void showProgress() {
        if (total > 0) {
            bar.setProgress((int) (1000L * done / total));
            detail.setText(done + " de " + total + " chunks");
        }
    }

    // The server logs every 100 chunks and says nothing after the last batch: once the count is within
    // a batch of the total and 20 s pass without news, generation is over.
    private void watch() {
        if (server == null || stopping)
            return;
        long quiet = android.os.SystemClock.elapsedRealtime() - lastProgressAt;
        if (total > 0 && (done >= total || (done >= total - 100 && quiet > 20000))) {
            stopping = true;
            status.setText("Terminando e salvando…");
            requestServerStop();
            return;
        }
        if (quiet > 300000) {
            status.setText(loc("No chunk progress for 5 minutes. You may stop or keep waiting.", "Нет прогресса генерации 5 минут. Можно остановить или продолжить ожидание.", "Sem progresso por 5 minutos."));
        }
        ui.postDelayed(this::watch, 2000);
    }

    private void requestServerStop() {
        Process process = server;
        if (process == null || !process.isAlive()) return;
        process.destroy();
        ui.postDelayed(() -> {
            if (server == process && process.isAlive()) {
                forcedStop = true;
                process.destroyForcibly();
            }
        }, 90000);
    }

    private void finished(int exit, String lastLines) {
        server = null;
        active = false;
        ownsPreparation = false;
        if (destroyed || isFinishing()) return;
        boolean completed = total > 0 && done >= total && !forcedStop &&
            (exit == 0 || (stopping && exit == 143));
        boolean safeSkip = skipped && !forcedStop && (exit == 0 || exit == 143);
        if (auto && (completed || safeSkip)) {
            if (autoWorld != null) mark(autoWorld);
            startGame();
            return;
        }
        if (completed) {
            mark(worldConfig.getParentFile().getParentFile().getParentFile().getParentFile());
            bar.setProgress(1000);
            status.setText(loc("Generation complete.", "Генерация завершена.", "Geração concluída."));
            detail.setText(total + " chunks");
        } else {
            status.setText(loc("Server stopped; generation not confirmed.", "Сервер остановился; завершение генерации не подтверждено.", "Servidor parou; geração não confirmada.") + " (" + exit + ")");
            detail.setText(loc("World retained. Return to the launcher or skip generation.", "Мир сохранён на диске. Вернитесь в лаунчер или пропустите генерацию.", "Volte ao launcher ou pule a geração."));
            if (skipButton != null) skipButton.setEnabled(true);
            Log.w(TAG, "pre-generation ended with code " + exit);
        }
    }

    /** An explicit skip stops the server before starting the game. */
    private void skip() {
        if (destroyed || (active && !ownsPreparation)) return;
        skipped = true;
        if (server != null) {
            stopping = true;
            if (skipButton != null) skipButton.setEnabled(false);
            status.setText(loc("Stopping and saving…", "Остановка и сохранение…", "Salvando…"));
            requestServerStop();
        } else if (!active && autoWorld != null) {
            removeRegion();
            mark(autoWorld);
            startGame();
        }
    }

    static void mark(File world) {
        try {
            new File(world, MARKER).createNewFile();
        } catch (IOException e) {
            Log.w(TAG, "could not mark " + world + ": " + e);
        }
    }

    private void startGame() {
        Intent game = new Intent(this, HytaleActivity.class);
        if (getIntent() != null && getIntent().getExtras() != null)
            game.putExtras(getIntent().getExtras());
        game.removeExtra(AUTO_EXTRA);
        game.removeExtra(WORLD_EXTRA);
        game.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        startActivity(game);
        finish();
    }

    @Override
    protected void onDestroy() {
        destroyed = true;
        if (ownsPreparation && server != null && server.isAlive()) {
            stopping = true;
            requestServerStop();
        }
        super.onDestroy();
    }
}
