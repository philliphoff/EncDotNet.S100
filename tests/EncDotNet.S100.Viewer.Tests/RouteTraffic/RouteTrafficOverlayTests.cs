using System.Globalization;
using Avalonia;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.Tests.RouteTraffic;

/// <summary>The predicted passing points on the map: what is drawn, and where the labels go.</summary>
public sealed class RouteTrafficOverlayTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public RouteTrafficOverlayTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [Fact]
    public async Task Each_vessel_has_a_link_a_label_and_a_line_on_from_its_vector()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        var vessel = Assert.Single(f.Next().Vessels);

        var mark = Assert.Single(Build(f, TimeSpan.FromMinutes(6)).Marks);

        Assert.Equal(vessel.Approach.RoutePositionAtCpa, mark.RoutePosition);
        Assert.Equal(vessel.Approach.TargetPositionAtCpa, mark.VesselPosition);
        Assert.Matches(@"^0\.0\d NM · about 14:(09|10)Z$", mark.Label);
        // Its 6-minute vector at 12 kn is 1.2 NM long.
        var end = Assert.NotNull(mark.VectorEnd);
        Assert.InRange(Wgs84Geodesy.GeodesicDistanceMetres(vessel.Position, end) / 1852, 1.18, 1.22);
    }

    [Fact]
    public async Task A_vector_that_reaches_past_the_approach_needs_no_line_on()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.Next();

        Assert.Null(Assert.Single(Build(f, TimeSpan.FromMinutes(12)).Marks).VectorEnd);
    }

    [Fact]
    public async Task The_selected_vessel_is_labelled_first()
    {
        await using var f = new RouteTrafficFixture();
        f.ReportCrossing();
        f.ReportLaterCrossing();
        f.Next();
        f.Service.Select(3);

        Assert.Equal(f.Current.Vessels[1].Approach.RoutePositionAtCpa, Build(f, TimeSpan.Zero).Marks[0].RoutePosition);
    }

    [Fact]
    public async Task Without_vessels_there_is_nothing_to_draw()
    {
        await using var f = new RouteTrafficFixture();
        f.Next();

        Assert.Null(RouteTrafficOverlay.Build(f.Current, null, TimeSpan.Zero, MeasureOverlayAppearance.Default, TimeFormat.Utc));
        Assert.Null(RouteTrafficOverlay.Build(null, null, TimeSpan.Zero, MeasureOverlayAppearance.Default, TimeFormat.Utc));
    }

    [Fact]
    public void A_label_goes_above_its_link_and_the_next_one_where_there_is_room()
    {
        var placed = Place(Mark(100, 100), Mark(110, 100));

        var first = Assert.NotNull(placed[0].Label);
        var second = Assert.NotNull(placed[1].Label);
        Assert.True(first.Bottom < 100);
        Assert.True(second.Top > 100);
        Assert.False(first.Intersects(second));
    }

    [Fact]
    public void A_label_without_room_is_left_out_and_its_link_stays()
    {
        var placed = Place([.. Enumerable.Range(0, 12).Select(i => Mark(100 + i, 100))]);

        Assert.Equal(12, placed.Count);
        Assert.NotNull(placed[0].Label);
        Assert.Contains(placed, p => p.Label is null);
        var labels = placed.Select(p => p.Label).OfType<Rect>().ToList();
        Assert.All(labels, l => Assert.DoesNotContain(labels, other => other != l && other.Intersects(l)));
    }

    private static RouteTrafficOverlay Build(RouteTrafficFixture f, TimeSpan vector)
    {
        var overlay = RouteTrafficOverlay.Build(
            f.Current,
            f.Service.SelectedMmsi,
            vector,
            MeasureOverlayAppearance.Default with { Palette = PaletteType.Dusk },
            TimeFormat.Utc);
        Assert.NotNull(overlay);
        return overlay;
    }

    // A 10 px link with its left end at (x, y), on a map where a degree is a pixel.
    private static RouteTrafficOverlay.Mark Mark(double x, double y) =>
        new(new GeoPosition(y - 90, x - 180), new GeoPosition(y - 90, x - 170), null, "0.22 NM");

    private static IReadOnlyList<RouteTrafficLayout.Placed> Place(params RouteTrafficOverlay.Mark[] marks) =>
        RouteTrafficLayout.Place(marks, p => new Point(p.Longitude + 180, p.Latitude + 90), _ => 120);
}
