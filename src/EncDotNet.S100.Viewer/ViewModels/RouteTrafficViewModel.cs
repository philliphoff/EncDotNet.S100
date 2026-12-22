using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.RouteTraffic;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Traffic ahead in the Routes panel: the vessels
/// <see cref="RouteTrafficService"/> predicts to pass close to own ship along
/// the active route, or why there's no prediction.
/// </summary>
internal sealed class RouteTrafficViewModel : ViewModelBase
{
    // The smallest area shown for a vessel, so a very close one isn't zoomed in on too far.
    private const double MinZoomHalfMetres = 1000.0;

    private readonly RouteTrafficService _traffic;
    private readonly DisplayFormatting _formatting;
    private readonly ICapabilityAccessor<IMapViewportController> _viewport;

    /// <summary>Creates the section.</summary>
    /// <param name="traffic">The prediction.</param>
    /// <param name="formatting">The time format.</param>
    /// <param name="viewport">The map a selected vessel is shown on.</param>
    /// <param name="showOwnShip">Turns own ship on.</param>
    /// <param name="showInputs">Opens the AIS inputs.</param>
    public RouteTrafficViewModel(
        RouteTrafficService traffic,
        DisplayFormatting formatting,
        ICapabilityAccessor<IMapViewportController> viewport,
        Action showOwnShip,
        Action showInputs)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(formatting);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(showOwnShip);
        ArgumentNullException.ThrowIfNull(showInputs);
        _traffic = traffic;
        _formatting = formatting;
        _viewport = viewport;
        ShowOwnShipCommand = new RelayCommand(showOwnShip);
        ShowInputsCommand = new RelayCommand(showInputs);
        SelectCommand = new RelayCommand<RouteTrafficRowViewModel>(Select);
        _traffic.Changed += (_, _) => Refresh();
        _formatting.Changed += (_, _) => Refresh();
        Refresh();
    }

    private RouteTrafficSnapshot Current => _traffic.Current;

    /// <summary>Whether to show the section: there is a route, and AIS targets are added.</summary>
    public bool IsVisible => Current.State != RouteTrafficState.None;

    /// <summary>Whether the vessels are predicted.</summary>
    public bool IsLive => Current.State == RouteTrafficState.Live;

    /// <summary>The header's right end: how far ahead, or that there's no prediction.</summary>
    public string StatusText => Current.State switch
    {
        RouteTrafficState.Live => Strings.RouteTraffic_Horizon,
        RouteTrafficState.NotUnderWay => Strings.RouteTraffic_NotUnderWay,
        _ => Strings.RouteTraffic_NotAvailable,
    };

    /// <summary>The leg own ship is on, or <see langword="null"/>.</summary>
    public string? OnLegText => IsLive ? Leg(Strings.RouteTraffic_OnLegFormat, Current.LegIndex) : null;

    /// <summary>The vessels, soonest first.</summary>
    public ObservableCollection<RouteTrafficRowViewModel> Vessels { get; } = [];

    /// <summary>Whether the prediction found no vessel.</summary>
    public bool IsClear => IsLive && Current.Vessels.Count == 0;

    /// <summary>The line in bold: that no vessel was found, or what's missing.</summary>
    public string? Headline => Current.State switch
    {
        RouteTrafficState.Live when IsClear => string.Format(
            CultureInfo.CurrentCulture, Strings.RouteTraffic_NoneFormat, Current.Limit.TotalNauticalMiles),
        RouteTrafficState.OwnShipOff => Strings.RouteTraffic_OwnShipOff,
        RouteTrafficState.NotReceiving => Strings.RouteTraffic_NotReceiving,
        RouteTrafficState.NotOnRoute => Current.SubjectName is { } subject
            ? string.Format(CultureInfo.CurrentCulture, Strings.RouteTraffic_VesselNotOnRouteFormat, subject)
            : Strings.RouteTraffic_NotOnRoute,
        _ => null,
    };

    /// <summary>The text under the vessels or the headline.</summary>
    public string? Detail => Current.State switch
    {
        RouteTrafficState.Live => Join(
            IsClear ? CheckedText() : string.Format(
                CultureInfo.CurrentCulture,
                Strings.RouteTraffic_AssumptionFormat,
                PassageFormatting.Format(Current.Speed.TotalKnots, PassageQuantity.Speed, _formatting.DepthUnit)),
            Current.SubjectName is { } along
                ? string.Format(CultureInfo.CurrentCulture, Strings.RouteTraffic_AlongVesselFormat, along)
                : Current.IsOwnShipSimulated ? Strings.RouteTraffic_Simulated : null),
        RouteTrafficState.OwnShipOff => Strings.RouteTraffic_OwnShipOffText,
        RouteTrafficState.NotReceiving when Current.LastReceivedAt is { } last => string.Format(
            CultureInfo.CurrentCulture,
            Strings.RouteTraffic_LastReportFormat,
            PassageFormatting.FormatDuration(Current.EvaluatedAt - last)),
        RouteTrafficState.NotUnderWay or RouteTrafficState.NotOnRoute => Join(
            Current.SubjectName is { } waiting
                ? string.Format(CultureInfo.CurrentCulture, Strings.RouteTraffic_VesselNotUnderWayFormat, waiting)
                : Strings.RouteTraffic_NotUnderWayText,
            Current.Departure is { } departure && departure > Current.EvaluatedAt
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.RouteTraffic_DepartureFormat,
                    PassageFormatting.FormatEta(departure, Current.EvaluatedAt, _formatting.TimeFormat))
                : null),
        _ => null,
    };

    /// <summary>Whether to offer to show own ship.</summary>
    public bool CanShowOwnShip => Current.State == RouteTrafficState.OwnShipOff;

    /// <summary>Whether to offer to open the AIS inputs.</summary>
    public bool CanShowInputs => Current.State == RouteTrafficState.NotReceiving;

    /// <summary>Turns own ship on.</summary>
    public ICommand ShowOwnShipCommand { get; }

    /// <summary>Opens the AIS inputs.</summary>
    public ICommand ShowInputsCommand { get; }

    /// <summary>Selects a <see cref="RouteTrafficRowViewModel"/> and shows its vessel on the map.</summary>
    public ICommand SelectCommand { get; }

    private void Select(RouteTrafficRowViewModel? row)
    {
        if (row is null || Current.Vessels.FirstOrDefault(v => v.Mmsi == row.Mmsi) is not { } vessel)
            return;
        _traffic.Select(vessel.Mmsi);
        _viewport.Current?.ZoomToExtent(ExtentOf(vessel));
    }

    /// <summary>The EPSG:3857 extent with the vessel and where both are predicted to be, and some room around them.</summary>
    internal static MRect ExtentOf(RouteTrafficVessel vessel)
    {
        GeoPosition[] positions =
            [vessel.Position, vessel.Approach.RoutePositionAtCpa, vessel.Approach.TargetPositionAtCpa];
        var points = positions
            .Select(p => SphericalMercator.FromLonLat(
                // The short way across the antimeridian from the vessel.
                vessel.Position.Longitude + Math.IEEERemainder(p.Longitude - vessel.Position.Longitude, 360.0), p.Latitude))
            .ToArray();
        var (minX, maxX) = (points.Min(p => p.x), points.Max(p => p.x));
        var (minY, maxY) = (points.Min(p => p.y), points.Max(p => p.y));
        var halfX = Math.Max((maxX - minX) * 0.75, MinZoomHalfMetres);
        var halfY = Math.Max((maxY - minY) * 0.75, MinZoomHalfMetres);
        var (x, y) = ((minX + maxX) / 2.0, (minY + maxY) / 2.0);
        return new MRect(x - halfX, y - halfY, x + halfX, y + halfY);
    }

    private void Refresh()
    {
        // Rows are kept, so one that has the keyboard focus keeps it.
        var vessels = Current.Vessels;
        for (var i = 0; i < vessels.Count; i++)
        {
            var at = i;
            while (at < Vessels.Count && Vessels[at].Mmsi != vessels[i].Mmsi)
                at++;
            if (at == Vessels.Count)
                Vessels.Insert(i, new RouteTrafficRowViewModel(vessels[i].Mmsi));
            else if (at != i)
                Vessels.Move(at, i);
            Vessels[i].Update(
                vessels[i], Current.EvaluatedAt, _formatting.TimeFormat, vessels[i].Mmsi == _traffic.SelectedMmsi);
        }

        while (Vessels.Count > vessels.Count)
            Vessels.RemoveAt(Vessels.Count - 1);
        OnPropertyChanged(string.Empty);
    }

    private string CheckedText()
    {
        var miles = Current.DistanceChecked.TotalNauticalMiles;
        return Current.VesselsChecked == 1
            ? string.Format(CultureInfo.CurrentCulture, Strings.RouteTraffic_CheckedOneFormat, miles)
            : string.Format(CultureInfo.CurrentCulture, Strings.RouteTraffic_CheckedFormat, Current.VesselsChecked, miles);
    }

    private static string Join(string first, string? second) => second is null ? first : first + " " + second;

    /// <summary>Formats a leg by its waypoints' numbers.</summary>
    internal static string Leg(string format, int legIndex) =>
        string.Format(CultureInfo.CurrentCulture, format, legIndex + 1, legIndex + 2);
}
