// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Threading;
using Avalonia.Media.Imaging;
using System.Globalization;
using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Hyprism.Desktop.Screens.Instances;

public sealed partial class InstancesViewModel
{
    private readonly DispatcherTimer _worldsRefreshTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(350)
    };
    private FileSystemWatcher? _worldsWatcher;
    private CancellationTokenSource? _worldsReadCancellation;
    private long _worldsReadVersion;
    private bool _worldsRefreshPending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorldDeleteHint))]
    private InstanceWorldItemViewModel? _pendingWorldDeletion;

    [ObservableProperty]
    private bool _isWorldDeletionOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteWorld))]
    [NotifyPropertyChangedFor(nameof(CanImportWorld))]
    private bool _isDeletingWorld;

    public string WorldOpenFolderLabel => _localizer["common.openFolder"];
    public string WorldDeleteHint => _localizer.Format("instances.worlds.deleteHint", PendingWorldDeletion?.Name ?? string.Empty);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteWorld))]
    [NotifyPropertyChangedFor(nameof(CanImportWorld))]
    private bool _isBackingUpWorld;

    [ObservableProperty]
    private string _worldBackupStatus = string.Empty;

    public string WorldBackupLabel => WorldText("Back up world", "Создать резервную копию");
    public string WorldImportLabel => WorldText("Import world ZIP", "Импорт мира из ZIP");
    public string WorldDuplicateLabel => WorldText("Duplicate world", "Дублировать мир");
    public bool CanDeleteWorld => !IsManagedInstanceRunning && !IsGameRunning && !IsDeletingWorld && !IsBackingUpWorld &&
        _managedInstance is { IsInstalled: true } instance && !IsInstanceBusy(instance.Id);
    public bool CanImportWorld => CanDeleteWorld;

    public async Task ImportWorldArchiveAsync(Stream input, string fileName)
    {
        if (!CanImportWorld || _managedInstance is not { } instance) return;
        var instancePath = _instances.GetInstancePathById(instance.Id);
        if (string.IsNullOrWhiteSpace(instancePath)) return;
        await RunWorldImportAsync(instance.Id, async () =>
        {
            return await Task.Run(() => RestoreWorldArchive(input, instancePath, Path.GetFileNameWithoutExtension(fileName)));
        });
    }

    public async Task DuplicateWorldAsync(InstanceWorldItemViewModel? world)
    {
        if (!CanImportWorld || _managedInstance is not { } instance ||
            GetWorldFolderPath(world) is not { } source) return;
        var instancePath = _instances.GetInstancePathById(instance.Id);
        if (string.IsNullOrWhiteSpace(instancePath)) return;
        await RunWorldImportAsync(instance.Id, () => Task.Run(() =>
        {
            var temporary = Path.Combine(instancePath, "UserData", ".world-copy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                var archivePath = CreateWorldBackup(source, temporary);
                using var stream = File.OpenRead(archivePath);
                return RestoreWorldArchive(stream, instancePath, Path.GetFileName(source) + "-copy", true);
            }
            finally { Directory.Delete(temporary, true); }
        }));
    }

    private async Task RunWorldImportAsync(string instanceId, Func<Task<string>> action)
    {
        IsBackingUpWorld = true;
        OnPropertyChanged(nameof(CanImportWorld));
        WorldBackupStatus = WorldText("Importing world…", "Импорт мира…");
        BeginInstanceActivity(instanceId);
        try
        {
            var name = await action();
            WorldBackupStatus = WorldText("World imported: ", "Мир импортирован: ") + name;
            if (_managedInstance?.Id == instanceId) await LoadInstanceWorldsAsync();
        }
        catch (Exception ex)
        {
            WorldBackupStatus = WorldText("World import failed: ", "Ошибка импорта мира: ") + ex.Message;
        }
        finally
        {
            EndInstanceActivity(instanceId);
            IsBackingUpWorld = false;
            OnPropertyChanged(nameof(CanImportWorld));
        }
    }

    private static string RestoreWorldArchive(Stream input, string instancePath, string fallbackName, bool forceName = false)
    {
        const long maxBytes = 32L * 1024 * 1024 * 1024;
        const int maxEntries = 200000;
        var userData = Path.Combine(instancePath, "UserData");
        var saves = Path.Combine(userData, "Saves");
        Directory.CreateDirectory(userData);
        if ((File.GetAttributes(userData) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("User data directory must not be a symbolic link.");
        Directory.CreateDirectory(saves);
        if ((File.GetAttributes(userData) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(saves) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Save directory must not be a symbolic link.");

        var staging = Path.Combine(userData, ".world-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var unpack = Path.Combine(staging, "world");
        Directory.CreateDirectory(unpack);
        try
        {
            // Android document providers can return non-seekable streams. Avoid buffering the ZIP in RAM.
            var archivePath = Path.Combine(staging, "input.zip");
            using (var copy = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write))
                CopyBounded(input, copy, maxBytes);

            using var archive = ZipFile.OpenRead(archivePath);
            if (archive.Entries.Count == 0 || archive.Entries.Count > maxEntries)
                throw new InvalidDataException("Invalid ZIP entry count.");
            long declared = 0;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                var relative = name.TrimEnd('/');
                var parts = relative.Split('/');
                if (relative.Length == 0 || relative.Length > 2048 ||
                    parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.Contains(':') ||
                        p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.Any(char.IsControl)) ||
                    !paths.Add(relative))
                    throw new InvalidDataException("Unsafe or duplicate ZIP path.");
                var attributes = (uint)entry.ExternalAttributes;
                var unixType = (attributes >> 16) & 0xF000;
                if (unixType is not (0 or 0x8000 or 0x4000) || (attributes & 0x400) != 0)
                    throw new InvalidDataException("Links and special files are not supported.");
                if (entry.Length < 0 || entry.Length > maxBytes - declared)
                    throw new InvalidDataException("Expanded ZIP exceeds 32 GiB.");
                declared += entry.Length;
                var target = Path.Combine(unpack, relative.Replace('/', Path.DirectorySeparatorChar));
                if (name.EndsWith('/'))
                {
                    if (entry.Length != 0) throw new InvalidDataException("Invalid directory entry.");
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var source = entry.Open();
                using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                if (CopyBounded(source, destination, entry.Length) != entry.Length)
                    throw new InvalidDataException("ZIP entry length mismatch.");
            }

            var candidate = unpack;
            if (!Directory.Exists(Path.Combine(candidate, "universe", "worlds")))
            {
                var directories = Directory.GetDirectories(unpack);
                if (directories.Length != 1 || Directory.GetFiles(unpack).Length != 0 ||
                    !Directory.Exists(Path.Combine(directories[0], "universe", "worlds")))
                    throw new InvalidDataException("Expected one Hytale world containing universe/worlds.");
                candidate = directories[0];
            }
            var raw = !forceName && candidate != unpack ? Path.GetFileName(candidate) : fallbackName;
            var nameBase = string.Concat(raw.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or ' ' ? ch : '_')).Trim();
            if (nameBase.Length > 80) nameBase = nameBase[..80];
            if (nameBase.Length == 0) nameBase = "Imported-world";
            var nameOut = nameBase;
            for (int n = 2; File.Exists(Path.Combine(saves, nameOut)) || Directory.Exists(Path.Combine(saves, nameOut)); n++)
                nameOut = $"{nameBase}-{n}";
            // Commit only after all entries have been extracted and the world structure checked.
            // Directory.Move refuses an existing destination.
            Directory.Move(candidate, Path.Combine(saves, nameOut));
            return nameOut;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }

    private static long CopyBounded(Stream input, Stream output, long limit)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (read > limit - total) throw new InvalidDataException("Archive size limit exceeded.");
            output.Write(buffer, 0, read);
            total += read;
        }
        return total;
    }

    private string WorldText(string english, string russian)
        => _localizer.CurrentLanguage.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? russian : english;

    public async Task<string?> BackupWorldAsync(InstanceWorldItemViewModel? world)
    {
        if (!CanDeleteWorld || IsGameRunning || _managedInstance is not { IsInstalled: true } instance ||
            IsInstanceBusy(instance.Id) || GetWorldFolderPath(world) is not { } source)
            return null;

        var instanceId = instance.Id;
        IsBackingUpWorld = true;
        WorldBackupStatus = WorldText("Creating ZIP backup…", "Создание резервной копии ZIP…");
        BeginInstanceActivity(instanceId);
        try
        {
            var backupDirectory = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(source)!)!, "WorldBackups");
            var result = await Task.Run(() => CreateWorldBackup(source, backupDirectory));
            WorldBackupStatus = WorldText("Backup created: ", "Копия создана: ") + Path.GetFileName(result);
            return result;
        }
        catch (Exception ex)
        {
            WorldBackupStatus = WorldText("Backup failed: ", "Не удалось создать копию: ") + ex.Message;
            return null;
        }
        finally
        {
            IsBackingUpWorld = false;
            EndInstanceActivity(instanceId);
        }
    }

    internal void ReportWorldBackupExport(bool success, string? error = null)
    {
        WorldBackupStatus = success
            ? WorldText("Backup saved and exported.", "Копия сохранена и экспортирована.")
            : WorldText("Local backup retained. Export failed: ", "Локальная копия сохранена. Ошибка экспорта: ") + error;
    }

    private static string CreateWorldBackup(string source, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(destinationDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Backup directory must not be a symbolic link.");
        var safeName = string.Concat(Path.GetFileName(source).Select(c =>
            Path.GetInvalidFileNameChars().Contains(c) || c == ':' || c == '\\' ? '_' : c));
        var stem = $"{safeName}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var final = Path.Combine(destinationDirectory, stem + ".zip");
        var partial = final + ".partial";
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = 0
        };
        try
        {
            // Refuse symlinks rather than silently producing a partial world.
            foreach (var entry in Directory.EnumerateFileSystemEntries(source, "*", options))
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("World contains a symbolic link.");
            ZipFile.CreateFromDirectory(source, partial, CompressionLevel.Fastest, includeBaseDirectory: true);
            using (var archive = ZipFile.OpenRead(partial))
            {
                if (archive.Entries.Count == 0)
                    throw new IOException("The world backup is empty.");
                foreach (var entry in archive.Entries)
                {
                    using var stream = entry.Open();
                    stream.CopyTo(Stream.Null);
                }
            }
            File.Move(partial, final);
            return final;
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    private string? GetWorldFolderPath(InstanceWorldItemViewModel? world)
    {
        if (world?.FolderPath is not { } path || _managedInstance?.IsInstalled != true)
            return null;
        var instancePath = _instances.GetInstancePathById(_managedInstance.Id);
        if (string.IsNullOrWhiteSpace(instancePath) ||
            !string.Equals(Path.GetDirectoryName(path), Path.Combine(instancePath, "UserData", "Saves"),
                StringComparison.Ordinal) || !Directory.Exists(path))
            return null;
        return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 ? path : null;
    }

    [RelayCommand]
    private async Task OpenWorldFolderAsync(InstanceWorldItemViewModel? world)
    {
        try
        {
            if (GetWorldFolderPath(world) is { } path)
                await _uriLauncher.LaunchDirectoryAsync(path);
        }
        catch (Exception ex)
        {
            InstanceContentError = ex.Message;
        }
    }

    [RelayCommand]
    private void RequestWorldDeletion(InstanceWorldItemViewModel? world)
    {
        if (world is null || !CanDeleteWorld)
            return;
        world = InstanceWorlds.FirstOrDefault(item => item.FolderPath == world.FolderPath);
        if (world is null)
            return;
        InstanceContentError = string.Empty;
        PendingWorldDeletion = world;
        IsWorldDeletionOpen = true;
    }

    [RelayCommand]
    private void CancelWorldDeletion()
    {
        if (!IsDeletingWorld)
            IsWorldDeletionOpen = false;
    }

    public void CompleteWorldDeletionClose()
    {
        if (!IsWorldDeletionOpen)
            PendingWorldDeletion = null;
    }

    [RelayCommand]
    private async Task ConfirmWorldDeletionAsync()
    {
        if (!CanDeleteWorld || PendingWorldDeletion is not { } world || _managedInstance is not { } instance)
            return;
        IsDeletingWorld = true;
        InstanceContentError = string.Empty;
        var instanceId = instance.Id;
        BeginInstanceActivity(instanceId);
        try
        {
            if (GetWorldFolderPath(world) is { } path)
                await Task.Run(() => Directory.Delete(path, recursive: true));
            if (ReferenceEquals(PendingWorldDeletion, world) &&
                string.Equals(_managedInstance?.Id, instanceId, StringComparison.Ordinal))
            {
                IsWorldDeletionOpen = false;
                await LoadInstanceWorldsAsync();
            }
        }
        catch (Exception ex)
        {
            if (string.Equals(_managedInstance?.Id, instanceId, StringComparison.Ordinal))
                InstanceContentError = ex.Message;
        }
        finally
        {
            IsDeletingWorld = false;
            EndInstanceActivity(instanceId);
        }
    }

    private void ClearInstanceWorlds()
    {
        IsWorldDeletionOpen = false;
        foreach (var world in InstanceWorlds)
            world.Dispose();
        InstanceWorlds.Clear();
    }

    private static void DisposeUnusedWorlds(
        IEnumerable<InstanceWorldItemViewModel> worlds, IReadOnlyList<InstanceWorldItemViewModel> retained)
    {
        foreach (var world in worlds)
        {
            if (!retained.Any(item => ReferenceEquals(item, world)))
                world.Dispose();
        }
    }

    private void StartWorldsSynchronization()
    {
        if (_worldsWatcher is not null || Volatile.Read(ref _isDisposed) != 0)
            return;
        var path = _managedInstance?.IsInstalled == true
            ? _instances.GetInstancePathById(_managedInstance.Id)
            : null;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return;

        try
        {
            // Watch the instance so creating UserData/Saves is observed too. On Android the instance is
            // the game's own folder, whose caches hold tens of thousands of folders on shared storage:
            // watching them all blocks the launcher for minutes, so only the worlds folder is watched.
            var watchAll = !OperatingSystem.IsAndroid();
            var watchPath = path;
            if (!watchAll)
            {
                watchPath = Path.Combine(path, "UserData", "Saves");
                Directory.CreateDirectory(watchPath);
            }
            _worldsWatcher = new FileSystemWatcher(watchPath)
            {
                IncludeSubdirectories = watchAll,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite | NotifyFilters.Size
            };
            _worldsWatcher.Created += OnWorldsFileChanged;
            _worldsWatcher.Changed += OnWorldsFileChanged;
            _worldsWatcher.Deleted += OnWorldsFileChanged;
            _worldsWatcher.Renamed += OnWorldsFileChanged;
            _worldsWatcher.Error += OnWorldsWatcherError;
            _worldsWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _worldsWatcher?.Dispose();
            _worldsWatcher = null;
            if (IsInstanceWorldsSection)
                InstanceContentError = ex.Message;
        }
    }

    private void StopWorldsSynchronization()
    {
        _worldsWatcher?.Dispose();
        _worldsWatcher = null;
        _worldsRefreshTimer.Stop();
        _worldsReadCancellation?.Cancel();
        _worldsReadCancellation?.Dispose();
        _worldsReadCancellation = null;
        _worldsReadVersion++;
        _worldsRefreshPending = false;
        IsInstanceWorldsLoading = false;
    }

    private void OnWorldsFileChanged(object sender, FileSystemEventArgs args)
    {
        if (sender is not FileSystemWatcher watcher)
            return;

        bool AffectsSaves(string path)
        {
            var relative = Path.GetRelativePath(watcher.Path, path);
            return relative == "UserData" || relative == Path.Combine("UserData", "Saves") ||
                   relative.StartsWith(Path.Combine("UserData", "Saves") + Path.DirectorySeparatorChar,
                       StringComparison.OrdinalIgnoreCase);
        }

        if (OperatingSystem.IsAndroid() || AffectsSaves(args.FullPath) || args is RenamedEventArgs renamed && AffectsSaves(renamed.OldFullPath))
            QueueWorldsRefresh(watcher);
    }

    private void OnWorldsWatcherError(object sender, ErrorEventArgs args)
        => QueueWorldsRefresh(sender, restartWatcher: true);

    private void QueueWorldsRefresh(object watcher, bool restartWatcher = false)
        => Dispatcher.UIThread.Post(() =>
        {
            if (Volatile.Read(ref _isDisposed) != 0 || !ReferenceEquals(watcher, _worldsWatcher))
                return;

            if (restartWatcher)
            {
                StopWorldsSynchronization();
                StartWorldsSynchronization();
            }
            _worldsRefreshTimer.Stop();
            _worldsRefreshTimer.Start();
        });

    private void OnWorldsRefreshTimerTick(object? sender, EventArgs args)
    {
        _worldsRefreshTimer.Stop();
        _ = LoadInstanceWorldsAsync();
    }

    private async Task LoadInstanceWorldsAsync()
    {
        if (Volatile.Read(ref _isDisposed) != 0 || _managedInstance?.IsInstalled != true)
            return;
        StartWorldsSynchronization();
        if (IsInstanceWorldsLoading)
        {
            _worldsRefreshPending = true;
            return;
        }

        var instanceId = _managedInstance.Id;
        var instancePath = _instances.GetInstancePathById(instanceId);
        if (string.IsNullOrWhiteSpace(instancePath))
            return;

        _worldsReadCancellation?.Dispose();
        _worldsReadCancellation = new CancellationTokenSource();
        var cancellationToken = _worldsReadCancellation.Token;
        var culture = CultureInfo.GetCultureInfo(_localizer.CurrentLanguage);
        var previousWorlds = InstanceWorlds.ToArray();
        var version = ++_worldsReadVersion;
        IsInstanceWorldsLoading = true;
        if (IsInstanceWorldsSection && !IsWorldDeletionOpen)
            InstanceContentError = string.Empty;
        try
        {
            var worlds = await Task.Run(
                () => ReadInstanceWorlds(instancePath, culture, previousWorlds, cancellationToken), cancellationToken);
            if (version != _worldsReadVersion || cancellationToken.IsCancellationRequested ||
                !string.Equals(_managedInstance?.Id, instanceId, StringComparison.Ordinal))
            {
                DisposeUnusedWorlds(worlds, previousWorlds);
                return;
            }

            if (!InstanceWorlds.SequenceEqual(worlds))
            {
                _instanceWorlds.ReplaceRange(worlds);
                DisposeUnusedWorlds(previousWorlds, worlds);
                OnPropertyChanged(nameof(InstanceWorldsCountText));
                OnPropertyChanged(nameof(HasInstanceWorlds));
                OnPropertyChanged(nameof(IsInstanceWorldsEmpty));
                OnPropertyChanged(nameof(IsInstanceWorldsInitialLoading));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (version == _worldsReadVersion && IsInstanceWorldsSection)
                InstanceContentError = ex.Message;
        }
        finally
        {
            if (version == _worldsReadVersion)
            {
                IsInstanceWorldsLoading = false;
                if (_worldsRefreshPending)
                {
                    _worldsRefreshPending = false;
                    _ = LoadInstanceWorldsAsync();
                }
            }
        }
    }

    private static IReadOnlyList<InstanceWorldItemViewModel> ReadInstanceWorlds(
        string instancePath, CultureInfo culture, IReadOnlyList<InstanceWorldItemViewModel> previousWorlds,
        CancellationToken cancellationToken)
    {
        var savesPath = Path.Combine(instancePath, "UserData", "Saves");
        if (!Directory.Exists(savesPath))
            return [];

        var worlds = new List<(InstanceWorldItemViewModel Item, DateTime Modified)>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        try
        {
            foreach (var path in Directory.EnumerateDirectories(savesPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var directory = new DirectoryInfo(path);
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var modified = directory.LastWriteTimeUtc;
                    long size = 0;
                    foreach (var entry in directory.EnumerateFileSystemInfos("*", options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            if (entry is FileInfo file)
                                size += file.Length;
                            if (entry.LastWriteTimeUtc > modified)
                                modified = entry.LastWriteTimeUtc;
                        }
                        catch (FileNotFoundException) { }
                    }
                    var previewFile = new FileInfo(Path.Combine(path, "preview.png"));
                    var hasPreviewFile = previewFile.Exists &&
                                         (previewFile.Attributes & FileAttributes.ReparsePoint) == 0;
                    var item = new InstanceWorldItemViewModel(directory.Name,
                        modified.ToLocalTime().ToString("g", culture), FormatBytes(size, culture),
                        PreviewPath: hasPreviewFile ? previewFile.FullName : null,
                        PreviewModifiedUtc: hasPreviewFile ? previewFile.LastWriteTimeUtc : default,
                        PreviewLength: hasPreviewFile ? previewFile.Length : 0,
                        FolderPath: directory.FullName);
                    var previous = previousWorlds.FirstOrDefault(world => world.Name == item.Name &&
                        world.LastModified == item.LastModified && world.Size == item.Size &&
                        world.PreviewPath == item.PreviewPath && world.PreviewModifiedUtc == item.PreviewModifiedUtc &&
                        world.PreviewLength == item.PreviewLength && world.FolderPath == item.FolderPath);
                    worlds.Add((previous ?? item with { Preview = LoadWorldPreview(item.PreviewPath) }, modified));
                }
                catch (DirectoryNotFoundException) { }
            }
            return worlds.OrderByDescending(world => world.Modified).Select(world => world.Item).ToArray();
        }
        catch
        {
            DisposeUnusedWorlds(worlds.Select(world => world.Item), previousWorlds);
            throw;
        }
    }

    private static Bitmap? LoadWorldPreview(string? path)
    {
        if (path is null)
            return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return DecodeInstanceIcon(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
