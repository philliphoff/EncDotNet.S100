using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the list of AIS inputs needs from the rest of the window.</summary>
internal interface IAisInputsShell
{
    /// <summary>Whether own ship has a position to zoom to.</summary>
    bool HasOwnShip { get; }

    /// <summary>Shows the add or edit dialog, until it raises <see cref="AisInputDialogViewModel.Closed"/>.</summary>
    /// <param name="dialog">The dialog.</param>
    void Show(AisInputDialogViewModel dialog);

    /// <summary>Shows the shared local add-in consent review dialog.</summary>
    /// <param name="addin">The discovered add-in to review.</param>
    /// <param name="onDecided">Invoked after the user allows or blocks the add-in.</param>
    void ShowAddinReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null);

    /// <summary>Asks before removing an input.</summary>
    /// <param name="name">The input's name.</param>
    /// <param name="remove">Removes it.</param>
    void ConfirmRemove(string name, Action remove);

    /// <summary>Opens Logs on what the inputs wrote.</summary>
    void ShowLogs();

    /// <summary>Brings own ship into a view narrow enough for every input.</summary>
    void ZoomToOwnShip();

    /// <summary>Opens a folder in the system's file manager, creating it when it's missing.</summary>
    /// <param name="path">The folder.</param>
    void OpenFolder(string path);
}
