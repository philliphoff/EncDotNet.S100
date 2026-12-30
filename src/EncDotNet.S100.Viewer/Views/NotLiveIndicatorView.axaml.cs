using Avalonia.Controls;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The map's "Not happening now" label and the flyout that says why (#2236).</summary>
public partial class NotLiveIndicatorView : UserControl
{
    /// <summary>Creates the view.</summary>
    public NotLiveIndicatorView()
    {
        InitializeComponent();
    }

    // How far a moved clock is off, and the time format, may have changed since.
    private void OnFlyoutOpening(object? sender, EventArgs e) => (DataContext as NotLiveIndicatorViewModel)?.Refresh();
}
