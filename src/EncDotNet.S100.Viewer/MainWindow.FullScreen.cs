using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer;

// The full-screen chart (View › Full-Screen Chart, F11): the window goes full
// screen and drops its title bar and menu bar. The layout view model hides the
// activity bar, docks, Time HUD and status bar.
public partial class MainWindow
{
    private WindowState _stateBeforeFullScreenChart = WindowState.Normal;
    private bool _applyingFullScreenChart;

    /// <summary>
    /// The full-screen chart's shortcut as the user would press it: ⌃⌘F on
    /// macOS, F11 elsewhere.
    /// </summary>
    internal static string FullScreenChartShortcutText => OperatingSystem.IsMacOS() ? "⌃⌘F" : "F11";

    /// <summary>
    /// Follows <see cref="ShellLayoutViewModel.IsFullScreenChart"/> with the
    /// window state and the window's own chrome, and turns it off when the
    /// window leaves full screen some other way (the macOS green button, the
    /// system's full-screen popover).
    /// </summary>
    private void InitializeFullScreenChart()
    {
        _viewModel.Layout.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellLayoutViewModel.IsFullScreenChart))
                ApplyFullScreenChart(_viewModel.Layout.IsFullScreenChart);
        };

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty
                && !_applyingFullScreenChart
                && _viewModel.Layout.IsFullScreenChart
                && WindowState != WindowState.FullScreen
                && WindowState != WindowState.Minimized)
            {
                _viewModel.Layout.IsFullScreenChart = false;
            }
        };

        // Escape leaves the full-screen chart once nothing nearer wants it: a
        // map tool, a dock over the map, a dialog or a text box keep it.
        AddHandler(KeyDownEvent, OnFullScreenChartKeyDown, RoutingStrategies.Tunnel);
    }

    private void ApplyFullScreenChart(bool on)
    {
        _applyingFullScreenChart = true;
        try
        {
            if (on)
            {
                _stateBeforeFullScreenChart = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
                IsTitleBarVisible = false;
                InWindowMenuBar.IsVisible = false;
                WindowState = WindowState.FullScreen;
            }
            else
            {
                IsTitleBarVisible = true;
                InWindowMenuBar.IsVisible = !OperatingSystem.IsMacOS();
                // A window that was full screen already (macOS) stays full screen.
                if (WindowState == WindowState.FullScreen)
                    WindowState = _stateBeforeFullScreenChart;
            }
        }
        finally
        {
            _applyingFullScreenChart = false;
        }

        if (on)
            AnnounceFullScreenChart();
    }

    private void AnnounceFullScreenChart()
    {
        var message = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            Strings.FullScreen_EnteredMessageFormat,
            FullScreenChartShortcutText);
        if (App.Services.GetService<INotificationService>() is not { } notifications)
            return;
        notifications.Create(Strings.FullScreen_EnteredTitle)
            .WithSeverity(NotificationSeverity.Info)
            .WithContent(message)
            .WithAction(Strings.FullScreen_Exit, () => _viewModel.Layout.IsFullScreenChart = false)
            .AutoDismiss(TimeSpan.FromSeconds(4))
            .Show();
        notifications.Announce(message);
    }

    private void OnFullScreenChartKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled
            || e.Key != Key.Escape
            || e.KeyModifiers != KeyModifiers.None
            || !_viewModel.Layout.IsFullScreenChart
            || _viewModel.MapTools.Tools.ActiveTool is not null
            || Tools.RouteEditorKeys.IsTextInputFocused(this))
        {
            return;
        }

        _viewModel.Layout.IsFullScreenChart = false;
        e.Handled = true;
    }
}
