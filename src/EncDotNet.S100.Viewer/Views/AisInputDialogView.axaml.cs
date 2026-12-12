using Avalonia.Controls;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// Adds or edits an AIS input, resolved from
/// <see cref="ViewModels.AisInputDialogViewModel"/> through the dialog manager.
/// </summary>
public partial class AisInputDialogView : UserControl
{
    /// <summary>Creates the dialog's content.</summary>
    public AisInputDialogView()
    {
        InitializeComponent();
    }
}
