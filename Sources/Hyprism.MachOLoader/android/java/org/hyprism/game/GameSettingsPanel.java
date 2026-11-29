// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

package org.hyprism.game;

import android.content.Context;
import android.app.ActivityManager;
import android.os.Build;
import android.os.PowerManager;
import java.util.ArrayList;
import java.util.List;
import java.util.function.BooleanSupplier;
import java.util.function.IntSupplier;
import java.util.function.IntConsumer;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;

/**
 * The phone options, inside the game: a native panel drawn over it, opened from the gear in the touch
 * controls' top bar. The game's own settings screen is the client's and cannot take new entries, so
 * the options that only exist on the phone live here instead of in the launcher.
 */
final class GameSettingsPanel extends FrameLayout {
    private static final int BG = 0xFF16181D, TEXT = 0xFFE9ECF2, HINT = 0xFF9AA0AB, ACCENT = 0xFFF2B33D,
        CHIP = 0xFF262A32, LINE = 0xFF2C3038;

    private final HytaleActivity activity;
    private final GamepadOverlay pad;
    private final LinearLayout card;
    private final TextView restartNote;
    private final Button restartButton;
    private final List<Runnable> toggleRefreshers = new ArrayList<>();
    private final TextView[] profileChips = new TextView[4];
    private final int[] profileHeights = { 240, 360, 480, 0 };
    private final boolean[] profileBattery = { false, false, false, false };
    private final int[] profileFps = { 30, 30, 60, 60 };
    private final int[] profileShadows = { 4, 2, 2, 1 };
    private final boolean[] profileHalf = { true, true, false, false };
    private final TextView deviceInfo;
    private final TextView[] shadowChips = new TextView[GameSettings.SHADOW_DIVISORS.length];
    private final TextView[] frameChips = new TextView[GameSettings.FRAME_LIMITS.length];
    static native int nativeFps10();
    static native String nativeRenderer();
    private final Runnable updateDiagnostics = new Runnable() {
        @Override public void run() {
            if (isOpen()) {
                refreshDeviceInfo();
                postDelayed(this, 2000);
            }
        }
    };
    private final TextView[] chips = new TextView[GameSettings.RESOLUTIONS.length];

    GameSettingsPanel(HytaleActivity activity, GamepadOverlay pad) {
        super(activity);
        this.activity = activity;
        this.pad = pad;
        setVisibility(GONE);
        setClickable(true); // swallows every touch, so nothing reaches the game or the controls
        setOnClickListener(v -> hide()); // a tap outside the card closes it
        setBackgroundColor(0xB3000000);

        ScrollView scroll = new ScrollView(activity);
        scroll.setFillViewport(false);
        card = new LinearLayout(activity);
        card.setOrientation(LinearLayout.VERTICAL);
        int pad16 = dp(20);
        card.setPadding(pad16, pad16, pad16, pad16);
        card.setBackground(round(BG, dp(16)));
        scroll.addView(card, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT));
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(Math.min(dp(560), Math.max(dp(240), getResources().getDisplayMetrics().widthPixels - dp(24))), ViewGroup.LayoutParams.WRAP_CONTENT,
            Gravity.CENTER);
        lp.topMargin = lp.bottomMargin = dp(12);
        addView(scroll, lp);

        LinearLayout header = new LinearLayout(activity);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        TextView title = text(loc("Configurações do celular", "Настройки телефона"), 20, TEXT, true);
        header.addView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        Button close = button(loc("Fechar", "Закрыть"), false);
        close.setOnClickListener(v -> hide());
        header.addView(close);
        card.addView(header);

