using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using ShadUI;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// View-model backing the "Report Feedback" modal dialog. The user says what
/// kind of feedback it is, writes it, and sees and can change every text that
/// goes with it. Then it continues on GitHub, or is copied or saved.
/// </summary>
/// <remarks>
/// The dialog is hosted by ShadUI's <see cref="DialogManager"/>; the
/// view-model closes itself through that manager when it continues on GitHub
/// or is cancelled. Copying and saving leave it open.
/// </remarks>
internal sealed class FeedbackDialogViewModel : ViewModelBase
{
    private readonly DialogManager _dialogManager;
    private readonly IFeedbackService _feedbackService;
    private readonly INotificationService _notifications;

    private byte[]? _screenshotPng;
    private string _version = string.Empty;
    private string _problemDetails = string.Empty;
    private FeedbackSectionViewModel? _logs;

    public FeedbackDialogViewModel(
        DialogManager dialogManager,
        IFeedbackService feedbackService,
        INotificationService notifications,
        IUrlOpener urls)
    {
        ArgumentNullException.ThrowIfNull(dialogManager);
        ArgumentNullException.ThrowIfNull(feedbackService);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(urls);

        _dialogManager = dialogManager;
        _feedbackService = feedbackService;
        _notifications = notifications;

        ContinueCommand = new AsyncRelayCommand(() => RunAsync(ContinueAsync), () => !IsBusy);
        CopyCommand = new AsyncRelayCommand(() => RunAsync(CopyAsync), () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(() => RunAsync(SaveAsync), () => !IsBusy);
        CancelCommand = new RelayCommand(Cancel);
        PrivacyCommand = new RelayCommand(() => urls.Open(ProductLinks.PrivacyUrl));
    }

    private FeedbackKind _kind = FeedbackKind.Problem;
    /// <summary>What the user wants to say.</summary>
    public FeedbackKind Kind
    {
        get => _kind;
        set
        {
            if (!SetProperty(ref _kind, value))
                return;
            OnPropertyChanged(nameof(IsProblem));
            OnPropertyChanged(nameof(IsIdea));
            OnPropertyChanged(nameof(IsQuestion));
            OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(MessagePlaceholder));
        }
    }

    /// <summary>Whether something went wrong; only then does the report have more than the version.</summary>
    public bool IsProblem
    {
        get => _kind == FeedbackKind.Problem;
        set { if (value) Kind = FeedbackKind.Problem; }
    }

    /// <summary>Whether it's an idea.</summary>
    public bool IsIdea
    {
        get => _kind == FeedbackKind.Idea;
        set { if (value) Kind = FeedbackKind.Idea; }
    }

    /// <summary>Whether it's a question.</summary>
    public bool IsQuestion
    {
        get => _kind == FeedbackKind.Question;
        set { if (value) Kind = FeedbackKind.Question; }
    }

    private string _userMessage = string.Empty;
    /// <summary>The user's own words.</summary>
    public string UserMessage
    {
        get => _userMessage;
        set => SetProperty(ref _userMessage, value);
    }

    /// <summary>What to write, for the kind of feedback.</summary>
    public string MessagePlaceholder => _kind switch
    {
        FeedbackKind.Idea => Strings.Feedback_IdeaPlaceholder,
        FeedbackKind.Question => Strings.Feedback_QuestionPlaceholder,
        _ => Strings.Feedback_ProblemPlaceholder,
    };

    /// <summary>
    /// The technical details that go with the message: for an idea or a
    /// question only the version. The user can change them, and a change is
    /// kept when they choose another kind and come back.
    /// </summary>
    public string Details
    {
        get => IsProblem ? _problemDetails : _version;
        set => SetProperty(ref IsProblem ? ref _problemDetails : ref _version, value);
    }

    private ImmutableArray<FeedbackSectionViewModel> _sections = [];
    /// <summary>What the user can add to a problem; empty until <see cref="InitializeAsync"/>.</summary>
    public ImmutableArray<FeedbackSectionViewModel> Sections
    {
        get => _sections;
        private set => SetProperty(ref _sections, value);
    }

    private bool _includeScreenshot;
    /// <summary>
    /// Whether the captured screenshot is included. Off until the user chooses
    /// it: it can show their position, routes and other vessels.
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

