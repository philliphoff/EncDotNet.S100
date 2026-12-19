using Avalonia.Controls;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The list of sonars and its editor, in Settings &gt; Vessels (#2161).</summary>
internal sealed partial class SonarInputsView : UserControl
{
    /// <summary>Creates the view; its data context is a <c>SonarInputsViewModel</c>.</summary>
    public SonarInputsView()
    {
        InitializeComponent();
    }
}
