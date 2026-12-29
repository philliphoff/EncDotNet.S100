using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Time HUD (#712, handoff Part F): the Timeline's controls as a small bar
/// at the bottom centre of the map while the Timeline tab isn't shown. Its
/// slots have fixed widths, so the controls never move under the pointer
/// (design note time-overlays D4). Narrow maps drop the offset, then shorten
/// Go live to an icon (D10); clicking the time focuses the bar so the
/// Timeline's keys step it (F6).
/// </summary>
public partial class TimeHudView : UserControl
{
    /// <summary>Below this map width the offset is dropped; more where the labels are longer than in English.</summary>
    internal const double CompactWidth = 640;

    /// <summary>Below this map width Go live is shortened to an icon too.</summary>
    internal const double TinyWidth = 540;

    /// <summary>Opens the Timeline dock (the bar's panel button).</summary>
    public static readonly StyledProperty<ICommand?> DockCommandProperty =
        AvaloniaProperty.Register<TimeHudView, ICommand?>(nameof(DockCommand));

    /// <summary>
    /// True while the dock is open on another tab: the dock button then shows
    /// the Timeline tab rather than opening the dock (time-overlays D9).
    /// </summary>
    public static readonly StyledProperty<bool> IsDockOpenProperty =
        AvaloniaProperty.Register<TimeHudView, bool>(nameof(IsDockOpen));

    /// <summary>False where the dock can't show (a narrow window): the dock button is hidden (D9).</summary>
    public static readonly StyledProperty<bool> IsDockAvailableProperty =
        AvaloniaProperty.Register<TimeHudView, bool>(nameof(IsDockAvailable), true);

    /// <summary>The width of the map the HUD sits on.</summary>
    public static readonly StyledProperty<double> MapWidthProperty =
        AvaloniaProperty.Register<TimeHudView, double>(nameof(MapWidth), double.PositiveInfinity);

    public TimeHudView()
    {
        InitializeComponent();
        // The time is a button so the keyboard (Tab, then Enter or Space) and
        // automation clients (its invoke pattern) reach it as well as the pointer.
        if (this.FindControl<Button>("TimeText") is { } time)
            time.Click += (_, _) => Focus();
        if (this.FindControl<Button>("DockToggle") is { } dock)
            dock.Click += (_, _) => DockCommand?.Execute(null);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void UpdateDockToggle()
    {
        if (this.FindControl<Button>("DockToggle") is not { } dock)
            return;
        var (name, tip) = IsDockOpen
            ? (Strings.Label_ShowTimeline, Strings.Tooltip_TimeHudShowTimeline)
            : (Strings.Label_OpenTimeline, Strings.Tooltip_TimeHudOpenTimeline);
        AutomationProperties.SetName(dock, name);
        AutomationProperties.SetHelpText(dock, tip);
        ToolTip.SetTip(dock, tip);
        dock.IsVisible = IsDockAvailable;
        if (this.FindControl<Border>("DockSeparator") is { } separator)
            separator.IsVisible = IsDockAvailable;
    }

    /// <inheritdoc cref="DockCommandProperty"/>
    public ICommand? DockCommand
    {
        get => GetValue(DockCommandProperty);
        set => SetValue(DockCommandProperty, value);
    }

    /// <inheritdoc cref="IsDockOpenProperty"/>
    public bool IsDockOpen
    {
        get => GetValue(IsDockOpenProperty);
        set => SetValue(IsDockOpenProperty, value);
    }

    /// <inheritdoc cref="IsDockAvailableProperty"/>
    public bool IsDockAvailable
    {
        get => GetValue(IsDockAvailableProperty);
        set => SetValue(IsDockAvailableProperty, value);
    }

    /// <inheritdoc cref="MapWidthProperty"/>
    public double MapWidth
    {
        get => GetValue(MapWidthProperty);
        set => SetValue(MapWidthProperty, value);
    }

    /// <summary>
    /// Gives the offset the room its longest text needs, and returns how much
    /// more map the HUD needs than in English. The controls stay centred, so
    /// both sides grow.
    /// </summary>
    private double FitLongerLabels()
    {
        // The widths of the English slots, and the text that fits in Go live's.
        const double usualOffset = 84;
        const double usualGoLive = 50;
        // Beyond these the slots are full to the edge, so the row gets some air.
        const double air = 8;
        var goLive = TextWidth(Strings.TimelinePanel_GoLive, this.FindControl<Button>("LiveToggle")?.FontFamily ?? FontFamily, FontWeight.Medium);
        var extra = Math.Max(0, goLive - usualGoLive);
        if (this.FindControl<TextBlock>("Offset") is { } offset)
        {
            // Cut off, "12 months ago" could be read as 12 minutes.
            var year = TimeSpan.FromDays(366);
            var longest = Math.Max(
                TextWidth(TimelineViewModel.Offset(year), offset.FontFamily, offset.FontWeight),
                TextWidth(TimelineViewModel.Offset(-year), offset.FontFamily, offset.FontWeight));
            offset.MaxWidth = Math.Max(usualOffset, Math.Ceiling(longest));
            extra += offset.MaxWidth - usualOffset;
        }

        return extra > 0 ? 2 * (extra + air) : 0;
    }

    private static double TextWidth(string text, FontFamily font, FontWeight weight)
    {
        var block = new TextBlock { Text = text, FontFamily = font, FontSize = 12, FontWeight = weight };
        block.Measure(Size.Infinity);
        return block.DesiredSize.Width;
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsDockOpenProperty || change.Property == IsDockAvailableProperty)
            UpdateDockToggle();
        if (change.Property == MapWidthProperty)
        {
            var extra = FitLongerLabels();
            Classes.Set("compact", MapWidth < CompactWidth + extra);
            Classes.Set("tiny", MapWidth < TinyWidth + extra);
        }
    }
}
