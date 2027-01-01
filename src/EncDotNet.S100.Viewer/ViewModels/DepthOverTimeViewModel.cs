using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Depth;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Time-series view model for the location depth-assimilation card. Plots the
/// total available water depth over time (base depth + S-104 water level) at a
/// picked location, overlays the mariner safety-depth reference line and a ±
/// band of the combined S-102 and S-104 uncertainty, and exposes a compact
/// now-readout that tracks the global clock. The readout reads the water level
/// at the timeline's time as the passage check does (interpolated, never
/// clamped), and says why when covering water level was refused for its datum.
/// </summary>
/// <remarks>
/// Orientation follows the design decision: more water is plotted upward
/// (mirroring tide), so the Y axis is a conventional (non-inverted) depth axis.
/// Depth values are rendered in the mariner's selected <see cref="DepthUnit"/>.
/// </remarks>
internal sealed class DepthOverTimeViewModel : StationTimeSeriesViewModel
{
    private const string DepthChannelKey = "depthOverTime";

    private readonly DepthUnit _depthUnit;
    private readonly double _baseDepthMetres;

    private readonly SolidColorPaint _depthStrokePaint;
    private readonly SolidColorPaint _uncertaintyStrokePaint;
    private readonly SolidColorPaint _safetyStrokePaint;
    private readonly SolidColorPaint _depthAxisLabelsPaint;
    private readonly SolidColorPaint _depthAxisNamePaint;
    private readonly SolidColorPaint _depthAxisSeparatorsPaint;
    private readonly LiveChartsCore.SkiaSharpView.RectangularSection? _safetySection;

    private string _depthNowText;
    private string _tideNowText;
    private string _uncertaintyText = string.Empty;
    private bool _isExpanded;
    private WaterLevelSourceInfo? _predicted;
    private readonly SolidColorPaint _predictedStrokePaint;

    /// <summary>
    /// Constructs a depth-over-time view model for a picked location.
    /// </summary>
    /// <param name="card">The assimilated depth at the location, and how to show it.</param>
    /// <param name="context">The time, formatting and theme the chart follows.</param>
    public DepthOverTimeViewModel(LocationDepthCard card, StationChartContext context)
        : base(BuildSnapshot(card), context)
    {
        ArgumentNullException.ThrowIfNull(card);
        var (result, locationLabel, _, _, depthUnit, safetyDepthMetres) = card;
        Result = result;
        LocationLabel = locationLabel;
        _depthUnit = depthUnit;
        _baseDepthMetres = result.Base.DepthMeters;
        _depthNowText = Strings.Pick_Depth_Value_Unavailable;
        _tideNowText = Strings.Pick_Depth_Value_Unavailable;

        _depthStrokePaint = new SolidColorPaint(CurrentChartTheme.SeriesPrimary, 2f);
        _predictedStrokePaint = new SolidColorPaint(CurrentChartTheme.SeriesPrimary, 2f) { PathEffect = new DashEffect([6, 4]) };
        _uncertaintyStrokePaint = new SolidColorPaint(CurrentChartTheme.SeriesPrimary.WithAlpha(0x55), 1f);
        _safetyStrokePaint = new SolidColorPaint(CurrentChartTheme.NowMarker, 1.5f);
        _depthAxisLabelsPaint = new SolidColorPaint(CurrentChartTheme.AxisLabel);
        _depthAxisNamePaint = new SolidColorPaint(CurrentChartTheme.AxisName);
        _depthAxisSeparatorsPaint = new SolidColorPaint(CurrentChartTheme.Separator);

        DepthSeries = BuildSeries(result, depthUnit);

        DepthAxis = new Axis
        {
            Name = string.Format(
                CultureInfo.CurrentCulture,
                Strings.Pick_Depth_Axis_Depth,
                DepthFormatting.UnitAbbreviation(depthUnit)),
            LabelsPaint = _depthAxisLabelsPaint,
            NamePaint = _depthAxisNamePaint,
            SeparatorsPaint = _depthAxisSeparatorsPaint,
        };
        DepthAxisArray = new ICartesianAxis[] { DepthAxis };

        var sections = new List<LiveChartsCore.SkiaSharpView.RectangularSection>(Sections);
        if (safetyDepthMetres is { } safety)
        {
            var safetyDisplay = DepthFormatting.ToDisplay(safety, depthUnit);
            _safetySection = new LiveChartsCore.SkiaSharpView.RectangularSection
            {
                Yi = safetyDisplay,
                Yj = safetyDisplay,
                Xi = double.NaN,
                Xj = double.NaN,
                Fill = null,
                Stroke = _safetyStrokePaint,
            };
            sections.Add(_safetySection);
            HasSafetyDepth = true;
        }

        DepthSections = sections;

        RefreshNow(context.Time.Time);
    }

