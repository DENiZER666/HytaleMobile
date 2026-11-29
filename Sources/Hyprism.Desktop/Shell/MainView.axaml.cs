// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Hyprism.Desktop.Controls;
using Hyprism.Desktop.Screens.Instances;
using Hyprism.Desktop.Screens.Settings;

namespace Hyprism.Desktop.Shell;

public sealed partial class MainView : UserControl
{
    private int _startupTransitionVersion;
    private bool _isSectionWarmUpStarted;
    private bool _isStartupLoadingHiding;
    private INotifyPropertyChanged? _observedViewModel;

    private ScaleTransform LauncherShellScale =>
        ((TransformGroup)LauncherShell.RenderTransform!).Children.OfType<ScaleTransform>().Single();
    private TranslateTransform LauncherShellTranslation =>
        ((TransformGroup)LauncherShell.RenderTransform!).Children.OfType<TranslateTransform>().Single();
    private ScaleTransform StartupContentScale =>
        (ScaleTransform)StartupLoadingContent.RenderTransform!;
    private ScaleTransform StartupMarkScale =>
        (ScaleTransform)StartupMark.RenderTransform!;

    public MainView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        if (OperatingSystem.IsAndroid())
            ApplyPhoneLayout();
    }

    /// <summary>
    /// A landscape phone (about 890 x 410 dp on a Galaxy S23) has a third of a desktop window's height:
    /// no window title band, a narrower sidebar with its four entries and no account card, and the
    /// Hytale logo in place of the launcher name.
    /// </summary>
    private void ApplyPhoneLayout()
    {
        LauncherShell.RowDefinitions[0].Height = new GridLength(0);
        ShellContentGrid.ColumnDefinitions[0].Width = new GridLength(166);
        ShellContentGrid.ColumnSpacing = 10;
        ShellContentGrid.Margin = new Thickness(8);
        PrimaryNavigation.Spacing = 2;
        foreach (var button in PrimaryNavigation.Children.OfType<Button>())
            button.MinHeight = 42;
        MainSceneFrame.CornerRadius = new CornerRadius(16);
        MainSceneSurface.CornerRadius = new CornerRadius(15);

        HyprismBrand.IsVisible = false;
        HytaleBrand.IsVisible = true;

        SidebarAccountCard.IsVisible = false;
        PhoneDevicePanel.IsVisible = true;
        PhoneBrandImage.Height = 42;
        HytaleBrand.Margin = new Thickness(2, 2, 2, 8);
        SizeChanged += (_, args) => AdaptPhoneShell(args.NewSize.Width, args.NewSize.Height);
        RefreshPhoneDeviceInfo();
        PhoneServersNav.IsVisible = true;
        MobileDiagnosticsButton.IsVisible = true;
        InitializeServerBookmarksLabels();
        InitializeDiagnosticsLabels();

        StartupBrandLogo.Source = new Avalonia.Media.Imaging.Bitmap(
            Avalonia.Platform.AssetLoader.Open(new Uri("avares://Hyprism.Desktop/Assets/Brands/hytale-logo.png")));
        StartupBrandLogo.Width = double.NaN;
        StartupBrandLogo.Height = 56;
        StartupBrandLabel.IsVisible = false;
    }

    private void AdaptPhoneShell(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        ShellContentGrid.ColumnDefinitions[0].Width = new GridLength(width < 620 ? 132 : width < 820 ? 150 : 166);
        ShellContentGrid.Margin = new Thickness(width < 620 ? 5 : 8);
        ShellContentGrid.ColumnSpacing = width < 620 ? 6 : 10;
        PhoneBrandImage.Height = height < 340 ? 32 : 42;
        PhoneDevicePanel.IsVisible = height >= 440;
        ServerDialogContent.MaxHeight = Math.Max(100, height - 56);
        DiagnosticsDialogContent.MaxHeight = Math.Max(100, height - 56);
        foreach (var button in PrimaryNavigation.Children.OfType<Button>())
            button.MinHeight = height < 340 ? 38 : 44;
        StartupLoadingContent.MaxWidth = Math.Max(160, Math.Min(540, width - 48));
    }

    private void RefreshPhoneDeviceInfo()
    {
#if ANDROID
        PhoneDeviceModel.Text = $"{(global::Android.OS.Build.Model)} · Android {(global::Android.OS.Build.VERSION.Release)}";
        try
        {
            var context = global::Android.App.Application.Context;
            var directory = context.GetExternalFilesDir(null);
            if (directory is not null)
            {
                using var storage = new global::Android.OS.StatFs(directory.AbsolutePath);
                PhoneDeviceStorage.Text = $"{storage.AvailableBytes / 1073741824.0:F1} GiB / {storage.TotalBytes / 1073741824.0:F1} GiB";
            }
        }
        catch (Exception)
        {
            PhoneDeviceStorage.Text = "—";
        }
#endif
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_observedViewModel is not null)
            _observedViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _observedViewModel = DataContext as INotifyPropertyChanged;
        if (_observedViewModel is not null)
            _observedViewModel.PropertyChanged += OnViewModelPropertyChanged;


        if (DataContext is IStartupLoadingState startupViewModel)
        {
            ApplyStartupLoadingState(startupViewModel.IsStartupLoading);

            if (DataContext is MainWindowViewModel { IsStartupLoading: true })
                ScheduleSectionWarmUpAfterRender();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IStartupLoadingState.IsStartupLoading) &&
            DataContext is IStartupLoadingState startupViewModel)
        {
            ApplyStartupLoadingState(startupViewModel.IsStartupLoading);
        }

    }

    private void ApplyStartupLoadingState(bool isLoading)
    {
        if (isLoading)
        {
            // The startup state is replaced once Core has finished preparing
            // the real shell view model. Keep the same visual loading run.
            if (!StartupLoadingScreen.IsVisible || _isStartupLoadingHiding)
                ShowStartupLoading();
            return;
        }

        if (StartupLoadingScreen.IsVisible)
            _ = HideStartupLoadingAsync();
        else
            ShowLauncherImmediately();
    }

    private void ShowStartupLoading()
    {
        _startupTransitionVersion++;
        _isStartupLoadingHiding = false;
        StartupLoadingScreen.IsVisible = true;
        StartupLoadingScreen.IsHitTestVisible = true;
        StartupLoadingScreen.Opacity = 1;
        LauncherShell.IsHitTestVisible = false;
        LauncherShell.Opacity = 0;
        LauncherShellScale.ScaleX = 0.975;
        LauncherShellScale.ScaleY = 0.975;
        LauncherShellTranslation.Y = 12;
        StartupLoadingContent.Opacity = 0;
        StartupBrand.Opacity = 0;
        StartupContentScale.ScaleX = 0.9;
        StartupContentScale.ScaleY = 0.9;
        StartupMarkScale.ScaleX = 1;
        StartupMarkScale.ScaleY = 1;
        StartupAnimation.Start();

        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not IStartupLoadingState { IsStartupLoading: true })
                return;

            StartupLoadingContent.Opacity = 1;
            StartupBrand.Opacity = 1;
            StartupContentScale.ScaleX = 1;
            StartupContentScale.ScaleY = 1;
        }, DispatcherPriority.Render);
    }

    private void ScheduleSectionWarmUpAfterRender()
    {
        if (_isSectionWarmUpStarted)
            return;

        Dispatcher.UIThread.Post(
            () => Dispatcher.UIThread.Post(StartSectionWarmUp, DispatcherPriority.Background),
            DispatcherPriority.Render);
    }

    private async Task HideStartupLoadingAsync()
    {
        var transitionVersion = ++_startupTransitionVersion;
        _isStartupLoadingHiding = true;
        StartupLoadingScreen.IsHitTestVisible = false;
        StartupLoadingContent.Opacity = 0;
        StartupBrand.Opacity = 0;
        StartupContentScale.ScaleX = 0.96;
        StartupContentScale.ScaleY = 0.96;
        StartupMarkScale.ScaleX = 1.08;
        StartupMarkScale.ScaleY = 1.08;
        StartupLoadingScreen.Opacity = 0;
        RevealLauncherShell();

        await Task.Delay(440);
        if (transitionVersion != _startupTransitionVersion ||
            DataContext is IStartupLoadingState { IsStartupLoading: true })
        {
            return;
        }

        StartupLoadingScreen.IsVisible = false;
        _isStartupLoadingHiding = false;
        LauncherShell.IsHitTestVisible = true;
        StartupAnimation.Stop();
    }

    internal async Task RevealLauncherFromOnboardingAsync(OnboardingViewModel onboarding)
    {
        if (DataContext is not MainWindowViewModel { Onboarding: var current } ||
            !ReferenceEquals(current, onboarding))
            return;

        var shellTransitions = LauncherShell.Transitions;
        var scaleTransitions = LauncherShellScale.Transitions;
        var translationTransitions = LauncherShellTranslation.Transitions;
        LauncherShell.Transitions = null;
        LauncherShellScale.Transitions = null;
        LauncherShellTranslation.Transitions = null;
        LauncherShell.IsHitTestVisible = false;
        LauncherShell.Opacity = 0;
        LauncherShellScale.ScaleX = 0.975;
        LauncherShellScale.ScaleY = 0.975;
        LauncherShellTranslation.Y = 12;
        LauncherShell.Transitions = shellTransitions;
        LauncherShellScale.Transitions = scaleTransitions;
        LauncherShellTranslation.Transitions = translationTransitions;

        OnboardingScreen.IsHitTestVisible = false;
        OnboardingScreen.Opacity = 0;
        RevealLauncherShell();

        await Task.Delay(440);
        if (DataContext is MainWindowViewModel { Onboarding: var active } &&
            ReferenceEquals(active, onboarding))
        {
            onboarding.FinishCompletion();
            OnboardingScreen.Opacity = 1;
            LauncherShell.IsHitTestVisible = true;
        }
    }

    private void RevealLauncherShell()
    {
        LauncherShell.Opacity = 1;
        LauncherShellScale.ScaleX = 1;
        LauncherShellScale.ScaleY = 1;
        LauncherShellTranslation.Y = 0;
    }

    private void ShowLauncherImmediately()
    {
        _startupTransitionVersion++;
        _isStartupLoadingHiding = false;
        StartupLoadingScreen.IsVisible = false;
        StartupLoadingScreen.IsHitTestVisible = false;
        StartupLoadingScreen.Opacity = 0;
        StartupBrand.Opacity = 0;
        LauncherShell.IsHitTestVisible = true;
        LauncherShell.Opacity = 1;
        LauncherShellScale.ScaleX = 1;
        LauncherShellScale.ScaleY = 1;
        LauncherShellTranslation.Y = 0;
        StartupAnimation.Stop();
    }

    private void StartSectionWarmUp()
    {
        if (OperatingSystem.IsAndroid() || _isSectionWarmUpStarted ||
            DataContext is not MainWindowViewModel { IsStartupLoading: true })
            return;

        _isSectionWarmUpStarted = true;
        _ = WarmUpDeferredSectionsAsync();
    }

    private async Task WarmUpDeferredSectionsAsync()
        => await WarmUpDeferredSections(MainSceneSurface);

    internal static async Task WarmUpDeferredSections(Visual root)
    {
        var deferredControls = root.GetVisualDescendants()
            .OfType<DeferredContentControl>()
            .ToArray();
        foreach (var control in deferredControls)
        {
            if (control.IsActive)
                continue;

            control.BeginPreWarm();
            // Yield below the render priority so the layout pass builds the
            // section while the loading animation keeps moving, then hide it
            // again before the next section
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            control.EndPreWarm();
        }
    }


    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && MobileDiagnosticsOverlay.IsVisible)
        {
            MobileDiagnosticsOverlay.IsVisible = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && ServerBookmarksOverlay.IsVisible)
        {
            ServerBookmarksOverlay.IsVisible = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape &&
            DataContext is MainWindowViewModel { IsInstances: true } &&
            this.GetVisualDescendants()
                .OfType<InstancesView>()
                .FirstOrDefault()
                ?.TryNavigateBack() == true)
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape &&
            DataContext is MainWindowViewModel { IsSettings: true } &&
            this.GetVisualDescendants()
                .OfType<SettingsView>()
                .FirstOrDefault()
                ?.TryCloseCompactContent() == true)
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape &&
            DataContext is MainWindowViewModel { IsNews: true, News: { HasSelectedNewsItem: true } } viewModel)
        {
            viewModel.News.CloseNewsArticleCommand.Execute(null);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
