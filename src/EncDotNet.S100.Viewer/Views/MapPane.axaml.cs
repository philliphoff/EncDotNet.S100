using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// One map pane (#1729, #1732): the Mapsui control plus the chrome that
/// belongs to that map (D8): the header while the map is split (D9), the
/// scale bar, the zoom buttons and compass, and the map stamp. A folded pane
/// shows only its strip (D17). A <see cref="Services.MapView"/> wires the
/// services side (map host, overlays, interaction) to it.
/// </summary>
public partial class MapPane : UserControl
{
    private const double NotLiveGap = 8;

    private MapPaneViewModel? _pane;
    private MapPaneDatasetsViewModel? _datasets;
    private MapTimeViewModel? _time;

    /// <summary>Creates the pane.</summary>
    public MapPane()
    {
        InitializeComponent();
        // Tunnel, and even when handled: the window's Escape binding (leave
        // pick mode) would otherwise take Esc before the editor sees it.
        NameEditor.AddHandler(KeyDownEvent, OnNameEditorKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        NotLive.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty || e.Property == IsVisibleProperty)
                UpdateNotLiveInset();
        };
    }

    /// <summary>
    /// The pane's zoom buttons and compass. The window moves them into its
    /// overlay column for the rightmost pane (D8) and back into
    /// <see cref="NavigationHost"/> otherwise.
    /// </summary>
    internal StackPanel NavigationPanel => Navigation;

    /// <summary>Where the pane keeps its own zoom buttons and compass.</summary>
    internal Panel NavigationSlot => NavigationHost;

    /// <summary>
    /// How far what sits below the "Not happening now" label moves down: the
    /// label's height and a gap, or 0 while it's hidden.
    /// </summary>
    internal double NotLiveInset { get; private set; }

    /// <summary>Raised when <see cref="NotLiveInset"/> changes.</summary>
    internal event EventHandler? NotLiveInsetChanged;

    /// <summary>Where the window puts the one Time HUD while this pane is active (D8).</summary>
    internal Panel HudSlot => HudHost;

    /// <summary>
    /// Binds the header and the folded strip to the pane's view-model, the
    /// header's dataset count and checklist to <paramref name="datasets"/>
    /// (D18), the header's time chip and the map stamp to
    /// <paramref name="time"/> (step 3 D22, D24), the "Not happening now"
    /// label to <paramref name="notLive"/>, and names the pane's
    /// controls for UI automation after its map id.
    /// </summary>
    /// <param name="pane">The pane's view-model.</param>
    /// <param name="datasets">The pane's dataset count and checklist.</param>
    /// <param name="time">The pane's time.</param>
    /// <param name="notLive">Whether what the map shows is happening now.</param>
    internal void Bind(MapPaneViewModel pane, MapPaneDatasetsViewModel datasets, MapTimeViewModel time, NotLiveIndicatorViewModel notLive)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(notLive);
        if (_pane is not null)
            _pane.PropertyChanged -= OnPanePropertyChanged;
        if (_datasets is not null)
            _datasets.PropertyChanged -= OnDatasetsPropertyChanged;
        _pane = pane;
        _datasets = datasets;
        Header.DataContext = pane;
        FoldStrip.DataContext = pane;
        DatasetsButton.DataContext = datasets;
        _time = time;
        TimeChipButton.DataContext = time;
        Stamp.DataContext = time;
        NotLive.DataContext = notLive;
        pane.PropertyChanged += OnPanePropertyChanged;
        datasets.PropertyChanged += OnDatasetsPropertyChanged;
        MapContent.IsVisible = !pane.IsFolded;
        PlaceStamp();

        var prefix = AutomationPrefix(pane);
        AutomationProperties.SetAutomationId(this, prefix);
        AutomationProperties.SetAutomationId(Header, $"{prefix}.Header");
        AutomationProperties.SetAutomationId(CloseButton, $"{prefix}.Close");
        AutomationProperties.SetAutomationId(LinkButton, $"{prefix}.Link");
        AutomationProperties.SetAutomationId(FoldStrip, $"{prefix}.FoldStrip");
        AutomationProperties.SetAutomationId(TitleText, $"{prefix}.Title");
        AutomationProperties.SetAutomationId(NameEditor, $"{prefix}.NameEditor");
        AutomationProperties.SetAutomationId(DatasetsButton, $"{prefix}.Datasets");
        AutomationProperties.SetAutomationId(OpenDatasetsButton, $"{prefix}.Datasets.Open");
        AutomationProperties.SetAutomationId(TimeChipButton, $"{prefix}.Header.TimeChip");
    }

    // Bounds keep their last value while the label is hidden.
    private void UpdateNotLiveInset()
    {
        var inset = NotLive.IsVisible ? NotLive.Bounds.Height + NotLiveGap : 0;
        if (inset == NotLiveInset)
            return;
        NotLiveInset = inset;
        PlaceStamp();
        NotLiveInsetChanged?.Invoke(this, EventArgs.Empty);
    }

    // The stamp sits beside the scale bar with one map and below it, where the
    // label is, while the map is split.
    private void PlaceStamp() =>
        Stamp.RenderTransform = _pane is { IsSplit: true } && NotLiveInset > 0 ? new TranslateTransform(0, NotLiveInset) : null;

    /// <summary>The pane's time chip (step 3 D22).</summary>
    internal Button TimeChip => TimeChipButton;

    // D25: the menu is built as it opens, from the pane's time and the tide
    // station in its view then. Each item is a MenuItem with a command, so the
    // keyboard and automation reach it; its id is the chip's plus the item's.
    private void OnTimeMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout menu || _time is not { } time)
            return;
        var chipId = AutomationProperties.GetAutomationId(TimeChipButton);
        menu.Items.Clear();
        foreach (var entry in time.BuildMenu())
        {
            if (entry.Action == MapTimeMenuAction.PickTime)
                menu.Items.Add(new Separator());
            var item = new MenuItem
            {
                Header = entry.Header,
                Command = entry.Command,
                IsEnabled = entry.IsEnabled,
            };
            if (entry.Detail is { } detail)
            {
                // The time and height sit on the right, where a shortcut would.
                item.Header = new DockPanel
                {
                    Children =
                    {
                        WithDock(new TextBlock { Text = detail, Opacity = 0.7, Margin = new Avalonia.Thickness(16, 0, 0, 0) }, Dock.Right),
                        new TextBlock { Text = entry.Header },
                    },
                };
                AutomationProperties.SetHelpText(item, detail);
            }

            AutomationProperties.SetName(item, entry.Header);
            AutomationProperties.SetAutomationId(item, $"{chipId}.{entry.AutomationSuffix}");
            if (entry.ToolTip is { } tip)
            {
                ToolTip.SetTip(item, tip);
                // A disabled item gets no pointer, so the reason is its help text too.
                ToolTip.SetShowOnDisabled(item, true);
                AutomationProperties.SetHelpText(item, tip);
            }

            menu.Items.Add(item);
        }
    }

    private static Control WithDock(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    /// <summary>
    /// Names the zoom buttons for UI automation: <c>Map.ZoomIn</c> and the
    /// rest while they're in the window's overlay column (as with one map),
    /// <c>MapPane.map-2.ZoomIn</c> while they're in the pane.
    /// </summary>
    /// <param name="inWindowColumn">Whether the buttons are in the window's overlay column.</param>
    internal void NameNavigation(bool inWindowColumn)
    {
        var prefix = inWindowColumn || _pane is null ? "Map" : AutomationPrefix(_pane);
        AutomationProperties.SetAutomationId(ZoomInButton, $"{prefix}.ZoomIn");
        AutomationProperties.SetAutomationId(ZoomOutButton, $"{prefix}.ZoomOut");
        AutomationProperties.SetAutomationId(ZoomToExtentButton, $"{prefix}.ZoomToExtent");
    }

    private static string AutomationPrefix(MapPaneViewModel pane) => $"MapPane.{pane.Id.Value}";

    private void OnPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_pane is not { } pane)
            return;
        if (e.PropertyName == nameof(MapPaneViewModel.IsFolded))
            MapContent.IsVisible = !pane.IsFolded;
        else if (e.PropertyName == nameof(MapPaneViewModel.IsSplit))
            PlaceStamp();
        else if (e.PropertyName == nameof(MapPaneViewModel.IsRenaming) && pane.IsRenaming)
            // The editor shows on this layout pass; focus it once it can take focus.
            Dispatcher.UIThread.Post(FocusNameEditor, DispatcherPriority.Loaded);
    }

    // Open Datasets closes the checklist from the view-model.
    private void OnDatasetsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MapPaneDatasetsViewModel.IsOpen) && _datasets is { IsOpen: false })
            DatasetsButton.Flyout?.Hide();
    }

    // The rows are built when the checklist opens and followed while it's open.
    private void OnDatasetsFlyoutOpened(object? sender, EventArgs e)
    {
        if (_datasets is not null)
            _datasets.IsOpen = true;
    }

    private void OnDatasetsFlyoutClosed(object? sender, EventArgs e)
    {
        if (_datasets is not null)
            _datasets.IsOpen = false;
    }

    private void FocusNameEditor()
    {
        if (_pane is not { IsRenaming: true })
            return;
        NameEditor.Focus(NavigationMethod.Pointer);
        NameEditor.SelectAll();
    }

    private void OnTitleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_pane is null)
            return;
        _pane.BeginRename();
        e.Handled = true;
    }

    private void OnNameEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_pane is null)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                _pane.CommitRename();
                e.Handled = true;
                break;
            case Key.Escape:
                _pane.CancelRename();
                e.Handled = true;
                break;
        }
    }

    // Clicking elsewhere keeps what was typed, as Enter does.
    private void OnNameEditorLostFocus(object? sender, RoutedEventArgs e) => _pane?.CommitRename();
}
