using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The Own ship panel (own-ship UX design P4, P5a).</summary>
public partial class OwnShipPanelView : UserControl
{
    private OwnShipPanelViewModel? _subscribed;

    /// <summary>Creates the panel.</summary>
    public OwnShipPanelView()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_subscribed is not null)
            _subscribed.CopyRequested -= OnCopyRequested;
        _subscribed = DataContext as OwnShipPanelViewModel;
        if (_subscribed is not null)
            _subscribed.CopyRequested += OnCopyRequested;
    }

    // Leaving the dial's entry orders what was typed, as Enter does.
    private void OnSetHeadingLostFocus(object? sender, RoutedEventArgs e) =>
        (DataContext as OwnShipPanelViewModel)?.CommitSetHeadingCommand.Execute(null);

    private void OnCopyRequested(object? sender, string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                _ = clipboard.SetTextAsync(text);
        }
        catch
        {
            // Best-effort; clipboard access can fail on some Linux WMs.
        }
    }
}