        deviceInfo = text("", 12, HINT, false);
        deviceInfo.setPadding(0, dp(8), 0, dp(4));
        card.addView(deviceInfo);
        LinearLayout profileRow = new LinearLayout(activity);
        profileRow.setOrientation(LinearLayout.HORIZONTAL);
        String[] profileNames = { loc("Mínimo", "Минимум"), loc("Economia", "Экономия"),
            loc("Equilíbrio", "Баланс"), loc("Qualidade", "Качество") };
        for (int i = 0; i < profileChips.length; i++) {
            final int profile = i;
            TextView chip = text(profileNames[i], 12, TEXT, true);
            chip.setGravity(Gravity.CENTER);
            chip.setPadding(dp(3), dp(10), dp(3), dp(10));
            chip.setOnClickListener(v -> applyProfile(profile));
            LinearLayout.LayoutParams pp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
            pp.leftMargin = i == 0 ? 0 : dp(5);
            profileRow.addView(chip, pp);
            profileChips[i] = chip;
        }
        Button suggested = button(loc("Aplicar perfil sugerido", "Применить рекомендуемый профиль"), false);
        suggested.setOnClickListener(v -> applyProfile(recommendedProfile()));
        LinearLayout profileBlock = new LinearLayout(activity);
        profileBlock.setOrientation(LinearLayout.VERTICAL);
        profileBlock.addView(profileRow);
        profileBlock.addView(suggested);
        row(loc("Perfis gráficos", "Графические профили"),
            loc("A sugestão usa a RAM e o estado térmico; não mede FPS. Você pode alterar qualquer opção manualmente.",
                "Рекомендация учитывает ОЗУ и нагрев, но не измеряет FPS. Все параметры можно менять вручную."),
            profileBlock, true);

        LinearLayout frameRow = new LinearLayout(activity);
        frameRow.setOrientation(LinearLayout.HORIZONTAL);
        for (int i = 0; i < frameChips.length; i++) {
            final int limit = GameSettings.FRAME_LIMITS[i];
            TextView chip = text(limit == 0 ? loc("Auto", "Авто") : Integer.toString(limit), 13, TEXT, true);
            chip.setGravity(Gravity.CENTER);
            chip.setPadding(dp(3), dp(9), dp(3), dp(9));
            chip.setOnClickListener(v -> {
                GameSettings.setFrameLimit(activity, limit);
                refreshAll();
            });
            LinearLayout.LayoutParams fp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
            fp.leftMargin = i == 0 ? 0 : dp(4);
            frameRow.addView(chip, fp);
            frameChips[i] = chip;
        }
        row(loc("Limite de FPS", "Ограничение FPS"),
            loc("A taxa real depende do aparelho. O modo bateria tem prioridade; reinicie para aplicar.",
                "Реальный FPS зависит от устройства. Экономия батареи имеет приоритет; нужен перезапуск."),
            frameRow, true);

        // 3D resolution
        LinearLayout chipRow = new LinearLayout(activity);
        chipRow.setOrientation(LinearLayout.HORIZONTAL);
        for (int i = 0; i < chips.length; i++) {
            int height = GameSettings.RESOLUTIONS[i];
            TextView chip = text(height == 0 ? loc("Jogo", "Как в игре") : height + "p", 14, TEXT, true);
            chip.setGravity(Gravity.CENTER);
            chip.setPadding(dp(10), dp(8), dp(10), dp(8));
            chip.setOnClickListener(v -> {
                GameSettings.setRenderHeight(activity, height);
                paintChips();
                paintProfiles();
                refreshRestart();
            });
            LinearLayout.LayoutParams cp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
            cp.leftMargin = i == 0 ? 0 : dp(6);
            chipRow.addView(chip, cp);
            chips[i] = chip;
        }
        row(loc("Resolução do 3D", "Разрешение 3D"),
            loc("Desenha o mundo nessa altura e estica para a tela; a interface continua nítida. Menor é mais leve, bom para celulares fracos. \"Jogo\" usa a escala do próprio jogo.", "Меньшее разрешение снижает нагрузку на графику, интерфейс остаётся чётким. «Как в игре» использует настройки самой игры."),
            chipRow, true);

        row(loc("Modo bateria", "Экономия батареи"),
            loc("Joga a uns 45 FPS (30 se a tela não tiver esse modo) em vez de 60: esquenta e gasta menos bateria.", "Около 45 FPS (или 30, если экран не поддерживает этот режим) вместо 60. Меньше нагрев и расход заряда."),
            toggle(() -> GameSettings.batterySaver(activity), on -> {
                GameSettings.setBatterySaver(activity, on);
                paintProfiles();
                refreshRestart();
            }), false);

