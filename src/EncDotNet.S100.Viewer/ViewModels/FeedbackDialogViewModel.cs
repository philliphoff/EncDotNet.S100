using System.Globalization;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using ShadUI;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// View-model backing the "Report Feedback" modal dialog. Collects a
/// diagnostic snapshot plus an optional screenshot, lets the user review
/// and amend it, and submits via <see cref="IFeedbackService"/>.
/// </summary>
/// <remarks>
/// The dialog is hosted by ShadUI's <see cref="DialogManager"/>; the
/// view-model closes itself through that manager on submit or cancel.
/// </remarks>
internal sealed class FeedbackDialogViewModel : ViewModelBase
{
    private readonly DialogManager _dialogManager;
    private readonly IFeedbackService _feedbackService;
    private readonly INotificationService _notifications;

    private FeedbackReport? _report;
    private byte[]? _screenshotPng;

    public FeedbackDialogViewModel(
        DialogManager dialogManager,
        IFeedbackService feedbackService,
        INotificationService notifications)
    {
        ArgumentNullException.ThrowIfNull(dialogManager);
        ArgumentNullException.ThrowIfNull(feedbackService);
        ArgumentNullException.ThrowIfNull(notifications);

        _dialogManager = dialogManager;
        _feedbackService = feedbackService;
        _notifications = notifications;

        SubmitCommand = new AsyncRelayCommand(SubmitAsync, () => !IsBusy);
        CancelCommand = new RelayCommand(Cancel);
    }

    private string _userMessage = string.Empty;
    /// <summary>The free-form feedback the user typed.</summary>
    public string UserMessage
    {
        get => _userMessage;
        set => SetProperty(ref _userMessage, value);
    }

    private bool _includeScreenshot;
    /// <summary>
    /// Whether the captured screenshot is included on submit. Off until the
    /// user chooses it: it can show their position, routes and other vessels.
    /// </summary>
    public bool IncludeScreenshot
    {
        get => _includeScreenshot;
        set => SetProperty(ref _includeScreenshot, value);
    }

    private Bitmap? _screenshotImage;
    /// <summary>Decoded screenshot for preview, or <see langword="null"/>
    /// when none was captured.</summary>
    public Bitmap? ScreenshotImage
    {
        get => _screenshotImage;
        private set
        {
            if (SetProperty(ref _screenshotImage, value))
                OnPropertyChanged(nameof(HasScreenshot));
        }
    }

    /// <summary>True when a screenshot was captured and can be previewed.</summary>
    public bool HasScreenshot => _screenshotImage is not null;

    private string _issueDetails = string.Empty;
    /// <summary>The technical summary for the public GitHub page, before it's cut to fit.</summary>
    public string IssueDetails
    {
        get => _issueDetails;
        private set => SetProperty(ref _issueDetails, value);
    }

    private string _rawDiagnostics = string.Empty;
    /// <summary>The exact diagnostics JSON saved in the bundle.</summary>
    public string RawDiagnostics
    {
        get => _rawDiagnostics;
        private set => SetProperty(ref _rawDiagnostics, value);
    }

    private string _rawLogs = string.Empty;
    /// <summary>
    /// The recent log entries, as written to <c>logs.txt</c> in the bundle
    /// (#1080); empty when nothing was logged.
    /// </summary>
    public string RawLogs
    {
        get => _rawLogs;
        private set
        {
            if (SetProperty(ref _rawLogs, value))
                OnPropertyChanged(nameof(HasRawLogs));
        }
    }

    /// <summary>Whether the report carries any log entries.</summary>
    public bool HasRawLogs => _rawLogs.Length > 0;

    private bool _isRawDataExpanded;
    /// <summary>Whether the raw-data disclosure section is expanded.</summary>
    public bool IsRawDataExpanded
    {
        get => _isRawDataExpanded;
        set => SetProperty(ref _isRawDataExpanded, value);
    }

    private bool _isBusy;
    /// <summary>True while a submission is in flight.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                ((AsyncRelayCommand)SubmitCommand).NotifyCanExecuteChanged();
        }
    }

    /// <summary>Submits the feedback (saves a bundle + opens a GitHub issue).</summary>
    public ICommand SubmitCommand { get; }

    /// <summary>Dismisses the dialog without submitting.</summary>
    public ICommand CancelCommand { get; }

    /// <summary>
    /// Gathers diagnostics and the screenshot. Call once before showing
    /// the dialog.
    /// </summary>
    public async Task InitializeAsync()
    {
        var result = await _feedbackService.CollectAsync().ConfigureAwait(true);
        _report = result.Report;
        _screenshotPng = result.ScreenshotPng;
        IssueDetails = result.Report.ToIssueText();
        RawDiagnostics = result.Report.ToJson();
        RawLogs = result.Report.LogsToText();

        if (_screenshotPng is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(_screenshotPng);
                ScreenshotImage = new Bitmap(stream);
            }
            catch
            {
                ScreenshotImage = null;
            }
        }
    }

    private async Task SubmitAsync()
    {
        if (_report is null)
            return;

        IsBusy = true;
        try
        {
            var screenshot = IncludeScreenshot ? _screenshotPng : null;
            var result = await _feedbackService
                .SubmitAsync(new FeedbackSubmitRequest(_report, UserMessage, screenshot))
                .ConfigureAwait(true);

            _notifications.Create(Strings.Feedback_SubmittedTitle)
                .WithSeverity(NotificationSeverity.Success)
                .WithContent(SubmittedText(result))
                .Show();

            _dialogManager.Close(this, new CloseDialogOptions { Success = true });
        }
        catch (Exception ex)
        {
            _notifications.Create(Strings.Feedback_SubmitFailedTitle)
                .WithSeverity(NotificationSeverity.Error)
                .WithContent(ex.Message)
                .Show();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>What to do next on the GitHub page, given what was saved and copied.</summary>
    internal static string SubmittedText(FeedbackSubmitResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Name the loose screenshot.png (the reliable drag-and-drop source)
        // when one was written; otherwise the bundle.
        var text = result.ScreenshotPath is { } screenshot
            ? string.Format(
                CultureInfo.CurrentCulture,
                result.ScreenshotOnClipboard ? Strings.Feedback_SubmittedBodyClipboard : Strings.Feedback_SubmittedBody,
                screenshot)
            : string.Format(CultureInfo.CurrentCulture, Strings.Feedback_SubmittedBodyNoScreenshot, result.BundlePath);

        if (!result.MessageShortened)
            return text;

        var message = result.MessageOnClipboard
            ? Strings.Feedback_MessageOnClipboard
            : string.Format(CultureInfo.CurrentCulture, Strings.Feedback_MessageInZip, result.BundlePath);
        return text + "\n\n" + message;
    }

    private void Cancel() => _dialogManager.Close(this);
}
