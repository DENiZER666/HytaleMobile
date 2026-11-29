// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Hyprism.Desktop.Shell;

public sealed partial class MainView
{
    private void InitializeDiagnosticsLabels()
    {
        MobileDiagnosticsNavLabel.Text = ServerText("Diagnostics", "Диагностика");
        ServerDiagnosticsButton.Content = MobileDiagnosticsNavLabel.Text;
        MobileDiagnosticsTitle.Text = ServerText("Launch diagnostics", "Диагностика запуска");
        MobileDiagnosticsClose.Content = ServerText("Close", "Закрыть");
        MobileRecoveryButton.Content = ServerText("Use recovery settings on next launch", "Безопасные настройки при следующем запуске");
        MobileArchiveCheckButton.Content = ServerText("Check game archive", "Проверить игровой архив");
        MobileUpdateCheckButton.Content = ServerText("Check for launcher updates", "Проверить обновления лаунчера");
        MobileUpdateDownloadButton.Content = ServerText("Download and verify APK", "Скачать и проверить APK");
        MobileReportCopyButton.Content = ServerText("Copy diagnostic report", "Копировать отчёт");
        MobileDiagnosticsHint.Text = ServerText(
            "Recovery sets 360p, 30 FPS, original textures and shadows and disables world pre-generation. Worlds, mods and account data are not deleted. This is not a repair of the game client.",
            "Режим восстановления задаёт 360p, 30 FPS, исходные текстуры и тени и отключает предгенерацию. Миры, моды и аккаунт не удаляются. Это не ремонт игрового клиента.");
    }

    private void OnOpenDiagnosticsClicked(object? sender, RoutedEventArgs args)
    {
        InitializeDiagnosticsLabels();
        RefreshDiagnosticsReport();
        MobileDiagnosticsOverlay.IsVisible = true;
    }

    private void OnCloseDiagnosticsClicked(object? sender, RoutedEventArgs args)
        => MobileDiagnosticsOverlay.IsVisible = false;

#if ANDROID
    private static string ResolveDiagnosticsRoot()
    {
        var context = global::Android.App.Application.Context;
        var repository = DesktopRuntime.Services.GetService(typeof(Hyprism.Core.Game.Instances.IInstanceRepository))
            as Hyprism.Core.Game.Instances.IInstanceRepository;
        var selected = repository?.GetSelectedInstance();
        if (selected is not null)
        {
            return repository!.GetInstancePathById(selected.Id)
                ?? throw new IOException("Selected instance folder unavailable");
        }
        return context.GetExternalFilesDir(null)?.AbsolutePath
            ?? throw new IOException("Application storage unavailable");
    }
#endif

