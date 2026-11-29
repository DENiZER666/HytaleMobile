// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Hyprism.Core.Application.Progress;
using Hyprism.Core.Game;
using Hyprism.Core.Models;
using System.Diagnostics;
using System.Globalization;

namespace Hyprism.Desktop.Android;

internal sealed class AndroidInstallBackground : IGameInstallBackground
{
    public AndroidInstallBackground(IProgressReporter reporter)
    {
        reporter.DownloadProgressChanged += DownloadService.OnProgress;
    }

    public bool CanAutoLaunch
    {
        get
        {
            var power = global::Android.App.Application.Context.GetSystemService(Context.PowerService) as PowerManager;
            return MainActivity.IsResumed && power?.IsInteractive == true;
        }
    }

    public IDisposable Begin(string instanceId) => DownloadService.Begin(instanceId);
}

[Service(Name = "org.hyprism.launcher.DownloadService", Exported = false,
    ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class DownloadService : Service
{
    private const int NotificationId = 7341;
    private const string Channel = "hytale-download";
    private static readonly object Gate = new();
    private static readonly Dictionary<string, ProgressUpdateMessage?> Active = new(StringComparer.Ordinal);
    private static DownloadService? _running;
    private static long _lastUpdate;
    private PowerManager.WakeLock? _wake;
    private readonly Handler _main = new(Looper.MainLooper!);

    private static string Text(string en, string ru) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? ru : en;

    internal static IDisposable Begin(string instanceId)
    {
        lock (Gate) Active[instanceId] = null;
        try
        {
            var context = global::Android.App.Application.Context;
            context.StartForegroundService(new Intent(context, typeof(DownloadService)));
        }
        catch (Exception ex)
        {
            lock (Gate) Active.Remove(instanceId);
            global::Android.Util.Log.Warn("Hyprism", "Background download unavailable: " + ex.GetType().Name);
        }
        return new Scope(instanceId);
    }

    private sealed class Scope(string instanceId) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            DownloadService? service;
            lock (Gate)
            {
                Active.Remove(instanceId);
                service = _running;
            }
            service?.ScheduleRefresh();
        }
    }

    internal static void OnProgress(ProgressUpdateMessage msg)
    {
        DownloadService? service;
        lock (Gate)
        {
            if (msg.InstanceId is null || !Active.ContainsKey(msg.InstanceId)) return;
            Active[msg.InstanceId] = msg;
            var now = Stopwatch.GetTimestamp();
            if (_lastUpdate != 0 && Stopwatch.GetElapsedTime(_lastUpdate, now) < TimeSpan.FromSeconds(1)) return;
            _lastUpdate = now;
            service = _running;
        }
        service?.ScheduleRefresh();
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        try
        {
            var notifications = (NotificationManager)GetSystemService(NotificationService)!;
            notifications.CreateNotificationChannel(new NotificationChannel(Channel,
                Text("Game downloads", "Загрузка игры"), NotificationImportance.Low));
            // Enter foreground before any expensive work, even if an operation already ended.
            StartForeground(NotificationId, BuildNotification());
            lock (Gate) _running = this;
            if (_wake is null)
            {
                var power = GetSystemService(PowerService) as PowerManager;
                _wake = power?.NewWakeLock(WakeLockFlags.Partial, "hyprism:game-download");
                _wake?.SetReferenceCounted(false);
                _wake?.Acquire(6 * 60 * 60 * 1000L);
            }
            Refresh();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("Hyprism", "Download service error: " + ex.GetType().Name);
            StopSelf();
        }
        return StartCommandResult.NotSticky;
    }

    private Notification BuildNotification()
    {
        ProgressUpdateMessage? progress;
        int count;
        lock (Gate)
        {
            count = Active.Count;
            progress = Active.Values.LastOrDefault(x => x is not null);
        }
        var open = new Intent(this, typeof(MainActivity));
        open.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var pending = PendingIntent.GetActivity(this, 0, open,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var stage = progress?.State == "install" ? Text("Installing game", "Установка игры") :
            Text("Downloading / updating game", "Загрузка / обновление игры");
        var detail = count > 1 ? Text("Active operations: ", "Активных операций: ") + count :
            progress is { TotalBytes: > 0 } ?
                $"{progress.DownloadedBytes / 1048576} / {progress.TotalBytes / 1048576} MB" :
                Text("Open launcher for details", "Откройте лаунчер для подробностей");
        using var builder = new Notification.Builder(this, Channel)
            .SetSmallIcon(global::Android.Resource.Drawable.StatSysDownload)
            .SetContentTitle(stage)
            .SetContentText(detail)
            .SetContentIntent(pending)
            .SetOnlyAlertOnce(true)
            .SetOngoing(true)
            .SetVisibility(NotificationVisibility.Private)
            .SetProgress(100, (int)Math.Clamp(progress?.Progress ?? 0, 0, 100), count != 1 || progress is null);
        return builder.Build();
    }

    private void ScheduleRefresh() => _main.Post(Refresh);

    private void Refresh()
    {
        try
        {
            bool empty;
            lock (Gate) empty = Active.Count == 0;
            if (empty)
            {
                StopForeground(StopForegroundFlags.Remove);
                StopSelf();
                return;
            }
            (GetSystemService(NotificationService) as NotificationManager)?.Notify(NotificationId, BuildNotification());
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("Hyprism", "Download notification error: " + ex.GetType().Name);
        }
    }

    public override void OnDestroy()
    {
        lock (Gate)
            if (ReferenceEquals(_running, this)) _running = null;
        if (_wake?.IsHeld == true) _wake.Release();
        _wake?.Dispose();
        _wake = null;
        base.OnDestroy();
    }
}
