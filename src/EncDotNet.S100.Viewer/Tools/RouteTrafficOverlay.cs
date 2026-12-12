using System.Globalization;
using Avalonia;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The vessels predicted to pass close to own ship on the active route, as the
/// route overlay draws them: an amber link between the two positions at that
/// time, a label, and a dotted line on from the vessel's course vector.
/// </summary>
/// <param name="Marks">The vessels, the one whose label is placed first in front.</param>
/// <param name="Colors">The colours for the chart palette.</param>
internal sealed record RouteTrafficOverlay(IReadOnlyList<RouteTrafficOverlay.Mark> Marks, RouteCheckColors Colors)
{
    /// <summary>One predicted approach.</summary>
    /// <param name="RoutePosition">Own ship's predicted position on the route.</param>
    /// <param name="VesselPosition">The vessel's predicted position.</param>
    /// <param name="VectorEnd">The end of the vessel's course vector, or <see langword="null"/> when it reaches past the approach or isn't moving.</param>
    /// <param name="Label">The distance and time.</param>
    internal sealed record Mark(GeoPosition RoutePosition, GeoPosition VesselPosition, GeoPosition? VectorEnd, string Label);

    /// <summary>What to draw for <paramref name="traffic"/>, or <see langword="null"/> when it lists no vessel.</summary>
    /// <param name="traffic">The prediction.</param>
    /// <param name="selectedMmsi">The vessel selected in the panel.</param>
    /// <param name="courseVector">The length of the course vectors on the map.</param>
    /// <param name="appearance">The chart palette.</param>
    /// <param name="timeFormat">The format of the times.</param>
    public static RouteTrafficOverlay? Build(
        RouteTrafficSnapshot? traffic,
        uint? selectedMmsi,
        TimeSpan courseVector,
        MeasureOverlayAppearance appearance,
        TimeFormat timeFormat)
    {
        if (traffic is not { Vessels.Count: > 0 })
            return null;
        return new RouteTrafficOverlay(
            [
                .. traffic.Vessels
                    .OrderByDescending(v => v.Mmsi == selectedMmsi)
                    .Select(v => new Mark(
                        v.Approach.RoutePositionAtCpa,
                        v.Approach.TargetPositionAtCpa,
                        VectorEnd(v, courseVector),
                        Label(v, traffic.EvaluatedAt, timeFormat))),
            ],
            RouteCheckColors.For(appearance.Palette));
    }

    private static GeoPosition? VectorEnd(RouteTrafficVessel vessel, TimeSpan courseVector) =>
        vessel.IsStationary || vessel.Approach.Tcpa <= courseVector
            ? null
            : Wgs84Geodesy.GeodesicInterpolate(
                vessel.Position, vessel.Approach.TargetPositionAtCpa, courseVector / vessel.Approach.Tcpa);

    private static string Label(RouteTrafficVessel vessel, DateTimeOffset evaluatedAt, TimeFormat timeFormat)
    {
        var miles = vessel.Approach.Cpa.TotalNauticalMiles;
        return vessel.Approach.Tcpa < RouteTrafficRowViewModel.Now
            ? string.Format(CultureInfo.CurrentCulture, Strings.Map_RouteTrafficNowFormat, miles)
            : string.Format(
                CultureInfo.CurrentCulture,
                Strings.Map_RouteTrafficFormat,
                miles,
                PassageFormatting.FormatEta(vessel.Approach.TimeAtCpa, evaluatedAt, timeFormat));
    }
}

/// <summary>Places the labels of a <see cref="RouteTrafficOverlay"/> on the screen.</summary>
internal static class RouteTrafficLayout
{
    /// <summary>A label's height.</summary>
    public const double LabelHeight = 20;

    /// <summary>How far a label is from the link it belongs to.</summary>
    public const double LabelDistance = 26;

    /// <summary>One approach on the screen.</summary>
    /// <param name="Route">Own ship's predicted position.</param>
    /// <param name="Vessel">The vessel's predicted position.</param>
    /// <param name="VectorEnd">Where the dotted line to <paramref name="Vessel"/> starts, if there is one.</param>
    /// <param name="Text">The label's text.</param>
    /// <param name="Label">Where the label goes, or <see langword="null"/> when there's no room for it.</param>
    internal sealed record Placed(Point Route, Point Vessel, Point? VectorEnd, string Text, Rect? Label)
    {
        /// <summary>The middle of the link, where the label's leader starts.</summary>
        public Point Middle => new((Route.X + Vessel.X) / 2, (Route.Y + Vessel.Y) / 2);
    }

    /// <summary>
    /// Places the marks in order. A label goes above its link, below it, or to
    /// one side: the first place clear of the links and the earlier labels.
    /// </summary>
    /// <param name="marks">The approaches, most important first.</param>
    /// <param name="toScreen">Projects a position.</param>
    /// <param name="labelWidth">Measures a label, its padding included.</param>
    public static IReadOnlyList<Placed> Place(
        IReadOnlyList<RouteTrafficOverlay.Mark> marks,
        Func<GeoPosition, Point?> toScreen,
        Func<string, double> labelWidth)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(toScreen);
        ArgumentNullException.ThrowIfNull(labelWidth);
        var placed = new List<Placed>(marks.Count);
        foreach (var mark in marks)
        {
            if (toScreen(mark.RoutePosition) is { } route && toScreen(mark.VesselPosition) is { } vessel)
            {
                placed.Add(new Placed(
                    route, vessel, mark.VectorEnd is { } end ? toScreen(end) : null, mark.Label, Label: null));
            }
        }

        var taken = placed.Select(p => new Rect(p.Route, p.Vessel).Normalize().Inflate(5)).ToList();
        for (var i = 0; i < placed.Count; i++)
        {
            var width = labelWidth(placed[i].Text);
            foreach (var place in Candidates(taken[i], width))
            {
                if (taken.Any(t => t.Intersects(place)))
                    continue;
                placed[i] = placed[i] with { Label = place };
                taken.Add(place);
                break;
            }
        }

        return placed;
    }

    private static Rect[] Candidates(Rect link, double width)
    {
        var centred = link.Center.X - (width / 2);
        var level = link.Center.Y - (LabelHeight / 2);
        return
        [
            new Rect(centred, link.Top - LabelDistance - LabelHeight, width, LabelHeight),
            new Rect(centred, link.Bottom + LabelDistance, width, LabelHeight),
            new Rect(link.Right + LabelDistance, level, width, LabelHeight),
            new Rect(link.Left - LabelDistance - width, level, width, LabelHeight),
        ];
    }
}
