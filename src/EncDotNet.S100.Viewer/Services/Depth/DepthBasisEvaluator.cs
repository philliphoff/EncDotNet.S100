using EncDotNet.S100.Collections;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>One loaded dataset, as the depth basis sees it.</summary>
/// <param name="DisplayName">The name the Datasets panel shows.</param>
/// <param name="Spec">The product: "S-101", "S-102", "S-104", ….</param>
/// <param name="Active">The dataset's Active flag.</param>
/// <param name="Footprint">Its footprint in degrees (the same one the Timeline's In map view filter tests), or <see langword="null"/> when not known yet.</param>
/// <param name="VerticalDatumCode">Its vertical datum as an S-100 code, or <see langword="null"/> when not declared.</param>
/// <param name="Start">S-104 only: the first time step (UTC).</param>
/// <param name="End">S-104 only: the last time step (UTC).</param>
/// <param name="WaterLevelKind">S-104 only: grid or station.</param>
/// <param name="Run">S-104 only: the run (issue time, UTC).</param>
internal sealed record DepthBasisDataset(
    string DisplayName,
    string Spec,
    bool Active,
    GeoBounds? Footprint,
    int? VerticalDatumCode,
    DateTime? Start = null,
    DateTime? End = null,
    WaterLevelSourceKind? WaterLevelKind = null,
    DateTime? Run = null)
{
    /// <summary>
    /// A chart cell's vertical clearances in the view, as last drawn with a
    /// water level adjustment (<c>clearance-water-level-adjustment.md</c> §2.7);
    /// <see langword="null"/> for any other dataset.
    /// </summary>
    public ClearanceAdjustmentCounts? Clearances { get; init; }
}

/// <summary>A snapshot of everything the depth basis depends on.</summary>
/// <param name="Datasets">The loaded datasets.</param>
/// <param name="View">The map view in degrees, or <see langword="null"/> before the first view.</param>
/// <param name="ViewTime">The map's view time.</param>
/// <param name="Adjustment">
/// What the map's drawn chart applies of chart water level adjustment
/// (#1132), at that map's own time (split map step 3 §2.5), or
/// <see langword="null"/> when adjustment is off.
/// </param>
internal sealed record DepthBasisInputs(
    IReadOnlyList<DepthBasisDataset> Datasets,
    GeoBounds? View,
    DateTimeOffset ViewTime,
    ChartAdjustmentState? Adjustment,
    TidePredictionsInView Predictions);

/// <summary>Tide predictions as the DEPTHS indicator sees them (tide predictions design D2, D9, D15).</summary>
/// <param name="InUse">Whether predictions are a water-level source now.</param>
/// <param name="Stations">The stations in reach of the view, as "Seattle 9447130", nearest the centre first.</param>
/// <param name="VerticalDatumCode">The datum predictions are on (MLLW).</param>
/// <param name="Stale">Whether NOAA has newer data than the list.</param>
/// <param name="ListDate">The list's date.</param>
internal sealed record TidePredictionsInView(
    bool InUse,
    IReadOnlyList<string> Stations,
    int? VerticalDatumCode,
    bool Stale,
    DateTimeOffset? ListDate)
{
    /// <summary>No station list, or no stations near the view.</summary>
    public static TidePredictionsInView None { get; } = new(false, [], null, false, null);
}