    /// <summary>The assimilated depth result backing this view model.</summary>
    public LocationDepthResult Result { get; }

    /// <summary>Formatted location label shown on the card.</summary>
    public string LocationLabel { get; }

    private string _chartBasisLine = string.Empty;

    /// <summary>
    /// How the chart relates to this depth (#1191), from the depth basis
    /// indicator: "The chart shows charted depths". Empty when unknown.
    /// </summary>
    public string ChartBasisLine
    {
        get => _chartBasisLine;
        set
        {
            if (SetProperty(ref _chartBasisLine, value ?? string.Empty))
                OnPropertyChanged(nameof(HasChartBasisLine));
        }
    }

    /// <summary>True when <see cref="ChartBasisLine"/> has text.</summary>
    public bool HasChartBasisLine => _chartBasisLine.Length > 0;

    /// <summary>
    /// Series for the chart: the tide-adjusted depth curve, preceded (when an
    /// S-102 uncertainty band applies) by the faint ± boundary lines.
    /// </summary>
    public ISeries[] DepthSeries { get; }

    /// <summary>Y axis for the depth chart (mariner depth unit).</summary>
    public Axis DepthAxis { get; }

    /// <summary>Single-element wrapper around <see cref="DepthAxis"/>.</summary>
    public ICartesianAxis[] DepthAxisArray { get; }

    /// <summary>
    /// Chart sections: the inherited vertical now-marker plus the horizontal
    /// safety-depth reference line when a safety depth is configured.
    /// </summary>
    public IReadOnlyList<LiveChartsCore.SkiaSharpView.RectangularSection> DepthSections { get; }

    /// <summary>Card title.</summary>
    public string Title => Strings.Pick_Depth_Title;