        row(loc("Texturas mais leves", "Облегчённые текстуры"),
            loc("Carrega as texturas grandes pela metade: menos memória de vídeo, um pouco menos nítido de perto.", "Уменьшает размер крупных текстур вдвое, снижая расход видеопамяти и детализацию вблизи."),
            toggle(() -> GameSettings.halfTextures(activity), on -> {
                GameSettings.setHalfTextures(activity, on);
                paintProfiles();
                refreshRestart();
            }), false);

        LinearLayout shadowRow = new LinearLayout(activity);
        shadowRow.setOrientation(LinearLayout.HORIZONTAL);
        for (int i = 0; i < shadowChips.length; i++) {
            final int divisor = GameSettings.SHADOW_DIVISORS[i];
            TextView chip = text(divisor == 1 ? loc("Original", "Оригинал") : "1/" + divisor, 13, TEXT, true);
            chip.setGravity(Gravity.CENTER);
            chip.setPadding(dp(4), dp(10), dp(4), dp(10));
            chip.setOnClickListener(v -> {
                GameSettings.setShadowDivisor(activity, divisor);
                refreshAll();
            });
            LinearLayout.LayoutParams sp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
            sp.leftMargin = i == 0 ? 0 : dp(5);
            shadowRow.addView(chip, sp);
            shadowChips[i] = chip;
        }
        row(loc("Resolução das sombras", "Разрешение теней"),
            loc("Reduz mapas de sombra grandes. Original desativa esta otimização; reinicie.",
                "Уменьшает крупные карты теней. Оригинал отключает эту оптимизацию; нужен перезапуск."),
            shadowRow, true);
        Button compatibility = button(loc("Compatibilidade gráfica", "Графическая совместимость"), false);
        compatibility.setOnClickListener(v -> {
            GameSettings.applyGraphicsCompatibility(activity);
            refreshAll();
        });
        row(loc("Artefatos gráficos", "Графические артефакты"),
            loc("Desativa a redução de texturas e sombras, escolhe 360p e 30 FPS. Não garante compatibilidade com a GPU.",
                "Отключает уменьшение текстур и теней, выбирает 360p и 30 FPS. Не гарантирует поддержку GPU."),
            compatibility, true);

        row(loc("Modo pouca memória", "Режим малого объёма ОЗУ"),
            loc("Evita a construção do cache AOT do servidor local em segundo plano. Reinicie para aplicar.",
                "Отключает фоновое построение AOT-кэша локального сервера. Нужен перезапуск. Запуск мира может стать дольше."),
            toggle(() -> GameSettings.lowMemoryMode(activity), on -> {
                GameSettings.setLowMemoryMode(activity, on);
                refreshAll();
            }), false);
        row(loc("Limite térmico", "Защита от перегрева"),
            loc("Reduz o limite a 30 FPS quando o Android indica calor grave; restaura ao esfriar.",
                "При сильном нагреве ограничивает кадры до 30 FPS, при охлаждении возвращает прежний лимит. Не заменяет защиту Android."),
            toggle(() -> GameSettings.thermalLimit(activity), on -> {
                GameSettings.setThermalLimit(activity, on);
                activity.refreshThermalLimit();
            }), false);

        row(loc("Pré-gerar mundos novos", "Предгенерация новых миров"),
            loc("Antes de jogar um mundo novo, gera 1 km em volta de você para explorar depois ficar mais leve. Leva alguns minutos e dá para pular.", "Перед запуском нового мира заранее генерирует область в 1 км вокруг игрока. Это занимает время, процесс можно пропустить."),
            toggle(() -> GameSettings.pregenerate(activity), on -> GameSettings.setPregenerate(activity, on)), false);