/// <summary>
/// Decides what the depths on the chart are relative to (#1191): every rule
/// in <c>docs/design/depth-basis-indicator.md</c> §2.2, free of Avalonia.
/// </summary>
internal static class DepthBasisEvaluator
{
    /// <summary>The products whose depths the chart draws.</summary>
    internal static readonly IReadOnlySet<string> DepthSpecs =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "S-101", "S-401", "S-57", "S-102" };

    /// <summary>The water-level product.</summary>
    internal const string WaterLevelSpec = "S-104";

    /// <summary>The spec of the predicted water-level row (MCP <c>spec: "prediction"</c>, D17).</summary>
    internal const string PredictionSpec = "prediction";

    /// <summary>The depth products chart-wide adjustment applies to (#1132).</summary>
    internal static readonly IReadOnlySet<string> AdjustableSpecs =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "S-101", "S-401", "S-102" };

    /// <summary>
    /// How far a fixed-station S-104 series reaches beyond its stations, the
    /// limit the route check uses (<see cref="RouteCheckSourceOptions.MaxStationDistanceMeters"/>).
    /// </summary>
    internal static readonly double StationReachMeters = new RouteCheckSourceOptions().MaxStationDistanceMeters;

    private const double MetersPerDegreeLatitude = 111_320;

    /// <summary>Evaluates the depth basis.</summary>
    /// <param name="inputs">The snapshot.</param>
    /// <returns>The basis; <see cref="DepthBasis.Hidden"/> when no depth-bearing dataset is loaded and active.</returns>
    public static DepthBasis Evaluate(DepthBasisInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var depthDatasets = inputs.Datasets.Where(d => d.Active && DepthSpecs.Contains(d.Spec)).ToList();
        if (depthDatasets.Count == 0)
            return DepthBasis.Hidden;

        var depthSources = depthDatasets
            .Where(d => MeetsView(d.Footprint, inputs.View))
            .OrderBy(d => SpecOrder(d.Spec))
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(d => new DepthBasisSource(d.DisplayName, d.Spec, d.VerticalDatumCode))
            .ToList();

        var waterLevelSources = inputs.Datasets
            .Where(d => d.Active
                && string.Equals(d.Spec, WaterLevelSpec, StringComparison.OrdinalIgnoreCase)
                && MeetsView(Reach(d), inputs.View))
            .OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(d => new DepthBasisSource(d.DisplayName, d.Spec, d.VerticalDatumCode, d.Start, d.End, d.WaterLevelKind, d.Run))
            .ToList();

        // Predictions apply only where no S-104 covers (D1): one row for the
        // stations in reach of the view.
        var predictions = inputs.Predictions;
        var s104InView = waterLevelSources.Count > 0;
        var offers = !predictions.InUse && !s104InView && predictions.Stations.Count > 0;
        if (predictions.InUse && predictions.Stations.Count > 0)
        {
            waterLevelSources.Add(new DepthBasisSource(
                WaterLevelSourceInfo.PredictionDatasetId,
                PredictionSpec,
                predictions.VerticalDatumCode,
                Kind: WaterLevelSourceKind.Prediction));
        }

        var datum = Agreement(depthSources, waterLevelSources);
        var adjustment = inputs.Adjustment;
        var clearances = depthDatasets
            .Where(d => d.Clearances is not null && MeetsView(d.Footprint, inputs.View))
            .Aggregate(ClearanceAdjustmentCounts.None, (sum, d) => sum.Plus(d.Clearances ?? ClearanceAdjustmentCounts.None));
        DepthBasis With(DepthBasis basis) => basis with
        {
            Clearances = basis.Kind == DepthBasisKind.Adjusted ? clearances : ClearanceAdjustmentCounts.None,
            PredictedStations = predictions.InUse ? predictions.Stations : [],
            OffersPredictions = offers,
            PredictionsStale = predictions.InUse && predictions.Stale,
            StationListDate = predictions.ListDate,
        };

        if (adjustment is not { AppliedTime: { } applied })
        {
            // Off, or on with nothing drawn yet: the chart is charted.
            return With(new DepthBasis(
                DepthBasisKind.Charted,
                waterLevelSources.Count > 0 ? DepthBasisReason.NotApplied : DepthBasisReason.None,
                null,
                inputs.ViewTime,
                null,
                true,
                datum,
                depthSources,
                waterLevelSources));
        }

        DepthBasis Charted(WaterLevelStatus status, DatumAgreement? agreement, IReadOnlyList<DepthBasisSource>? notAdjusted = null) => With(new(
            DepthBasisKind.Charted,
            DepthBasisReason.WaterLevel,
            status,
            inputs.ViewTime,
            applied,
            true,
            agreement,
            depthSources,
            waterLevelSources,
            notAdjusted));

        if (waterLevelSources.Count == 0 || !adjustment.FootprintBounds.Any(f => MeetsView(f, inputs.View)))
            return Charted(WaterLevelStatus.NoCoverage, datum);

        // Only water levels whose time range holds the applied time adjust anything.
        var current = waterLevelSources.Where(w => Covers(w, applied)).ToList();
        if (current.Count == 0)
        {
            var after = waterLevelSources.All(w => w.End is { } end && applied > end);
            return Charted(after ? WaterLevelStatus.AfterEnd : WaterLevelStatus.BeforeStart, datum);
        }

        var adjusted = new List<DepthBasisSource>();
        var refused = new List<DepthBasisSource>();
        var unconfirmed = false;
        foreach (var depth in depthSources)
        {
            // Translated S-57 cells are drawn as charted: only S-101 (and
            // S-401) and S-102 portrayal take the water level.
            if (!AdjustableSpecs.Contains(depth.Spec))
            {
                refused.Add(depth);
                continue;
            }

            var agreements = current
                .Select(w => VerticalDatumCheck.Compare(depth.VerticalDatumCode, w.VerticalDatumCode))
                .Where(adjustment.Permits)
                .ToList();
            if (agreements.Count == 0)
            {
                refused.Add(depth);
                continue;
            }

            adjusted.Add(depth);
            unconfirmed |= !agreements.Contains(DatumAgreement.Same);
        }

        if (adjusted.Count == 0)
        {
            // Only charted products in view (translated S-57): the datums
            // aren't the reason, so don't say "datum mismatch".
            if (refused.All(r => !AdjustableSpecs.Contains(r.Spec)))
            {
                return With(new DepthBasis(
                    DepthBasisKind.Charted,
                    DepthBasisReason.ProductNotAdjusted,
                    null,
                    inputs.ViewTime,
                    applied,
                    true,
                    Agreement(depthSources, current),
                    depthSources,
                    waterLevelSources,
                    refused));
            }

            return Charted(WaterLevelStatus.DatumMismatch, Agreement(depthSources, current), refused);
        }

        var coversView = refused.Count == 0
            && inputs.View is { } view
            && adjustment.FootprintBounds.Any(f => Contains(f, view));
        var predictedCurrent = current.Any(w => w.Kind == WaterLevelSourceKind.Prediction);
        var s104Current = current.Any(w => w.Kind != WaterLevelSourceKind.Prediction);
        return With(new DepthBasis(
            DepthBasisKind.Adjusted,
            DepthBasisReason.None,
            WaterLevelStatus.Applied,
            inputs.ViewTime,
            applied,
            coversView,
            unconfirmed ? DatumAgreement.Unknown : DatumAgreement.Same,
            depthSources,
            waterLevelSources,
            refused)
        {
            Predicted = !predictedCurrent ? PredictedShare.None : s104Current ? PredictedShare.Part : PredictedShare.All,
        });
    }

    private static bool Covers(DepthBasisSource waterLevel, DateTime time) =>
        (waterLevel.Start is not { } start || time >= start) && (waterLevel.End is not { } end || time <= end);

    private static bool Contains(GeoBounds outer, GeoBounds inner) =>
        inner.South >= outer.South && inner.North <= outer.North
        && outer.Contains(new GeoPosition(inner.South, inner.West))
        && outer.Contains(new GeoPosition(inner.North, inner.East));

    /// <summary>
    /// Whether the depth sources and water-level sources share a vertical
    /// datum: <see cref="DatumAgreement.Different"/> when any pair differs,
    /// <see cref="DatumAgreement.Same"/> when every pair agrees, otherwise
    /// <see cref="DatumAgreement.Unknown"/>. <see langword="null"/> without both.
    /// </summary>
    internal static DatumAgreement? Agreement(
        IReadOnlyList<DepthBasisSource> depthSources,
        IReadOnlyList<DepthBasisSource> waterLevelSources)
    {
        if (depthSources.Count == 0 || waterLevelSources.Count == 0)
            return null;

        var allSame = true;
        foreach (var depth in depthSources)
        {
            foreach (var water in waterLevelSources)
            {
                switch (VerticalDatumCheck.Compare(depth.VerticalDatumCode, water.VerticalDatumCode))
                {
                    case DatumAgreement.Different:
                        return DatumAgreement.Different;
                    case DatumAgreement.Unknown:
                        allSame = false;
                        break;
                }
            }
        }

        return allSame ? DatumAgreement.Same : DatumAgreement.Unknown;
    }

    /// <summary>
    /// Whether a footprint meets the view. An unknown footprint or view
    /// counts as meeting it, so a dataset isn't left out before it has drawn.
    /// </summary>
    internal static bool MeetsView(GeoBounds? footprint, GeoBounds? view) =>
        footprint is not { } f || view is not { } v || f.Intersects(v);

    /// <summary>The footprint a dataset's water level reaches: a station series reaches <see cref="StationReachMeters"/> beyond its stations.</summary>
    private static GeoBounds? Reach(DepthBasisDataset dataset)
    {
        if (dataset.WaterLevelKind != WaterLevelSourceKind.Station || dataset.Footprint is not { } f)
            return dataset.Footprint;

        var padLat = StationReachMeters / MetersPerDegreeLatitude;
        var maxAbsLat = Math.Min(89, Math.Max(Math.Abs(f.South), Math.Abs(f.North)) + padLat);
        var padLon = Math.Min(180, padLat / Math.Cos(maxAbsLat * Math.PI / 180));
        var west = f.West - padLon;
        var east = f.East + padLon;
        if (f.LongitudeSpan + (2 * padLon) >= 360)
        {
            west = -180;
            east = 180;
        }
        else
        {
            west = GeoBounds.NormalizeLongitude(west);
            east = GeoBounds.NormalizeLongitude(east);
        }

        return new GeoBounds(Math.Max(-90, f.South - padLat), west, Math.Min(90, f.North + padLat), east);
    }

    private static int SpecOrder(string spec) =>
        string.Equals(spec, "S-102", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
}
