using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels.Keys;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>
/// The way from a protected dataset that stays closed to where that's fixed
/// (design note D14), and to opening its exchange set again (D15).
/// </summary>
/// <param name="tab">The Protected data tab, which has the Add dialogs.</param>
/// <param name="open">Shows a tab of Settings → Keys &amp; certificates.</param>
/// <param name="openExchangeSet">Opens an exchange set as the File menu does, or <see langword="null"/> without a window.</param>
internal sealed class ProtectedDataGuide(
    Func<ProtectedDataTabViewModel?> tab, Action<KeysTab> open, Func<Func<string, Task>?> openExchangeSet)
{
    /// <summary>The button that leads to the fix, or <see langword="null"/> when nothing in SoundCharts fixes it.</summary>
    /// <param name="problem">The problem.</param>
    public (string Label, Action Invoke)? ActionFor(ProtectedDataProblem problem) => problem switch
    {
        // Without a secret store the tab says what to do instead.
        ProtectedDataProblem.NoSystem when tab() is { CanAddSystem: true } page =>
            (Strings.Keys_Systems_Add, () => page.AddSystemCommand.Execute(null)),
        ProtectedDataProblem.PermitMissing or ProtectedDataProblem.PermitExpired or ProtectedDataProblem.PermitNotApplicable => AddPermit,
        ProtectedDataProblem.PermitUntrusted => (Strings.Keys_Permit_SchemeAdmins, () => open(KeysTab.SchemeAdministrators)),
        ProtectedDataProblem.NoSystem or ProtectedDataProblem.PermitForAnotherSystem or ProtectedDataProblem.WrongKey =>
            (Strings.ProtectedData_OpenTab, OpenTab),
        // Only the data server can replace these.
        _ => null,
    };

    /// <summary>Add permit….</summary>
    public (string Label, Action Invoke) AddPermit =>
        (Strings.Keys_Permits_Add, () => tab()?.AddPermitCommand.Execute(null));

    /// <summary>Shows the Protected data tab.</summary>
    public void OpenTab() => open(KeysTab.ProtectedData);

    /// <summary>Opens an exchange set with the window's progress, or <see langword="null"/> without a window.</summary>
    public Func<string, Task>? OpenExchangeSet => openExchangeSet();
}
