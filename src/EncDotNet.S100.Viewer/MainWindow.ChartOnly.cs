using Avalonia.Controls;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer;

// Chart Only and full screen, two independent switches. Chart Only
// (View › Appearance › Chart Only) hides the in-window menu bar here; the
// layout view model hides the activity bar, docks, Time HUD and status bar.
// Escape leaves it through MainViewModel.EscapeCommand. Full screen is the
// window state: View › Full Screen (F11) on Windows and Linux, the system's
// View › Enter Full Screen on macOS.
public partial class MainWindow
{
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private bool _syncingFullScreen;

    /// <summary>
    /// The Chart Only shortcut as the user would press it: ⇧⌘F on macOS,
    /// Ctrl+Shift+F elsewhere.
    /// </summary>
    internal static string ChartOnlyShortcutText => OperatingSystem.IsMacOS() ? "⇧⌘F" : "Ctrl+Shift+F";

    /// <summary>
    /// Follows <see cref="ShellLayoutViewModel.IsChartOnly"/> with the
    /// in-window menu bar, and keeps
    /// <see cref="ShellLayoutViewModel.IsWindowFullScreen"/> and the window
    /// state in step both ways.
    /// </summary>
    private void InitializeChartOnly()
    {
        _viewModel.Layout.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellLayoutViewModel.IsChartOnly))
                ApplyChartOnly(_viewModel.Layout.IsChartOnly);
            else if (e.PropertyName == nameof(ShellLayoutViewModel.IsWindowFullScreen))
                ApplyWindowFullScreen(_viewModel.Layout.IsWindowFullScreen);
        };

        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty || _syncingFullScreen)
                return;
            // The system took the window in or out of full screen (the macOS
            // green button or View › Enter Full Screen, a window manager).
            UpdateTitleBarForFullScreen();
            if (WindowState == WindowState.Minimized)
                return;
            _syncingFullScreen = true;
            try
            {
                _viewModel.Layout.IsWindowFullScreen = WindowState == WindowState.FullScreen;
            }
            finally
            {
                _syncingFullScreen = false;
            }
        };
    }

    private void ApplyChartOnly(bool on)
    {
        InWindowMenuBar.IsVisible = !on && !OperatingSystem.IsMacOS();
        if (on)
            AnnounceChartOnly();
    }

    private void ApplyWindowFullScreen(bool on)
    {
        if (_syncingFullScreen || on == (WindowState == WindowState.FullScreen))
            return;
        _syncingFullScreen = true;
        try
        {
            if (on)
            {
                _stateBeforeFullScreen = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
                WindowState = WindowState.FullScreen;
            }
            else
            {
                WindowState = _stateBeforeFullScreen;
            }
            UpdateTitleBarForFullScreen();
        }
        finally
        {
            _syncingFullScreen = false;
        }
    }

    // A full-screen window has no use for the title bar on Windows and Linux;
    // macOS manages its own full-screen title bar.
    private void UpdateTitleBarForFullScreen()
    {
        if (!OperatingSystem.IsMacOS())
            IsTitleBarVisible = WindowState != WindowState.FullScreen;
    }

    private void AnnounceChartOnly()
    {
        var message = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            Strings.ChartOnly_EnteredMessageFormat,
            ChartOnlyShortcutText);
        if (App.Services.GetService<INotificationService>() is not { } notifications)
            return;
        notifications.Create(Strings.ChartOnly_EnteredTitle)
            .WithSeverity(NotificationSeverity.Info)
            .WithContent(message)
            .WithAction(Strings.ChartOnly_Exit, () => _viewModel.Layout.IsChartOnly = false)
            .AutoDismiss(TimeSpan.FromSeconds(4))
            .Show();
        notifications.Announce(message);
    }
}
