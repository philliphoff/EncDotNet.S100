using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Services;
using ShadUI;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The window's app-level commands: the light/dark theme toggle and the
/// Report Feedback and About dialogs, shown through the ShadUI dialog manager.
/// </summary>
internal sealed class AppCommandsViewModel : ViewModelBase
{
    private readonly IThemeService _theme;
    private readonly ShadUI.DialogManager _dialogManager;
    private readonly Func<FeedbackDialogViewModel> _feedbackDialogFactory;
    private readonly Func<AboutDialogViewModel> _aboutDialogFactory;
    private readonly Func<ExportChartSheetDialogViewModel>? _exportChartSheetDialogFactory;

    public AppCommandsViewModel(
        IThemeService themeService,
        ShadUI.DialogManager dialogManager,
        Func<FeedbackDialogViewModel> feedbackDialogFactory,
        Func<AboutDialogViewModel> aboutDialogFactory,
        Func<ExportChartSheetDialogViewModel>? exportChartSheetDialogFactory = null)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(dialogManager);
        ArgumentNullException.ThrowIfNull(feedbackDialogFactory);
        ArgumentNullException.ThrowIfNull(aboutDialogFactory);

        _theme = themeService;
        _dialogManager = dialogManager;
        _feedbackDialogFactory = feedbackDialogFactory;
        _aboutDialogFactory = aboutDialogFactory;
        _exportChartSheetDialogFactory = exportChartSheetDialogFactory;
        DialogManager = dialogManager;
        _isDarkTheme = themeService.IsDarkTheme;

        ToggleThemeCommand = new RelayCommand(() => IsDarkTheme = _theme.ToggleTheme());
        ShowFeedbackCommand = new AsyncRelayCommand(() => ShowFeedbackAsync(error: null));
        ReportErrorCommand = new AsyncRelayCommand<ErrorCode>(ShowFeedbackAsync);
        ShowAboutCommand = new AsyncRelayCommand(ShowAboutAsync);
        ShowExportChartSheetCommand = new RelayCommand(ShowExportChartSheet, () => _exportChartSheetDialogFactory is not null);

        // Keep IsDarkTheme in sync when the theme is changed via paths
        // other than ToggleThemeCommand (e.g. the SettingsView chrome
        // selector, which routes through IThemeService.SetTheme).
        _theme.ThemeChanged += (_, _) => IsDarkTheme = _theme.IsDarkTheme;
    }

    private bool _isDarkTheme;
    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        private set => SetProperty(ref _isDarkTheme, value);
    }

    public ICommand ToggleThemeCommand { get; }

    /// <summary>
    /// ShadUI dialog manager bound by the main window's
    /// <c>DialogHost</c>; used to present the feedback dialog and any
    /// future modal dialogs.
    /// </summary>
    public ShadUI.DialogManager DialogManager { get; }

    /// <summary>
    /// Opens the "Report Feedback" modal dialog. Triggered from the
    /// app-bar button and the Help menu.
    /// </summary>
    public ICommand ShowFeedbackCommand { get; }

    /// <summary>
    /// Opens the "Report Feedback" dialog for the <see cref="ErrorCode"/> in
    /// its parameter. Triggered from an error's notification.
    /// </summary>
    public ICommand ReportErrorCommand { get; }

    /// <summary>
    /// Opens the "About" modal dialog (version info + update check).
    /// Triggered from the Help menu.
    /// </summary>
    public ICommand ShowAboutCommand { get; }

    /// <summary>
    /// Opens the "Export Chart Sheet" modal dialog to save the active view as a
    /// framed PDF or PNG paper-chart sheet. Triggered from the File menu, the
    /// Display settings popover, and Cmd+Shift+E / Ctrl+Shift+E.
    /// </summary>
    public ICommand ShowExportChartSheetCommand { get; }

    private void ShowExportChartSheet()
    {
        if (_exportChartSheetDialogFactory is not { } factory)
            return;

        var dialog = factory();
        _dialogManager.CreateDialog(dialog)
            .Dismissible()
            .WithMaxWidth(520)
            .Show();
    }

    /// <summary>
    /// Collects diagnostics + an optional screenshot, then presents the
    /// feedback dialog via the ShadUI dialog manager.
    /// </summary>
    private async Task ShowFeedbackAsync(ErrorCode? error)
    {
        var dialog = _feedbackDialogFactory();
        await dialog.InitializeAsync(error);
        _dialogManager.CreateDialog(dialog)
            .Dismissible()
            .WithMaxWidth(660)
            .Show();
    }

    private async Task ShowAboutAsync()
    {
        var dialog = _aboutDialogFactory();
        _dialogManager.CreateDialog(dialog)
            .Dismissible()
            .WithMaxWidth(480)
            .Show();

        // Kick off the (throttled) update check after the dialog is shown so
        // the UI appears immediately and the network call resolves into it.
        await dialog.InitializeAsync().ConfigureAwait(true);
    }
}