    /// <summary>Human-readable label for the base-depth source.</summary>
    public string BaseSourceLabel => Result.Base.Source switch
    {
        BaseDepthSource.Bathymetry => Strings.Pick_Depth_Source_Bathymetry,
        BaseDepthSource.DredgedArea => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Source_DredgedAreaFormat, Result.Base.Product),
        BaseDepthSource.DepthArea => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Source_DepthAreaFormat, Result.Base.Product),
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Source_SoundingFormat, Result.Base.Product),
    };

    /// <summary>
    /// Hover tooltip for the base label: "Source data: &lt;file&gt;" naming the
    /// exact dataset the base depth came from, or the source label when the
    /// file name is unknown.
    /// </summary>
    public string BaseSourceTooltip => string.IsNullOrEmpty(Result.Base.SourceDatasetId)
        ? BaseSourceLabel
        : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_SourceData, Result.Base.SourceDatasetId);

    /// <summary>
    /// Hover tooltip for the tide label: "Source data: &lt;file&gt;" naming the
    /// selected S-104 dataset, or empty when no tide overlaps.
    /// </summary>
    public string TideSourceTooltip => _predicted is { } predicted
        ? TidePredictedText
        : string.IsNullOrEmpty(TideDatasetId)
            ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_SourceData, TideDatasetId);

    /// <summary>
    /// <c>true</c> when the water level at the timeline's time is a harmonic
    /// tide prediction rather than S-104 (tide predictions design D10).
    /// </summary>
    public bool IsTidePredicted => _predicted is not null;

    /// <summary>"Predicted · Seattle 9447130" when the water level is predicted; otherwise empty.</summary>
    public string TidePredictedText => _predicted is { } p
        ? string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_PredictedSourceFormat, p.StationLabel)
        : string.Empty;

    /// <summary>
    /// "4.2 km away · harmonic · not a forecast", or for a subordinate
    /// station "… · from Seattle 9447130, with offsets · …"; empty when not predicted.
    /// </summary>
    public string TidePredictedDetail => _predicted is { } p ? PredictedDetail(p) : string.Empty;

    /// <summary>The formatted base depth in the mariner's depth unit.</summary>
    public string BaseDepthText => DepthFormatting.Format(_baseDepthMetres, _depthUnit);

    /// <summary>
    /// Whether the card's collapsible detail region (chart basis, base/tide
    /// breakdown, chart and datum caveat) is expanded. The compact header row
    /// with the headline depth readout remains visible regardless. Defaults to
    /// collapsed.
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// Short status pill shown in the compact Depth header when a water level
    /// adjusts the charted depth ("Adjusted" for S-104, "Predicted" for a
    /// harmonic tide prediction); empty when static.
    /// </summary>
    public string CompactStatusBadge => !HasTide
        ? string.Empty
        : IsTidePredicted
            ? Strings.Pick_Depth_CompactPredicted
            : Strings.Pick_Depth_CompactAdjusted;

    /// <summary>
    /// Headline label for the prominent depth readout: "ADJUSTED DEPTH AT SELECTED TIME"
    /// when a live tide series drives it (the value follows the selected timeline
    /// step), or "CHARTED DEPTH · WATER LEVEL NOT APPLIED" when only the charted depth is
    /// available.
    /// </summary>
    public string DepthNowLabel => !HasTide
        ? Strings.Pick_Depth_Label_DepthStatic
        : IsTidePredicted ? Strings.Pick_Depth_Label_DepthNowPredicted : Strings.Pick_Depth_Label_DepthNow;

    /// <summary>
    /// The value shown in the prominent readout: the tide-adjusted depth at the
    /// current global time when tide data overlaps, otherwise the static base
    /// depth.
    /// </summary>
    public string DisplayDepthText => HasTide ? DepthNowText : BaseDepthText;

    /// <summary><c>true</c> when the base depth came from an S-102 bathymetric surface.</summary>
    public bool IsBathymetrySource => Result.Base.Source == BaseDepthSource.Bathymetry;

    /// <summary><c>true</c> when the base depth came from the nearest S-101 sounding.</summary>
    public bool IsSoundingSource => Result.Base.Source == BaseDepthSource.Sounding;

    /// <summary>
    /// <c>true</c> when the base depth came from a charted S-101 area (a dredged
    /// area or a depth area).
    /// </summary>
    public bool IsChartedAreaSource =>
        Result.Base.Source is BaseDepthSource.DredgedArea or BaseDepthSource.DepthArea;

    /// <summary><c>true</c> when an uncertainty caption is shown.</summary>
    public bool HasUncertainty => !string.IsNullOrEmpty(UncertaintyText);

    /// <summary>
    /// The uncertainty caption at the timeline's time: with water level
    /// applied, the S-102 and S-104 uncertainties combined as independent,
    /// √(σ₁₀₂² + σ₁₀₄²) (S-98 Appendix D-2), or which one isn't provided;
    /// without, the S-102 uncertainty. Empty when there's nothing to say.
    /// </summary>
    public string UncertaintyText
    {
        get => _uncertaintyText;
        private set
        {
            if (SetProperty(ref _uncertaintyText, value))
            {
                OnPropertyChanged(nameof(HasUncertainty));
            }
        }
    }

    /// <summary>
    /// <c>true</c> when S-104 water level covers the location but was refused
    /// because its vertical datum differs from the charted depth's, or either
    /// isn't declared.
    /// </summary>
    public bool HasDatumNote => Result.Refusal is not null || Result.DatumUnconfirmed;

    /// <summary>
    /// Why the water level was refused, e.g. "Not adjusted: S-102 on Mean
    /// Lower Low Water, S-104 on Lowest Astronomical Tide."; empty when not refused.
    /// </summary>
    public string DatumNoteText => Result.Refusal is { } refusal
        ? FormatRefusal(refusal)
        : Result.DatumUnconfirmed ? Strings.Pick_Depth_DatumUnconfirmed : string.Empty;

    /// <summary>
    /// <c>true</c> when no S-104 water level covers the location, so the
    /// static-depth info bar shows (not when covering water level was refused).
    /// </summary>
    public bool ShowNoTideInfo => !HasTide && Result.Refusal is null;

    /// <summary><c>true</c> when an S-104 tide series overlaps the location.</summary>
    public bool HasTide => Result.Tide is not null;

    /// <summary>Identifier of the selected S-104 dataset, or empty when none.</summary>
    public string TideDatasetId => Result.Tide?.DatasetId ?? string.Empty;

    /// <summary>Empty-state caption shown when no tide data overlaps.</summary>
    public string NoTideText => Strings.Pick_Depth_NoTide;

    /// <summary>
    /// The tide-adjusted depth at the current global time, formatted, or a
    /// placeholder when unavailable.
    /// </summary>
    public string DepthNowText
    {
        get => _depthNowText;
        private set
        {
            if (SetProperty(ref _depthNowText, value) && HasTide)
            {
                // The prominent readout mirrors DepthNowText while tide data drives it.
                OnPropertyChanged(nameof(DisplayDepthText));
            }
        }
    }

    /// <summary>
    /// The S-104 tide height at the current global time, formatted, or a
    /// placeholder when unavailable.
    /// </summary>
    public string TideNowText
    {
        get => _tideNowText;
        private set => SetProperty(ref _tideNowText, value);
    }

    /// <summary><c>true</c> when a safety-depth reference line is drawn.</summary>
    public bool HasSafetyDepth { get; }

    /// <inheritdoc />
    protected override void OnChartThemeChanged(ChartTheme theme)
    {
        base.OnChartThemeChanged(theme);
        _depthStrokePaint.Color = theme.SeriesPrimary;
        _predictedStrokePaint.Color = theme.SeriesPrimary;
        _uncertaintyStrokePaint.Color = theme.SeriesPrimary.WithAlpha(0x55);
        _safetyStrokePaint.Color = theme.NowMarker;
        _depthAxisLabelsPaint.Color = theme.AxisLabel;
        _depthAxisNamePaint.Color = theme.AxisName;
        _depthAxisSeparatorsPaint.Color = theme.Separator;
    }

    /// <inheritdoc />
    protected override void OnNowMarkerChanged(DateTime time) => RefreshNow(time);

    private void RefreshNow(DateTime? time)
    {
        var water = time is { } t ? Result.WaterLevelAt(t) : null;
        if (water is { } sample)
        {
            DepthNowText = DepthFormatting.Format(_baseDepthMetres + sample.HeightMeters, _depthUnit);
            TideNowText = DepthFormatting.Format(sample.HeightMeters, _depthUnit);
        }
        else
        {
            DepthNowText = Strings.Pick_Depth_Value_Unavailable;
            TideNowText = Strings.Pick_Depth_Value_Unavailable;
        }

        var predicted = water is { Source: { IsPredicted: true } source } ? source : null;
        if (predicted != _predicted)
        {
            _predicted = predicted;
            OnPropertyChanged(nameof(IsTidePredicted));
            OnPropertyChanged(nameof(TidePredictedText));
            OnPropertyChanged(nameof(TidePredictedDetail));
            OnPropertyChanged(nameof(TideSourceTooltip));
            OnPropertyChanged(nameof(DepthNowLabel));
            OnPropertyChanged(nameof(CompactStatusBadge));
        }

        UncertaintyText = FormatUncertainty(Result.UncertaintyMeters, water);
    }

    private static string PredictedDetail(WaterLevelSourceInfo source)
    {
        var parts = new List<string>(3);
        if (source.DistanceMeters is { } d)
        {
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_PredictedAwayFormat, d / 1000));
        }

        parts.Add(source.ReferenceStationId is { } reference
            ? string.Format(
                CultureInfo.CurrentCulture,
                Strings.Pick_Depth_PredictedFromReferenceFormat,
                string.IsNullOrWhiteSpace(source.ReferenceStationName) ? reference : $"{source.ReferenceStationName} {reference}")
            : Strings.Pick_Depth_PredictedHarmonic);
        parts.Add(Strings.Pick_Depth_PredictedNotAForecast);
        return string.Join(" · ", parts);
    }

    private string FormatUncertainty(double? charted, AppliedWaterLevel? water)
    {
        string F(double metres) => DepthFormatting.Format(metres, _depthUnit);

        if (!HasTide || water is not { } sample)
        {
            // No water level at this time: only the charted uncertainty applies.
            return charted is { } c
                ? string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Uncertainty, F(c))
                : string.Empty;
        }

        return (charted, sample.UncertaintyMeters) switch
        {
            ({ } a, { } b) => string.Format(
                CultureInfo.CurrentCulture,
                Strings.Pick_Depth_CombinedUncertainty,
                F(LocationDepthResult.CombineUncertainty(a, b)!.Value),
                F(a),
                F(b)),
            (null, { } b) => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_WaterLevelUncertainty, F(b)),
            ({ } a, null) when sample.Source.IsPredicted => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_ChartedUncertaintyPredictedFormat, F(a)),
            ({ } a, null) => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_ChartedUncertaintyOnly, F(a)),
            _ when sample.Source.IsPredicted => Strings.Pick_Depth_PredictionUncertainty,
            _ => Strings.Pick_Depth_WaterLevelUncertaintyNotProvided,
        };
    }

    private static string FormatRefusal(WaterLevelRefusal refusal)
    {
        var product = refusal.DepthProduct;
        if (refusal.Agreement == DatumAgreement.Different)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                refusal.Predicted ? Strings.Pick_Depth_Refused_DifferentDatumPredicted : Strings.Pick_Depth_Refused_DifferentDatum,
                product,
                DepthBasisText.DatumLabel(refusal.DepthDatumCode),
                DepthBasisText.DatumLabel(refusal.WaterLevelDatumCode));
        }

        var depthDeclared = refusal.DepthDatumCode is { } d && VerticalDatums.TryGetLabel(d, out _);
        var waterDeclared = refusal.WaterLevelDatumCode is { } w && VerticalDatums.TryGetLabel(w, out _);
        var undeclared = (depthDeclared, waterDeclared) switch
        {
            (false, false) => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Refused_Both, product),
            (false, true) => product,
            _ => refusal.Predicted ? Strings.Pick_Depth_PredictionNoun : "S-104",
        };
        return string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_Refused_UndeclaredDatum, undeclared);
    }

    private ISeries[] BuildSeries(LocationDepthResult result, DepthUnit depthUnit)
    {
        var series = new List<ISeries>(3);

        if (result.DepthOverTime.Any(p => p.UncertaintyMeters is not null))
        {
            series.Add(BoundarySeries(result, depthUnit, +1));
            series.Add(BoundarySeries(result, depthUnit, -1));
        }

        // S-104 steps on the solid line, predicted ones on a dashed line
        // (D7). A step where the source changes is on both, so the two join.
        var curve = result.DepthOverTime;
        var points = new List<DateTimePoint>(curve.Count);
        var predicted = new List<DateTimePoint>();
        for (var i = 0; i < curve.Count; i++)
        {
            var point = curve[i];
            var nextPredicted = i + 1 < curve.Count && curve[i + 1].Predicted;
            var previousPredicted = i > 0 && curve[i - 1].Predicted;

            // Emit a point for every time step, using a null value at NoData
            // steps so LiveCharts breaks the line at the gap rather than
            // connecting across missing tide data.
            var value = point.DepthMeters is { } depth ? DepthFormatting.ToDisplay(depth, depthUnit) : (double?)null;
            var onSolid = !point.Predicted || (i + 1 < curve.Count && !curve[i + 1].Predicted) || (i > 0 && !curve[i - 1].Predicted);
            var onDashed = point.Predicted || nextPredicted || previousPredicted;
            points.Add(new DateTimePoint(point.Time, onSolid ? value : null));
            if (onDashed || predicted.Count > 0)
            {
                predicted.Add(new DateTimePoint(point.Time, onDashed ? value : null));
            }
        }

        if (predicted.Count > 0)
        {
            series.Add(new LineSeries<DateTimePoint>
            {
                Name = Strings.Pick_Depth_Series_Predicted,
                Values = predicted,
                Stroke = _predictedStrokePaint,
                Fill = null,
                GeometrySize = 0,
                GeometryStroke = null,
                GeometryFill = null,
                XToolTipLabelFormatter = p => FormatTooltipDateTime(
                    new DateTime((long)p.Coordinate.SecondaryValue, DateTimeKind.Utc)),
                YToolTipLabelFormatter = p => p.Coordinate.PrimaryValue.ToString("0.##", CultureInfo.InvariantCulture)
                    + " " + DepthFormatting.UnitAbbreviation(depthUnit),
            });
        }

        series.Add(new LineSeries<DateTimePoint>
        {
            Name = Strings.Pick_Depth_Series_TideAdjusted,
            Values = points,
            Stroke = _depthStrokePaint,
            Fill = null,
            GeometrySize = 0,
            GeometryStroke = null,
            GeometryFill = null,
            XToolTipLabelFormatter = p => FormatTooltipDateTime(
                new DateTime((long)p.Coordinate.SecondaryValue, DateTimeKind.Utc)),
            YToolTipLabelFormatter = p => p.Coordinate.PrimaryValue.ToString("0.##", CultureInfo.InvariantCulture)
                + " " + DepthFormatting.UnitAbbreviation(depthUnit),
        });

        return series.ToArray();
    }

    private LineSeries<DateTimePoint> BoundarySeries(LocationDepthResult result, DepthUnit depthUnit, int sign)
    {
        var points = new List<DateTimePoint>(result.DepthOverTime.Count);
        foreach (var point in result.DepthOverTime)
        {
            // Match the main curve: emit a null-valued point at NoData steps so
            // the uncertainty boundary breaks at the gap instead of bridging it.
            // The band is the combined uncertainty at each step.
            points.Add(point is { DepthMeters: { } depth, UncertaintyMeters: { } unc }
                ? new DateTimePoint(point.Time, DepthFormatting.ToDisplay(depth + (sign * unc), depthUnit))
                : new DateTimePoint(point.Time, null));
        }

        return new LineSeries<DateTimePoint>
        {
            Values = points,
            Stroke = _uncertaintyStrokePaint,
            Fill = null,
            GeometrySize = 0,
            GeometryStroke = null,
            GeometryFill = null,
            IsHoverable = false,
        };
    }

    private static StationTimeSeriesSnapshot BuildSnapshot(LocationDepthCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var (result, locationLabel, latitude, longitude, depthUnit, _) = card;

        var times = result.DepthOverTime.Select(p => p.Time).ToList();
        var values = result.DepthOverTime
            .Select(p => p.DepthMeters is { } d ? (float)DepthFormatting.ToDisplay(d, depthUnit) : float.NaN)
            .ToList();

        return new StationTimeSeriesSnapshot
        {
            StationId = locationLabel,
            Latitude = latitude,
            Longitude = longitude,
            Times = times,
            Channels =
            [
                new StationTimeSeriesChannel
                {
                    Key = DepthChannelKey,
                    DisplayName = Strings.Pick_Depth_Series_TideAdjusted,
                    Unit = DepthFormatting.UnitAbbreviation(depthUnit),
                    Values = values,
                },
            ],
        };
    }
}

/// <summary>
/// The data of a depth-over-time card (#1401): the assimilated depth at a
/// picked location, where it is, and the depth unit and safety depth it is
/// shown with.
/// </summary>
/// <param name="Result">The assimilated depth result for the location.</param>
/// <param name="LocationLabel">Formatted location label shown on the card.</param>
/// <param name="Latitude">Pick latitude in decimal degrees (WGS-84).</param>
/// <param name="Longitude">Pick longitude in decimal degrees (WGS-84).</param>
/// <param name="DepthUnit">The mariner's selected depth display unit.</param>
/// <param name="SafetyDepthMetres">
/// The mariner safety depth in metres to draw as a reference line, or
/// <see langword="null"/> for none.
/// </param>
internal sealed record LocationDepthCard(
    LocationDepthResult Result,
    string LocationLabel,
    double Latitude,
    double Longitude,
    DepthUnit DepthUnit,
    double? SafetyDepthMetres);
