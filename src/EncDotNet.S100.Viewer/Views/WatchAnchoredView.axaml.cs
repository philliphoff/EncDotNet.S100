using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The Watch panel's Anchored tab (shore watch, #2048).</summary>
public partial class WatchAnchoredView : UserControl
{
    /// <summary>Creates the tab.</summary>
    public WatchAnchoredView()
    {
        InitializeComponent();
    }

    // A shortcut for the detail's Show on chart button, which the keyboard and automation reach.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e) =>
        (DataContext as WatchAnchoredViewModel)?.ShowOnChartCommand.Execute(null);
}
