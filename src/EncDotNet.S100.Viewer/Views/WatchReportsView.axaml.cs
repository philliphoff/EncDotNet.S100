using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The Watch panel's Reports tab (shore watch, #2047).</summary>
public partial class WatchReportsView : UserControl
{
    /// <summary>Creates the tab.</summary>
    public WatchReportsView()
    {
        InitializeComponent();
    }

    // A shortcut for the row's Show on chart button, which the keyboard and automation reach.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e) =>
        (DataContext as WatchReportsViewModel)?.ShowSelected();
}
