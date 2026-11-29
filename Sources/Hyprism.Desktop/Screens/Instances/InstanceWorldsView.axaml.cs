// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Hyprism.Desktop.Screens.Instances;

public sealed partial class InstanceWorldsView : UserControl
{
    private InstanceWorldItemViewModel? _optionsWorld;

    public InstanceWorldsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => CloseOptionsMenu();
        if (OperatingSystem.IsAndroid())
        {
            Classes.Set("compactWorlds", true);
            SizeChanged += (_, args) => Classes.Set("compactWorlds", args.NewSize.Width < 620);
        }
    }

    public bool CloseOptionsMenu()
    {
        var wasOpen = WorldOptionsPopup.IsRequestedOpen;
        WorldOptionsPopup.IsRequestedOpen = false;
        _optionsWorld = null;
        return wasOpen;
    }

    private void OnWorldOptionsClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if (sender is not Button { DataContext: InstanceWorldItemViewModel world } button)
            return;
        var wasOpen = WorldOptionsPopup.IsRequestedOpen && ReferenceEquals(WorldOptionsPopup.PlacementTarget, button);
        CloseOptionsMenu();
        if (wasOpen)
            return;
        _optionsWorld = world;
        WorldOptionsPopup.PlacementTarget = button;
        WorldOptionsPopup.IsRequestedOpen = true;
    }

    private void OnOpenWorldFolderClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        var world = _optionsWorld;
        CloseOptionsMenu();
        (DataContext as InstancesViewModel)?.OpenWorldFolderCommand.Execute(world);
    }

    private async void OnBackupWorldClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        var world = _optionsWorld;
        CloseOptionsMenu();
        if (DataContext is not InstancesViewModel vm) return;
        var path = await vm.BackupWorldAsync(world);
        if (path is null) return;
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null || !storage.CanSave) return;
            var target = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = Path.GetFileName(path),
                DefaultExtension = "zip",
                FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"], MimeTypes = ["application/zip"] }]
            });
            if (target is null) return;
            using (target)
            {
                var local = target.TryGetLocalPath();
                if (local is not null && Path.GetFullPath(local) == Path.GetFullPath(path)) return;
                await using var source = File.OpenRead(path);
                await using var destination = await target.OpenWriteAsync();
                if (destination.CanSeek) destination.SetLength(0);
                await source.CopyToAsync(destination);
            }
            vm.ReportWorldBackupExport(true);
        }
        catch (Exception ex)
        {
            vm.ReportWorldBackupExport(false, ex.Message);
        }
    }

    private async void OnImportWorldClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if (DataContext is not InstancesViewModel vm || !vm.CanImportWorld) return;
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null || !storage.CanOpen) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = vm.WorldImportLabel,
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"], MimeTypes = ["application/zip"] }]
            });
            if (files.FirstOrDefault() is not { } file) return;
            using (file)
            {
                await using var input = await file.OpenReadAsync();
                await vm.ImportWorldArchiveAsync(input, file.Name);
            }
        }
        catch (Exception ex) { vm.WorldBackupStatus = ex.Message; }
    }

    private async void OnDuplicateWorldClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        var world = _optionsWorld;
        CloseOptionsMenu();
        if (DataContext is InstancesViewModel vm) await vm.DuplicateWorldAsync(world);
    }

    private void OnDeleteWorldClicked(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        var world = _optionsWorld;
        CloseOptionsMenu();
        (DataContext as InstancesViewModel)?.RequestWorldDeletionCommand.Execute(world);
    }
}
