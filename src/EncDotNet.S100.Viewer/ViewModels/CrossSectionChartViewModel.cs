using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// How the chart beside the section differs from it (cross-section design
/// note D3, D14, D15): the chart still shows another time, or doesn't include
/// the water level. Also names the map the section is for while it's split.
/// </summary>
/// <remarks>
/// The section never changes <b>Water level adjustment</b> by itself; only
/// <see cref="ShowOnChartCommand"/> does.
/// </remarks>
internal sealed class CrossSectionChartViewModel : ViewModelBase
{
    private readonly CrossSectionService _service;
    private readonly IWaterLevelAdjustmentState _adjustment;
    private readonly ITimeFormatProvider? _timeFormat;
    private ITimelinePanes? _panes;

    /// <param name="service">The section.</param>
    /// <param name="adjustment">What each map's drawn chart applies.</param>
    /// <param name="showAtViewTime">Sets <b>Water level adjustment</b> to <b>At view time</b>.</param>
    /// <param name="timeFormat">Local or UTC; <c>null</c> uses local time.</param>
    public CrossSectionChartViewModel(
        CrossSectionService service,
        IWaterLevelAdjustmentState adjustment,
        Action showAtViewTime,
        ITimeFormatProvider? timeFormat)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(adjustment);
        ArgumentNullException.ThrowIfNull(showAtViewTime);
        _service = service;
        _adjustment = adjustment;
        _timeFormat = timeFormat;
        ShowOnChartCommand = new RelayCommand(showAtViewTime);
        _service.Changed += (_, _) => Refresh();
        _adjustment.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>The map the section is for ("Map 2", or its name), or <c>null</c> while the map isn't split (D3).</summary>
    public string? MapName { get; private set; }

    /// <summary>How the chart differs from the section, or <c>null</c> when it doesn't.</summary>
    public string? Note { get; private set; }

    /// <summary>Whether the difference passes by itself: the chart is still being drawn for the section's time (D14).</summary>
    public bool IsCatchingUp { get; private set; }

    /// <summary>Whether turning <b>Water level adjustment</b> on would add the water level to the chart (D15).</summary>
    public bool CanShowOnChart { get; private set; }

    /// <summary>Sets <b>Water level adjustment</b> to <b>At view time</b>.</summary>
    public ICommand ShowOnChartCommand { get; }

    private TimeFormat TimeFormat => _timeFormat?.Current ?? TimeFormat.Local;

    /// <summary>Follows the window's map panes, for their names.</summary>
    /// <param name="panes">The panes.</param>
    internal void AttachPanes(ITimelinePanes panes)
    {
        ArgumentNullException.ThrowIfNull(panes);
        if (_panes is not null)
            _panes.Changed -= Refresh;
        _panes = panes;
        _panes.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        var current = _service.Current;

        // The map the section was worked out for, not the active one: the name
        // changes with the width beside it.
        MapName = _panes?.Panes is { Count: > 1 } panes && current?.ActiveMap is { } map
            ? panes.Where(p => p.Map == map).Select(p => p.Title).FirstOrDefault()
            : null;
        (Note, IsCatchingUp, CanShowOnChart) = current is null ? default : Compare(current);
        OnPropertyChanged(string.Empty); // all of it: they change together
    }

    private (string? Note, bool IsCatchingUp, bool CanShowOnChart) Compare(CrossSectionSnapshot current)
    {
        var evaluation = current.Active;
        var charted = current.DepthSpecs.Where(s => !DepthBasisEvaluator.AdjustableSpecs.Contains(s)).ToList();
        var canAdjust = charted.Count < current.DepthSpecs.Count;

        if (!_adjustment.IsEnabled)
        {
            if (!evaluation.HasSurface)
                return default;
            return (Strings.CrossSection_ChartNotAdjusted, false, canAdjust);
        }

        if (canAdjust && _adjustment.IsUpdatingIn(current.ActiveMap))
        {
            if (_adjustment.CurrentIn(current.ActiveMap)?.AppliedTime is not { } applied)
                return (Strings.CrossSection_ChartStillCharted, true, false);

            // Live moves by seconds: the same minute reads as the same time.
            var shown = new DateTimeOffset(DateTime.SpecifyKind(applied, DateTimeKind.Utc));
            var text = ChartTime(shown, evaluation.Time);
            return text == ChartTime(evaluation.Time, evaluation.Time)
                ? default
                : (string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_ChartStillShowsFormat, text), true, false);
        }

        if (!evaluation.HasSurface)
            return default;

        // Adjustment is on, but these depths stay as charted on the map.
        if (charted.Count > 0)
            return (string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_ChartProductFormat, string.Join(", ", charted)), false, false);
        if (evaluation.IsDatumUnconfirmed && _adjustment.CurrentIn(current.ActiveMap)?.Permits(DatumAgreement.Unknown) != true)
            return (Strings.CrossSection_ChartUndeclaredDatum, false, false);
        return default;
    }

    // The clock alone on the section's own day, as on the curve; the date too on another.
    private string ChartTime(DateTimeOffset time, DateTimeOffset section)
    {
        var isUtc = TimeFormat == TimeFormat.Utc;
        var sameDay = isUtc
            ? time.UtcDateTime.Date == section.UtcDateTime.Date
            : time.LocalDateTime.Date == section.LocalDateTime.Date;
        return sameDay ? CrossSectionText.Clock(time, TimeFormat) : TimeFormatting.Format(time, TimeFormat);
    }
}
