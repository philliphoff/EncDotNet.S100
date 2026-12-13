using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.ViewModels.Addins;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// UI seam for presenting the shared add-in consent review dialog and opening
/// the add-ins folder from Settings or any capability-specific UI.
/// </summary>
internal interface IAddinReviewShell
{
    /// <summary>
    /// Presents the review dialog for <paramref name="addin"/>, invoking
    /// <paramref name="onDecided"/> when the user picks Allow or Don't run.
    /// </summary>
    /// <param name="addin">The discovered add-in to review.</param>
    /// <param name="onDecided">Optional callback invoked after the user records a decision.</param>
    void ShowReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null);

    /// <summary>Opens the add-ins folder in the OS file manager.</summary>
    /// <param name="path">The folder path.</param>
    void OpenFolder(string path);
}
