using EncDotNet.S100.Core;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Collects what could help with the user's feedback, and hands the finished
/// report to GitHub's issue page, the clipboard or a file. It uploads nothing
/// itself.
/// </summary>
internal interface IFeedbackService
{
    /// <summary>
    /// Collects the report's texts and a screenshot. A part that can't be
    /// collected is left out.
    /// </summary>
    /// <param name="error">The error the user reports, when they started from one.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task<FeedbackCollectResult> CollectAsync(ErrorCode? error = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a filled-in GitHub issue page in the browser. What the page's
    /// address can't hold (logs, a screenshot, or the end of a long text) is
    /// saved to a file and shown in the file manager, for the user to attach.
    /// </summary>
    /// <param name="draft">The report.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task<FeedbackGitHubResult> ContinueOnGitHubAsync(FeedbackDraft draft, CancellationToken cancellationToken = default);

    /// <summary>Copies the report's text to the clipboard.</summary>
    /// <param name="draft">The report.</param>
    /// <returns>Whether it worked.</returns>
    Task<bool> CopyAsync(FeedbackDraft draft);

    /// <summary>Saves the report where the user chooses, with any screenshot next to it.</summary>
    /// <param name="draft">The report.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The path of the text file, or null when the user cancelled.</returns>
    Task<string?> SaveAsync(FeedbackDraft draft, CancellationToken cancellationToken = default);
}

/// <summary>Result of <see cref="IFeedbackService.CollectAsync"/>.</summary>
/// <param name="Report">The report's texts.</param>
/// <param name="ScreenshotPng">A picture of the window or the map, or null when there's none.</param>
internal sealed record FeedbackCollectResult(FeedbackReport Report, byte[]? ScreenshotPng);

/// <summary>Result of <see cref="IFeedbackService.ContinueOnGitHubAsync"/>.</summary>
/// <param name="IssueUrl">The address that was opened.</param>
/// <param name="ReportPath">The saved report, or null when the page has all of it.</param>
/// <param name="ScreenshotPath">The saved screenshot, or null when there's none.</param>
/// <param name="ScreenshotOnClipboard">Whether the screenshot is on the clipboard.</param>
/// <param name="MessageOnClipboard">Whether the user's message is on the clipboard, because the page has only its start.</param>
internal sealed record FeedbackGitHubResult(
    string IssueUrl,
    string? ReportPath,
    string? ScreenshotPath,
    bool ScreenshotOnClipboard,
    bool MessageOnClipboard);