        row(loc("FPS na tela", "FPS поверх игры"),
            loc("Exibe FPS e estado térmico sem abrir o painel.", "Показывает FPS и уровень нагрева без открытия меню."),
            toggle(() -> GameSettings.showPerformanceHud(activity), on -> {
                GameSettings.setShowPerformanceHud(activity, on);
                activity.refreshPerformanceHud();
            }), false);
        row(loc("Modo canhoto", "Режим для левшей"),
            loc("Espelha os botões de jogo e move o analógico para a direita.", "Зеркально размещает игровые кнопки и переносит стик вправо."),
            toggle(() -> GameSettings.leftHanded(activity), on -> {
                GameSettings.setLeftHanded(activity, on);
                pad.reloadSettings();
            }), false);
        row(loc("Vibração dos controles", "Вибрация управления"),
            loc("Ativa ou desativa o feedback tátil do controle virtual.", "Включает или отключает тактильный отклик виртуального геймпада."),
            toggle(() -> GameSettings.haptics(activity), on -> {
                GameSettings.setHaptics(activity, on);
                pad.reloadSettings();
            }), false);
        row(loc("Opacidade dos controles", "Прозрачность управления"),
            loc("Altera a opacidade do layout ativo.", "Изменяет прозрачность текущей схемы."),
            percentSlider(20, 100, pad::opacityPercent, pad::setOpacityPercent), true);
        Button slot = button("", false);
        Runnable refreshSlot = () -> slot.setText(loc("Layout ", "Схема ") + (pad.layoutSlot() + 1));
        slot.setOnClickListener(v -> {
            pad.switchLayout(1 - pad.layoutSlot());
            refreshAll();
        });
        toggleRefreshers.add(refreshSlot);
        refreshSlot.run();
        row(loc("Layouts salvos", "Сохранённые схемы"),
            loc("Toque para alternar entre duas configurações independentes.", "Нажмите для переключения между двумя независимыми схемами кнопок."),
            slot, true);

        row(loc("Tocar na tela (estilo Bedrock)", "Управление как в Bedrock"),
            loc("A mira fica no centro da tela. Tocar em qualquer lugar usa ou coloca o item na mira; segurar quebra ou bate; arrastar mexe a câmera. O botão de bater e quebrar some, o de defender continua. O analógico fica no canto inferior esquerdo.", "Прицел в центре экрана. Касание использует или размещает предмет, удержание ломает или атакует, перетаскивание поворачивает камеру. Кнопка защиты остаётся, стик расположен слева внизу."),
            toggle(() -> GameSettings.touchAim(activity), on -> {
                GameSettings.setTouchAim(activity, on);
                pad.reloadSettings();
            }), false);

        row(loc("Sensibilidade da câmera", "Чувствительность камеры"),
            loc("Ajusta a velocidade do olhar por toque.", "Скорость поворота камеры при движении пальца."),
            percentSlider(25, 200, () -> GameSettings.cameraSensitivity(activity),
                value -> GameSettings.setCameraSensitivity(activity, value)), true);
        row(loc("Zona morta do analógico", "Мёртвая зона стика"),
            loc("Ignora pequenos movimentos do analógico virtual.", "Игнорирует небольшие отклонения виртуального стика."),
            percentSlider(0, 30, () -> GameSettings.stickDeadzone(activity),
                value -> GameSettings.setStickDeadzone(activity, value)), true);
        row(loc("Inverter câmera vertical", "Инверсия камеры по вертикали"),
            loc("Inverte o movimento vertical do olhar.", "Меняет направление вертикального поворота камеры."),
            toggle(() -> GameSettings.invertCameraY(activity), on -> {
                GameSettings.setInvertCameraY(activity, on);
                pad.reloadSettings();
            }), false);
        Button resetTouch = button(loc("Restaurar sensibilidade padrão", "Сбросить чувствительность и мёртвую зону"), false);
        resetTouch.setOnClickListener(v -> {
            GameSettings.resetTouchTuning(activity);
            pad.reloadSettings();
            refreshAll();
        });
        card.addView(resetTouch);