    private void RefreshDiagnosticsReport()
    {
#if ANDROID
        try
        {
            var context = global::Android.App.Application.Context;
            var root = ResolveDiagnosticsRoot();
            var files = context.FilesDir?.AbsolutePath;
            if (files is null) throw new IOException("Application storage unavailable");
            var report = new List<string>
            {
                $"HytaleMobile · {(global::Android.OS.Build.Model)} · Android {(global::Android.OS.Build.VERSION.Release)}",
                ServerText("Selected instance file checks (existence and size only):", "Проверка файлов выбранного профиля (наличие и размер):")
            };
            var deviceReport = Path.Combine(files, "mobile-device-report.txt");
            if (File.Exists(deviceReport) && new FileInfo(deviceReport).Length <= 4096)
                report.Add(File.ReadAllText(deviceReport));
            report.Add(ServerText("Native game minimum: Android 11 / ARM64 / GLES 3.2", "Требования ядра: Android 11 / ARM64 / GLES 3.2"));
            var repository = DesktopRuntime.Services.GetService(typeof(Hyprism.Core.Game.Instances.IInstanceRepository))
                as Hyprism.Core.Game.Instances.IInstanceRepository;
            var meta = repository?.GetInstanceMeta(root);
            if (meta is not null)
                report.Add($"Build: selected {meta.Version}, installed {meta.InstalledVersion}, pending {meta.PendingVersion}");
            foreach (var name in new[] { "Client/Hytale.app/Contents/MacOS/HytaleClient", "Assets.zip", "Server/HytaleServer.jar" })
            {
                var file = new FileInfo(Path.Combine(root, name));
                report.Add(name + ": " + (!file.Exists ? ServerText("Missing", "Отсутствует") :
                    file.Length == 0 ? ServerText("Empty", "Пустой файл") : $"OK ({file.Length / 1048576.0:F1} MiB)"));
            }
            using var storage = new global::Android.OS.StatFs(root);
            report.Add(ServerText("Free storage: ", "Свободно: ") + $"{storage.AvailableBytes / 1073741824.0:F1} GiB");
            if (storage.AvailableBytes < 2L * 1073741824L)
                report.Add(ServerText("Low storage: free space before retrying.", "Мало места: освободите память перед повторным запуском."));
            report.Add(ServerText("Java runtime: ", "Среда Java: ") + (File.Exists(Path.Combine(files, "jdk/bin/java")) ? "OK" : ServerText("Missing", "Отсутствует")));
            report.Add(ServerText("Adapted server JAR: ", "Адаптированный сервер JAR: ") + (File.Exists(Path.Combine(files, "server/HytaleServer.jar")) ? "OK" : ServerText("Missing", "Отсутствует")));
            report.Add(ServerText("Server GC log: ", "Журнал памяти сервера: ") + (File.Exists(Path.Combine(files, "server-gc.log")) ? ServerText("Present", "Есть") : ServerText("Not available", "Отсутствует")));
            var phasePath = Path.Combine(files, "mobile-launch-phase");
            if (File.Exists(phasePath))
            {
                var phaseLines = File.ReadLines(phasePath).Take(2).ToArray();
                var phase = phaseLines.FirstOrDefault();
                if (phase is "client_missing" or "preparing_server" or "server_prepared" or "setup_failed" or "host_started" or "device_incompatible" or "storage_unavailable" or "host_requested" or "host_request_failed" or "host_initializing")
                {
                    report.Add(ServerText("Last recorded stage: ", "Последний этап: ") + phase);
                    if (phaseLines.Length == 2 && long.TryParse(phaseLines[1], out var stamp) && stamp is > 0 and < 253402300800000L)
                        report.Add("Stage time: " + DateTimeOffset.FromUnixTimeMilliseconds(stamp).ToLocalTime().ToString("g"));
                }
            }
            if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.R)
            {
                try
                {
                    var manager = context.GetSystemService(global::Android.Content.Context.ActivityService) as global::Android.App.ActivityManager;
                    var gameProcess = context.PackageName + ":game";
                    var exits = manager?.GetHistoricalProcessExitReasons(context.PackageName, 0, 24);
                    var last = exits?.Where(x => x.ProcessName == gameProcess).OrderByDescending(x => x.Timestamp).FirstOrDefault();
                    if (last is not null)
                    {
                        report.Add(ServerText("Last game process exit (may be from an earlier launch): ", "Последнее завершение игрового процесса (может относиться к предыдущему запуску): ") +
                            last.Reason + " / " + (int)last.Reason + " / status " + last.Status);
                        report.Add("Exit time: " + DateTimeOffset.FromUnixTimeMilliseconds(last.Timestamp).ToLocalTime().ToString("g"));
                    }
                    else report.Add(ServerText("No recorded game process exit.", "Нет записи о завершении игрового процесса."));
                }
                catch (Exception ex) { report.Add("Exit history unavailable: " + ex.GetType().Name); }
            }
            report.Add(ServerText("Recovery requested: ", "Режим восстановления: ") +
                (File.Exists(Path.Combine(files, "mobile-recovery-next")) ? ServerText("Yes", "Да") : ServerText("No", "Нет")));
            MobileDiagnosticsReport.Text = string.Join("\n", report);
        }
        catch (Exception ex)
        {
            MobileDiagnosticsReport.Text = ServerText("Diagnostics unavailable: ", "Диагностика недоступна: ") + ex.GetType().Name;
        }
#endif
    }

    private void OnRecoveryClicked(object? sender, RoutedEventArgs args)
    {
#if ANDROID
        try
        {
            var path = Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath, "mobile-recovery-next");
            if (File.Exists(path))
            {
                File.Delete(path);
                MobileDiagnosticsStatus.Text = ServerText("Recovery request cancelled.", "Запрос восстановления отменён.");
            }
            else
            {
                File.WriteAllText(path, "1");
                MobileDiagnosticsStatus.Text = ServerText("Recovery requested. Start the game normally.", "Настройки применятся при следующем обычном запуске.");
            }
            RefreshDiagnosticsReport();
        }
        catch (Exception ex) { MobileDiagnosticsStatus.Text = ex.GetType().Name; }
#endif
    }

    private async void OnCheckGameArchiveClicked(object? sender, RoutedEventArgs args)
    {
#if ANDROID
        MobileArchiveCheckButton.IsEnabled = false;
        MobileDiagnosticsStatus.Text = ServerText("Reading Assets.zip…", "Проверка читаемости Assets.zip…");
        try
        {
            var root = ResolveDiagnosticsRoot();
            var result = await Task.Run(() =>
            {
                using var archive = ZipFile.OpenRead(Path.Combine(root, "Assets.zip"));
                if (archive.Entries.Count == 0) throw new InvalidDataException("Empty archive");
                long total = 0;
                var buffer = new byte[65536];
                foreach (var entry in archive.Entries)
                {
                    using var stream = entry.Open();
                    long read = 0;
                    int n;
                    while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) read += n;
                    if (read != entry.Length) throw new InvalidDataException("Incorrect entry length");
                    total += read;
                }
                return (archive.Entries.Count, total);
            });
            MobileDiagnosticsStatus.Text = ServerText("Archive readable (not an authenticity check): ",
                "Архив читается (подлинность не проверена): ") + $"{result.Count} / {result.total / 1073741824.0:F2} GiB";
        }
        catch (Exception ex)
        {
            MobileDiagnosticsStatus.Text = ServerText("Archive check failed: ", "Ошибка проверки архива: ") + ex.GetType().Name;
        }
        finally { MobileArchiveCheckButton.IsEnabled = true; }
#endif
    }

    private async void OnCopyDiagnosticsClicked(object? sender, RoutedEventArgs args)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
            await clipboard.SetTextAsync(MobileDiagnosticsReport.Text ?? "");
            MobileDiagnosticsStatus.Text = ServerText("Report copied.", "Отчёт скопирован.");
        }
        catch (Exception ex) { MobileDiagnosticsStatus.Text = ex.GetType().Name; }
    }
}
