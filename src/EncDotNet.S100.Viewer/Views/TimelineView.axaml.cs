using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// Bottom timeline panel hosting the global time slider. Bound to a
/// <see cref="EncDotNet.S100.Viewer.ViewModels.TimelineViewModel"/>. The
/// code-behind builds the step and preset menus (the step menu lists the
/// loaded layers) and turns the wheel and drags on the axis into zoom and
/// pan (#708).
/// </summary>
public partial class TimelineView : UserControl
{
    private Point? _panFrom;

    public TimelineView()
    {
        InitializeComponent();
        if (this.FindControl<Button>("StepMenuButton") is { } step)
            step.Click += (_, _) => ShowStepMenu(step);
        if (this.FindControl<Button>("PresetMenuButton") is { } preset)
            preset.Click += (_, _) => ShowPresetMenu(preset);
        if (this.FindControl<Grid>("AxisArea") is { } axis)
        {
            axis.PointerWheelChanged += OnAxisWheel;
            axis.AddHandler(PointerPressedEvent, OnAxisPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            axis.PointerMoved += OnAxisMoved;
            axis.PointerReleased += (_, _) => _panFrom = null;
        }
        if (this.FindControl<Grid>("LanesHost") is { } lanes)
        {
            // Hovering a lane outlines its footprint on the map (#710 E4).
            lanes.PointerMoved += (_, e) => Timeline?.HoverLane(LaneOf(e.Source));
            lanes.PointerExited += (_, _) => Timeline?.HoverLane(null);
        }
    }

    private static TimelineLaneViewModel? LaneOf(object? source) =>
        (source as StyledElement)?.DataContext as TimelineLaneViewModel;

    /// <summary>
    /// Clicking a lane's "no data" layer time jumps to its nearest data
    /// (handoff D3). It is a button, so Enter, Space and automation clients
    /// (the ui_* tools) reach it too.
    /// </summary>
    private void OnLaneTimeClick(object? sender, RoutedEventArgs e)
    {
        if (LaneOf(sender) is { } lane && lane.JumpCommand.CanExecute(null))
            lane.JumpCommand.Execute(null);
    }

    /// <summary>
    /// Clicking a lane's bands opens their Library actions (E5). The track is a
    /// button, so Enter, Space and automation clients reach the popover too.
    /// </summary>
    private void OnLaneTrackClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: Control track } && LaneOf(sender) is { HasActions: true })
            FlyoutBase.ShowAttachedFlyout(track);
    }

    // Focusing a lane's track outlines its footprint on the map, as hovering does (E4).
    private void OnLaneTrackFocused(object? sender, RoutedEventArgs e) => Timeline?.HoverLane(LaneOf(sender));

    private void OnLaneTrackUnfocused(object? sender, RoutedEventArgs e) => Timeline?.HoverLane(null);

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    // E2 (#904): dragging the departure window lane sets the route's departure, one undo step per drag.
    private void OnWindowLaneDragStarted(object? sender, double position) => Timeline?.Passage?.BeginDrag(position);

    private void OnWindowLaneDragged(object? sender, double position) => Timeline?.Passage?.DragTo(position);

    private void OnWindowLaneDragCompleted(object? sender, EventArgs e) => Timeline?.Passage?.EndDrag();

    private void OnWindowLaneNudged(object? sender, int steps) => Timeline?.Passage?.Nudge(steps);

    private TimelineViewModel? Timeline => DataContext as TimelineViewModel;

    // D21: dragging a pane's cursor moves that pane (linked, every pane); Alt-drag moves it alone (Q3).
    private void OnCursorMoved(object? sender, TimelineCursorMovedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is TimelineCursorViewModel cursor)
            cursor.MoveTo(e.Position, e.Alone);
    }

    // The end of a drag (or Enter, Space, an automation client's set value) makes the pane active.
    private void OnCursorReleased(object? sender, EventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is TimelineCursorViewModel cursor)
            cursor.Activate();
    }

    private void ShowStepMenu(Control anchor)
    {
        if (Timeline is not { } timeline)
            return;
        MenuItem Choice(string header, TimelineStepKind kind) => new()
        {
            Header = header,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = timeline.StepKind == kind,
            Command = timeline.SetStepCommand,
            CommandParameter = kind.ToString(),
        };

        var sampleOf = new MenuItem { Header = Strings.TimelinePanel_StepSampleOf };
        foreach (var option in timeline.DriverOptions)
        {
            sampleOf.Items.Add(new MenuItem
            {
                Header = option.Label,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = option.IsSelected,
                Command = timeline.SetDriverCommand,
                CommandParameter = option.Name,
            });
        }
        sampleOf.IsEnabled = sampleOf.Items.Count > 0;

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        menu.Items.Add(new MenuItem { Header = Strings.TimelinePanel_StepByTime, IsEnabled = false });
        menu.Items.Add(Choice(Strings.TimelinePanel_Step10Min, TimelineStepKind.TenMinutes));
        menu.Items.Add(Choice(Strings.TimelinePanel_Step1H, TimelineStepKind.Hour));
        menu.Items.Add(Choice(Strings.TimelinePanel_Step6H, TimelineStepKind.SixHours));
        menu.Items.Add(Choice(Strings.TimelinePanel_Step1Day, TimelineStepKind.Day));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = Strings.TimelinePanel_StepByData, IsEnabled = false });
        menu.Items.Add(sampleOf);
        menu.Items.Add(Choice(Strings.TimelinePanel_StepBoundary, TimelineStepKind.Boundary));
        menu.Items.Add(Choice(Strings.TimelinePanel_StepData, TimelineStepKind.Data));
        menu.ShowAt(anchor);
    }

    private void ShowPresetMenu(Control anchor)
    {
        if (Timeline is not { } timeline)
            return;
        MenuItem Preset(string header, TimelinePreset preset) => new()
        {
            Header = header,
            Command = timeline.ApplyPresetCommand,
            CommandParameter = preset.ToString(),
        };

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        menu.Items.Add(Preset(Strings.TimelinePanel_PresetNowSixHours, TimelinePreset.NowSixHours));
        menu.Items.Add(Preset(Strings.TimelinePanel_PresetToday, TimelinePreset.Today));
        menu.Items.Add(Preset(Strings.TimelinePanel_PresetNext48Hours, TimelinePreset.Next48Hours));
        menu.Items.Add(Preset(Strings.TimelinePanel_PresetThisRun, TimelinePreset.ThisRun));
        menu.Items.Add(Preset(Strings.TimelinePanel_PresetAllLoaded, TimelinePreset.AllLoaded));
        if (timeline.IsInMapViewAvailable)
        {
            // #710 E4: In view, and the In map view filter (also beside the lanes' label).
            menu.Items.Add(Preset(Strings.TimelinePanel_PresetInView, TimelinePreset.InView));
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem
            {
                Header = Strings.TimelinePanel_InMapView,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = timeline.IsInMapView,
                Command = timeline.ToggleInMapViewCommand,
            });
        }
        if (timeline.IsShowOnlineAvailable)
        {
            menu.Items.Add(new MenuItem
            {
                Header = Strings.TimelinePanel_ShowOnline,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = timeline.ShowOnline,
                Command = timeline.ToggleShowOnlineCommand,
            });
        }
        menu.ShowAt(anchor);
    }

    /// <summary>The wheel zooms the axis around the view time.</summary>
    private void OnAxisWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Timeline is not { } timeline || e.Delta.Y == 0)
            return;
        timeline.ZoomBy(e.Delta.Y > 0 ? 0.8 : 1.25);
        e.Handled = true;
    }

    /// <summary>A drag on the band or labels (not the slider) pans a zoomed axis.</summary>
    private void OnAxisPressed(object? sender, PointerPressedEventArgs e)
    {
        _panFrom = e.Source is Visual source && IsPanSurface(source) ? e.GetPosition(this) : null;
    }

    private void OnAxisMoved(object? sender, PointerEventArgs e)
    {
        // The band spans the axis' track (the lanes' label column is beside it).
        var track = this.FindControl<CoverageBandControl>("Band");
        if (_panFrom is not { } from || Timeline is not { } timeline || track is null || track.Bounds.Width <= 0)
            return;
        var at = e.GetPosition(this);
        timeline.PanBy(-(at.X - from.X) / track.Bounds.Width);
        _panFrom = at;
    }

    private static bool IsPanSurface(Visual source) => source is CoverageBandControl or AxisLabelsControl or OverviewStripControl;
}