        SeekBar size = new SeekBar(activity);
        size.setMax(100); // 60% to 160%
        size.setProgress(Math.round((GameSettings.controlSize(activity) - 0.6f) * 100));
        size.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int progress, boolean fromUser) {
                if (!fromUser)
                    return;
                GameSettings.setControlSize(activity, 0.6f + progress / 100f);
                pad.reloadSettings();
            }
            @Override public void onStartTrackingTouch(SeekBar bar) { }
            @Override public void onStopTrackingTouch(SeekBar bar) { }
        });
        row(loc("Tamanho dos controles", "Размер кнопок"), loc("Aumenta ou diminui todos os botões da tela de uma vez.", "Изменяет размер всех экранных кнопок одновременно."), size, true);

        Button edit = button(loc("Posição e opacidade dos controles…", "Расположение и прозрачность кнопок…"), true);
        edit.setOnClickListener(v -> {
            hide();
            pad.startEditor();
        });
        LinearLayout.LayoutParams ep = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT);
        ep.topMargin = dp(14);
        card.addView(edit, ep);

        restartNote = text(loc("Resolução, modo bateria e texturas valem depois de reiniciar o jogo.", "Разрешение, FPS, тени, экономия батареи, текстуры и режим малого объёма ОЗУ применяются после перезапуска игры."), 13, ACCENT, false);
        restartNote.setPadding(0, dp(14), 0, dp(6));
        card.addView(restartNote);
        restartButton = button(loc("Reiniciar o jogo agora", "Перезапустить игру"), true);
        restartButton.setOnClickListener(v -> activity.restartGame());
        card.addView(restartButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT));
        refreshAll();
    }

    void show() {
        refreshAll();
        pad.panelOpened();
        setVisibility(VISIBLE);
        removeCallbacks(updateDiagnostics);
        post(updateDiagnostics);
    }

    void hide() {
        removeCallbacks(updateDiagnostics);
        setVisibility(GONE);
        pad.panelClosed();
    }

    boolean isOpen() {
        return getVisibility() == VISIBLE;
    }

    private void refreshRestart() {
        boolean needed = GameSettings.restartNeeded(activity);
        restartNote.setText(needed
            ? loc("Mudou algo que só vale depois de reiniciar o jogo.", "Для применения изменений необходимо перезапустить игру.")
            : loc("Resolução, modo bateria e texturas valem depois de reiniciar o jogo.", "Разрешение, FPS, тени, экономия батареи, текстуры и режим малого объёма ОЗУ применяются после перезапуска игры."));
        restartNote.setTextColor(needed ? ACCENT : HINT);
        restartButton.setVisibility(needed ? VISIBLE : GONE);
    }

    private void applyProfile(int index) {
        GameSettings.setRenderHeight(activity, profileHeights[index]);
        GameSettings.setBatterySaver(activity, profileBattery[index]);
        GameSettings.setHalfTextures(activity, profileHalf[index]);
        GameSettings.setFrameLimit(activity, profileFps[index]);
        GameSettings.setShadowDivisor(activity, profileShadows[index]);
        GameSettings.setLowMemoryMode(activity, index < 2);
        if (index < 2) GameSettings.setPregenerate(activity, false);
        refreshAll();
    }

    private void refreshAll() {
        paintChips();
        paintProfiles();
        for (int i = 0; i < frameChips.length; i++) {
            boolean selected = GameSettings.frameLimit(activity) == GameSettings.FRAME_LIMITS[i];
            frameChips[i].setBackground(round(selected ? ACCENT : CHIP, dp(8)));
            frameChips[i].setTextColor(selected ? 0xFF141409 : TEXT);
        }
        for (int i = 0; i < shadowChips.length; i++) {
            boolean selected = GameSettings.shadowDivisor(activity) == GameSettings.SHADOW_DIVISORS[i];
            shadowChips[i].setBackground(round(selected ? ACCENT : CHIP, dp(8)));
            shadowChips[i].setTextColor(selected ? 0xFF141409 : TEXT);
        }
        for (Runnable refresh : toggleRefreshers)
            refresh.run();
        refreshDeviceInfo();
        refreshRestart();
    }

    private void paintProfiles() {
        for (int i = 0; i < profileChips.length; i++) {
            boolean selected = GameSettings.renderHeight(activity) == profileHeights[i]
                && GameSettings.batterySaver(activity) == profileBattery[i]
                && GameSettings.halfTextures(activity) == profileHalf[i]
                && GameSettings.frameLimit(activity) == profileFps[i]
                && GameSettings.shadowDivisor(activity) == profileShadows[i]
                && GameSettings.lowMemoryMode(activity) == (i < 2);
            profileChips[i].setBackground(round(selected ? ACCENT : CHIP, dp(8)));
            profileChips[i].setTextColor(selected ? 0xFF141409 : TEXT);
        }
    }

    private ActivityManager.MemoryInfo memoryInfo() {
        ActivityManager manager = (ActivityManager) activity.getSystemService(Context.ACTIVITY_SERVICE);
        ActivityManager.MemoryInfo info = new ActivityManager.MemoryInfo();
        if (manager != null)
            manager.getMemoryInfo(info);
        return info;
    }

    private int thermalStatus() {
        if (Build.VERSION.SDK_INT < 29)
            return -1;
        PowerManager manager = (PowerManager) activity.getSystemService(Context.POWER_SERVICE);
        return manager == null ? -1 : manager.getCurrentThermalStatus();
    }

    private int recommendedProfile() {
        ActivityManager.MemoryInfo info = memoryInfo();
        long mib = info.totalMem / (1024L * 1024L);
        int thermal = thermalStatus();
        long available = info.availMem / (1024L * 1024L);
        if (info.lowMemory || (available > 0 && available < 1500) || (mib > 0 && mib < 4500) || thermal >= 3)
            return 0;
        if (mib == 0 || mib < 7200 || (available > 0 && available < 2500) || thermal >= 2)
            return 1;
        return 2; // High quality remains a deliberate user choice, not a hardware guarantee.
    }

    private void refreshDeviceInfo() {
        ActivityManager.MemoryInfo info = memoryInfo();
        int thermal = thermalStatus();
        String[] thermalLabels = { loc("Normal", "Норма"), loc("Leve", "Слабый"),
            loc("Moderado", "Умеренный"), loc("Alto", "Высокий"), loc("Crítico", "Критический"),
            loc("Emergência", "Аварийный"), loc("Desligamento", "Отключение") };
        String heat = thermal >= 0 && thermal < thermalLabels.length ? thermalLabels[thermal] : "—";
        String renderer = "", fps = "—";
        try {
            renderer = nativeRenderer();
            int measured = nativeFps10();
            if (measured > 0) fps = String.format(java.util.Locale.ROOT, "%.1f", measured / 10f);
        } catch (UnsatisfiedLinkError unavailable) { /* game library not ready */ }
        float displayHz = activity.getWindowManager().getDefaultDisplay().getRefreshRate();
        deviceInfo.setText(Build.MODEL + " · Android " + Build.VERSION.RELEASE
            + "\nGPU: " + (renderer == null || renderer.isEmpty() ? "—" : renderer)
            + " · FPS: " + fps + " · " + Math.round(displayHz) + " Hz"
            + "\n" + loc("RAM disponível / total: ", "ОЗУ свободно / всего: ")
            + (info.availMem / (1024L * 1024L)) + " / " + (info.totalMem / (1024L * 1024L)) + " MiB"
            + " · " + loc("Estado térmico: ", "Нагрев: ") + heat);
    }

    private void paintChips() {
        int selected = GameSettings.renderHeight(activity);
        for (int i = 0; i < chips.length; i++) {
            boolean on = GameSettings.RESOLUTIONS[i] == selected;
            chips[i].setBackground(round(on ? ACCENT : CHIP, dp(8)));
            chips[i].setTextColor(on ? 0xFF141409 : TEXT);
        }
    }

    // ---- small view helpers ---------------------------------------------------------------------

    private View percentSlider(int min, int max, IntSupplier current, IntConsumer change) {
        LinearLayout layout = new LinearLayout(activity);
        layout.setOrientation(LinearLayout.HORIZONTAL);
        layout.setGravity(Gravity.CENTER_VERTICAL);
        SeekBar bar = new SeekBar(activity);
        bar.setMax(max - min);
        TextView value = text("", 14, TEXT, true);
        value.setMinWidth(dp(55));
        value.setGravity(Gravity.END);
        layout.addView(bar, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        layout.addView(value);
        Runnable refresh = () -> {
            int n = current.getAsInt();
            bar.setProgress(n - min);
            value.setText(n + "%");
        };
        toggleRefreshers.add(refresh);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar slider, int progress, boolean fromUser) {
                value.setText((min + progress) + "%");
                if (fromUser) {
                    change.accept(min + progress);
                    pad.reloadSettings();
                }
            }
            @Override public void onStartTrackingTouch(SeekBar slider) { }
            @Override public void onStopTrackingTouch(SeekBar slider) { }
        });
        refresh.run();
        return layout;
    }

    private interface OnChange {
        void changed(boolean on);
    }

    // A button that reads loc("Ligado", "Вкл.") or loc("Desligado", "Выкл."): the framework Switch is nearly invisible on the dark card.
    private TextView toggle(BooleanSupplier current, OnChange change) {
        TextView t = text("", 15, TEXT, true);
        t.setGravity(Gravity.CENTER);
        t.setMinWidth(dp(120));
        t.setPadding(dp(18), dp(10), dp(18), dp(10));
        Runnable paint = () -> {
            boolean on = current.getAsBoolean();
            t.setText(on ? loc("Ligado", "Вкл.") : loc("Desligado", "Выкл."));
            t.setTextColor(on ? 0xFF141409 : TEXT);
            t.setBackground(round(on ? ACCENT : CHIP, dp(10)));
        };
        toggleRefreshers.add(paint);
        paint.run();
        t.setOnClickListener(v -> {
            change.changed(!current.getAsBoolean());
            paint.run();
        });
        return t;
    }

    /** A label and hint with the control below (wide controls) or beside (switches). */
    private void row(String label, String hint, View control, boolean below) {
        LinearLayout row = new LinearLayout(activity);
        row.setOrientation(below ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);
        row.setGravity(below ? Gravity.START : Gravity.CENTER_VERTICAL);
        row.setPadding(0, dp(14), 0, dp(14));
        LinearLayout words = new LinearLayout(activity);
        words.setOrientation(LinearLayout.VERTICAL);
        words.addView(text(label, 16, TEXT, true));
        TextView h = text(hint, 12, HINT, false);
        h.setPadding(0, dp(2), 0, below ? dp(8) : 0);
        words.addView(h);
        if (below) {
            row.addView(words);
            row.addView(control, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT));
        } else {
            row.addView(words, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            LinearLayout.LayoutParams cp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
            cp.leftMargin = dp(16);
            row.addView(control, cp);
        }
        View line = new View(activity);
        line.setBackgroundColor(LINE);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1);
        lp.topMargin = dp(8);
        card.addView(line, lp);
        card.addView(row);
    }

    private TextView text(String s, int sp, int color, boolean bold) {
        TextView t = new TextView(activity);
        t.setText(s);
        t.setTextSize(sp);
        t.setTextColor(color);
        if (bold)
            t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    private Button button(String s, boolean accent) {
        Button b = new Button(activity);
        b.setText(s);
        b.setAllCaps(false);
        b.setTextColor(accent ? 0xFF141409 : TEXT);
        b.setBackground(round(accent ? ACCENT : CHIP, dp(10)));
        return b;
    }

    private static GradientDrawable round(int color, int radius) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(radius);
        return d;
    }

    private String loc(String portuguese, String russian) {
        String language = activity.getResources().getConfiguration().getLocales().get(0).getLanguage();
        return "ru".equals(language) ? russian : portuguese;
    }

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }
}
