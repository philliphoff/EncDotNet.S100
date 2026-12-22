using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The Watch panel's Encounters tab (shore watch, #2045).</summary>
public partial class WatchEncountersView : UserControl
{
    /// <summary>Creates the tab.</summary>
    public WatchEncountersView()
    {
        InitializeComponent();
    }

    // A shortcut for the detail's Show on chart button, which the keyboard and automation reach.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e) =>
        (DataContext as WatchEncountersViewModel)?.ShowOnChartCommand.Execute(null);
}
