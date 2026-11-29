// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Hyprism.Desktop.Screens.Instances;

public sealed partial class InstanceOverviewView : UserControl
{
    public InstanceOverviewView()
    {
        InitializeComponent();
        if (OperatingSystem.IsAndroid())
        {
            ApplyMobileOverview();
            SizeChanged += (_, args) => AdaptMobileOverview(args.NewSize.Width);
        }
    }

    private void ApplyMobileOverview()
    {
        InstanceHubContent.Margin = new Thickness(14, 10, 14, 16);
        InstanceHubContent.Spacing = 12;
        InstanceSummaryPanel.Spacing = 10;
        OverviewGameIcon.Width = 76;
        OverviewGameIcon.Height = 76;
        OverviewGameTitle.FontSize = 22;
        CompactInstancePrimaryAction.MinHeight = 44;
        CompactInstancePrimaryAction.MinWidth = 144;
        WideInstancePrimaryAction.MinHeight = 44;
        WideInstancePrimaryAction.MinWidth = 144;
    }

    private void AdaptMobileOverview(double width)
    {
        if (width <= 0) return;
        var narrow = width < 480;
        InstanceHubContent.Margin = new Thickness(narrow ? 8 : 14, 8, narrow ? 8 : 14, 12);
        InstanceHubContent.Spacing = narrow ? 8 : 12;
        InstanceSummaryPanel.Spacing = narrow ? 6 : 10;
        OverviewGameIcon.Width = OverviewGameIcon.Height = narrow ? 56 : 76;
        OverviewGameTitle.FontSize = narrow ? 18 : 22;
        CompactInstancePrimaryAction.MinWidth = WideInstancePrimaryAction.MinWidth = narrow ? 108 : 144;
    }

    public Grid HubScreen => InstanceHubScreen;

    public StackPanel HubContent => InstanceHubContent;

    public Border CompactToolbar => CompactInstanceToolbar;

    public event Action<object?, RoutedEventArgs>? BackRequested;

    private void OnCompactInstanceBackClicked(object? sender, RoutedEventArgs args)
        => BackRequested?.Invoke(sender, args);

    private void OnManagedInstanceActionPointerExited(object? sender, PointerEventArgs args)
    {
        if (DataContext is InstancesViewModel viewModel)
            viewModel.ArmManagedInstanceCancellation();
    }

    private void OnCloseCompactInstanceMenuClicked(object? sender, RoutedEventArgs args)
        => CompactInstanceMenuPopup.IsRequestedOpen = false;

    private void OnToggleCompactInstanceMenuClicked(object? sender, RoutedEventArgs args)
        => CompactInstanceMenuPopup.IsRequestedOpen = !CompactInstanceMenuPopup.IsRequestedOpen;
}
