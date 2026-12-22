using Avalonia.Controls;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>One vessel's detail, in the Vessels panel and in Object Information.</summary>
public partial class VesselDetailView : UserControl
{
    private VesselDetailViewModel? _detail;

    /// <summary>Creates the view.</summary>
    public VesselDetailView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as VesselDetailViewModel);
    }

    private void Follow(VesselDetailViewModel? detail)
    {
        if (_detail is not null)
        {
            _detail.EditorClosed -= OnEditorClosed;
            _detail.FleetProfileEditorClosed -= OnFleetProfileEditorClosed;
            _detail.RouteChosen -= OnRouteChosen;
        }

        _detail = detail;
        if (_detail is not null)
        {
            _detail.EditorClosed += OnEditorClosed;
            _detail.FleetProfileEditorClosed += OnFleetProfileEditorClosed;
            _detail.RouteChosen += OnRouteChosen;
        }
    }

    // Choosing a route closes the Voyage card's menu.
    private void OnRouteChosen(object? sender, EventArgs e) => AssignRouteButton.Flyout?.Hide();

    // Save and Cancel are in the flyout; the flyout belongs to the view.
    private void OnEditorClosed(object? sender, EventArgs e) => EditTagsButton.Flyout?.Hide();

    private void OnFleetProfileEditorClosed(object? sender, EventArgs e) => EditFleetProfileButton.Flyout?.Hide();
}