    private bool _isBusy;
    /// <summary>True while a command runs.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
                return;
            foreach (var command in new[] { ContinueCommand, CopyCommand, SaveCommand })
                ((AsyncRelayCommand)command).NotifyCanExecuteChanged();
        }
    }

    /// <summary>Opens the filled-in GitHub page and closes the dialog.</summary>
    public ICommand ContinueCommand { get; }

    /// <summary>Copies the report; nothing is sent.</summary>
    public ICommand CopyCommand { get; }

    /// <summary>Saves the report to a file; nothing is sent.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Closes the dialog.</summary>
    public ICommand CancelCommand { get; }

    /// <summary>Opens the privacy page in the browser, and leaves the dialog open.</summary>
    public ICommand PrivacyCommand { get; }

    /// <summary>The report as it stands in the dialog, without anything that isn't shown or chosen.</summary>
    internal FeedbackDraft Draft
    {
        get
        {
            var details = Details.Trim();
            string? logs = null;
            if (IsProblem)
            {
                foreach (var section in _sections.Where(s => s.IsIncluded && s.Text.Trim().Length > 0))
                {
                    if (ReferenceEquals(section, _logs))
                        logs = section.Text;
                    else
                        details += $"\n\n{section.ReportHeading}:\n{section.Text.Trim()}";
                }
            }

            return new FeedbackDraft(_kind, UserMessage, details, logs, IncludeScreenshot ? _screenshotPng : null);
        }
    }

    /// <summary>Collects the report and the screenshot. Call once before showing the dialog.</summary>
    /// <param name="error">The error the user reports, when they started from one.</param>
    public async Task InitializeAsync(ErrorCode? error = null)
    {
        var result = await _feedbackService.CollectAsync(error).ConfigureAwait(true);
        var report = result.Report;
        _version = report.Version;
        _problemDetails = report.ProblemDetails;
        OnPropertyChanged(nameof(Details));

        var sections = ImmutableArray.CreateBuilder<FeedbackSectionViewModel>();
        if (report.MapArea is { } area)
            sections.Add(new(Strings.Feedback_IncludeMapArea, note: null, "Map area", area));
        if (report.DatasetNames is { } names)
            sections.Add(new(Strings.Feedback_IncludeDatasetNames, note: null, "Datasets", names));
        if (report.Logs is { } logs)
            sections.Add(_logs = new(Strings.Feedback_IncludeLogs, Strings.Feedback_LogsNote, "Logs", logs));
        Sections = sections.ToImmutable();

        _screenshotPng = result.ScreenshotPng;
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

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action().ConfigureAwait(true);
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

    private async Task ContinueAsync()
    {
        var result = await _feedbackService.ContinueOnGitHubAsync(Draft).ConfigureAwait(true);
        _notifications.Create(Strings.Feedback_SubmittedTitle)
            .WithSeverity(NotificationSeverity.Success)
            .WithContent(NextSteps(result))
            .Show();
        _dialogManager.Close(this, new CloseDialogOptions { Success = true });
    }

    private async Task CopyAsync()
    {
        var copied = await _feedbackService.CopyAsync(Draft).ConfigureAwait(true);
        _notifications.Create(copied ? Strings.Feedback_CopiedTitle : Strings.Feedback_CopyFailedTitle)
            .WithSeverity(copied ? NotificationSeverity.Success : NotificationSeverity.Error)
            .Show();
    }

    private async Task SaveAsync()
    {
        if (await _feedbackService.SaveAsync(Draft).ConfigureAwait(true) is not { } path)
            return;

        _notifications.Create(Strings.Feedback_SavedTitle)
            .WithSeverity(NotificationSeverity.Success)
            .WithContent(path)
            .Show();
    }

    /// <summary>What to do next on the GitHub page, given what was saved and copied.</summary>
    internal static string NextSteps(FeedbackGitHubResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var steps = new List<string>
        {
            result.ScreenshotPath is not { } screenshot
                ? Strings.Feedback_GitHubOpened
                : string.Format(
                    CultureInfo.CurrentCulture,
                    result.ScreenshotOnClipboard ? Strings.Feedback_SubmittedBodyClipboard : Strings.Feedback_SubmittedBody,
                    screenshot),
        };
        if (result.MessageOnClipboard)
            steps.Add(Strings.Feedback_MessageOnClipboard);
        if (result.ReportPath is { } report)
            steps.Add(string.Format(CultureInfo.CurrentCulture, Strings.Feedback_ReportSaved, report));
        return string.Join("\n\n", steps);
    }

    private void Cancel() => _dialogManager.Close(this);
}
