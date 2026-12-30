using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The Watch panel's Compliance tab (#2220).</summary>
internal sealed partial class WatchComplianceView : UserControl
{
    /// <summary>Creates the view.</summary>
    public WatchComplianceView() => InitializeComponent();

    // Pointer shortcut matching Watch.Compliance.ShowOnChart, which provides the keyboard and automation path.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is WatchComplianceViewModel vm)
            vm.ShowSelected();
    }
}
