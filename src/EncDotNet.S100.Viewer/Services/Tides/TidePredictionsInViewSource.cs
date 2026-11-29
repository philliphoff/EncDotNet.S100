using EncDotNet.S100.Collections;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tides;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.Services.Tides;

/// <summary>Tide predictions as the DEPTHS indicator sees them, for a view.</summary>
internal interface ITidePredictionsInView
{
    /// <summary>Raised when what <see cref="For"/> returns may have changed.</summary>
    event EventHandler? Changed;

    /// <summary>The predictions for a view.</summary>
    /// <param name="view">The view, or null when unknown.</param>
    TidePredictionsInView For(GeoBounds? view);

    /// <summary>
    /// The tide-prediction station water level adjustment uses in a view: the
    /// one nearest the view's centre, within <see cref="TidePredictionsInViewSource.ReachMeters"/>
    /// of it, that predicts on MLLW (split map step 3 §2.6, D25).
    /// </summary>
    /// <param name="view">The view, or null when unknown.</param>
    /// <returns>The station and its predictor, or null when none is in reach or the station list isn't loaded.</returns>
    ViewTideStation? StationFor(GeoBounds? view);
}

/// <summary>A tide-prediction station in a view, with its predictor (split map step 3 D25).</summary>
/// <param name="Name">The station's name, such as <c>Seattle</c>.</param>
/// <param name="Id">The station's identifier, such as <c>9447130</c>.</param>
/// <param name="Predictor">The station's predictor, on MLLW.</param>
internal sealed record ViewTideStation(string Name, string Id, ITidePredictor Predictor)
{
    /// <summary>"Seattle 9447130", as the DEPTHS indicator names it.</summary>
    public string Label => $"{Name} {Id}";
}

/// <summary>
/// Tide predictions as the DEPTHS indicator sees them (tide predictions
/// design D2, D9, D15): whether they're in use, the stations in reach of the
/// view, and whether the station list is stale.
/// </summary>
internal sealed class TidePredictionsInViewSource : ITidePredictionsInView
{
    /// <summary>How far a station's prediction reaches (D19): 10 km.</summary>
    public const double ReachMeters = 10_000;

    private const double MetersPerDegreeLatitude = 111_320;

    private readonly TideStationListService _list;
    private readonly TidePredictionSourceService _predictions;
    private ViewTideStation? _lastStation;

    /// <summary>Creates the source.</summary>
    /// <param name="list">The station list.</param>
    /// <param name="predictions">The source switch's state.</param>
    public TidePredictionsInViewSource(TideStationListService list, TidePredictionSourceService predictions)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(predictions);
        _list = list;
        _predictions = predictions;
        _list.Changed += (_, _) =>
        {
            _lastStation = null;
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _predictions.StateChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public TidePredictionsInView For(GeoBounds? view)
    {
        if (_list.Catalogue is not { } catalogue || view is not { } v)
        {
            // Read the cached list in the background for the flyout's offer (D2).
            _ = _list.EnsureLoadedAsync();
            return TidePredictionsInView.None;
        }

        var (box, centre) = Reach(v);
        var stations = catalogue.FindWithin(box, centre)
            .Where(m => catalogue.TryCreatePrediction(m.Station.Id, VerticalDatum.MeanLowerLowWater) is not null)
            .Select(m => $"{m.Station.Name} {m.Station.Id}")
            .ToArray();
        return new TidePredictionsInView(
            _predictions.State == TidePredictionSourceState.InUse,
            stations,
            (int)VerticalDatum.MeanLowerLowWater,
            _list.IsStale,
            catalogue.Retrieved);
    }

    /// <inheritdoc />
    public ViewTideStation? StationFor(GeoBounds? view)
    {
        if (_list.Catalogue is not { } catalogue || view is not { } v)
        {
            _ = _list.EnsureLoadedAsync();
            return null;
        }

        var (box, centre) = Reach(v);
        foreach (var match in catalogue.FindWithin(box, centre))
        {
            // Panning keeps asking for the same station: keep its predictor.
            if (_lastStation is { } last && last.Id == match.Station.Id)
                return last;
            if (catalogue.TryCreatePrediction(match.Station.Id, VerticalDatum.MeanLowerLowWater) is { } prediction)
                return _lastStation = new ViewTideStation(match.Station.Name, match.Station.Id, prediction.Predictor);
        }

        return null;
    }

    private static (BoundingBox Box, GeoPosition Centre) Reach(GeoBounds v)
    {
        var padLat = ReachMeters / MetersPerDegreeLatitude;
        var padLon = padLat / Math.Max(0.1, Math.Cos(((v.South + v.North) / 2) * Math.PI / 180));
        var box = new BoundingBox(
            southLatitude: Math.Max(-90, v.South - padLat),
            westLongitude: v.West - padLon,
            northLatitude: Math.Min(90, v.North + padLat),
            eastLongitude: v.East + padLon);
        return (box, new GeoPosition((v.South + v.North) / 2, (v.West + v.East) / 2));
    }
}
