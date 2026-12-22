using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary><see cref="VoyageText"/> and <see cref="VoyageOverlay"/>: a voyage's status in words and on the map (#2151).</summary>
public sealed class VoyageTextTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 14, 0, 0, TimeSpan.Zero);
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public VoyageTextTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [Fact]
    public void On_track_shows_the_schedule_variance_when_there_is_one()
    {
        Assert.Equal("On track", VoyageText.Status(Assessment(VoyageStatus.OnTrack)));
        Assert.Equal("On track · ETA +15 min", VoyageText.Status(Assessment(VoyageStatus.OnTrack, variance: TimeSpan.FromMinutes(15))));
        Assert.Equal("On track · ETA \u22125 min", VoyageText.Status(Assessment(VoyageStatus.OnTrack, variance: TimeSpan.FromMinutes(-5))));
        Assert.Equal(VoyageTone.Good, VoyageText.Tone(Assessment(VoyageStatus.OnTrack)));
    }

    [Fact]
    public void A_late_vessel_is_delayed()
    {
        var late = Assessment(VoyageStatus.OnTrack, variance: TimeSpan.FromMinutes(80), delayed: true);
        Assert.Equal("Delayed 1 h 20 min", VoyageText.Status(late));
        Assert.Equal(VoyageTone.Caution, VoyageText.Tone(late));
    }

    [Fact]
    public void Off_track_and_diverted_say_how_far_and_which_side()
    {
        var starboard = Assessment(VoyageStatus.OffTrack, crossTrackNm: 0.4);
        Assert.Equal("Off track 0.4 NM stbd", VoyageText.Status(starboard));
        Assert.Equal(VoyageTone.Warning, VoyageText.Tone(starboard));
        Assert.Equal("Diverted 2.1 NM port", VoyageText.Status(Assessment(VoyageStatus.Diverted, crossTrackNm: -2.1)));
    }

    [Theory]
    [InlineData(VoyageStatus.BeforeStart, "Not started", nameof(VoyageTone.Neutral))]
    [InlineData(VoyageStatus.Arrived, "Arrived", nameof(VoyageTone.Neutral))]
    [InlineData(VoyageStatus.SignalLost, "Signal lost", nameof(VoyageTone.Caution))]
    public void Other_states_have_their_own_words(VoyageStatus status, string text, string tone)
    {
        Assert.Equal(text, VoyageText.Status(Assessment(status)));
        Assert.Equal(tone, VoyageText.Tone(Assessment(status)).ToString());
    }

    [Fact]
    public void Progress_counts_waypoints_from_one()
    {
        // Heading for the waypoint at the end of the fourth leg of ten.
        Assert.Equal("WP 5 of 11 · 142 NM to go", VoyageText.Progress(Assessment(VoyageStatus.OnTrack, nextWaypoint: 4, toGoNm: 142), legCount: 10));
    }

    [Fact]
    public void The_eta_is_shown_with_the_planned_arrival()
    {
        var assessment = Assessment(VoyageStatus.OnTrack, eta: Now.AddHours(2).AddMinutes(20), planned: Now.AddHours(2).AddMinutes(5));
        Assert.Equal("ETA 16:20Z · planned 16:05Z", VoyageText.Eta(assessment, TimeFormat.Utc));
        Assert.Null(VoyageText.Eta(Assessment(VoyageStatus.OnTrack), TimeFormat.Utc));
    }

    [Fact]
    public void The_map_tethers_only_tracked_vessels_off_their_routes()
    {
        var off = new GeoPosition(47.61, -122.39);
        var overlay = VoyageOverlay.Build(
            [
                new VoyageMapInput("MV AURORA", Assessment(VoyageStatus.OffTrack, crossTrackNm: 0.4), off),
                new VoyageMapInput("HARBOUR HAWK", Assessment(VoyageStatus.Diverted, crossTrackNm: -2.1), off),
                new VoyageMapInput("ON TIME", Assessment(VoyageStatus.OnTrack), off),
                new VoyageMapInput("UNHEARD", Assessment(VoyageStatus.OffTrack, crossTrackNm: 1), null),
            ],
            MeasureOverlayAppearance.Default);

        Assert.NotNull(overlay);
        Assert.Collection(
            overlay.Tethers,
            hawk =>
            {
                Assert.Equal("HARBOUR HAWK · 2.1 NM port", hawk.Label);
                Assert.True(hawk.IsDiverted);
            },
            aurora =>
            {
                Assert.Equal("MV AURORA · 0.4 NM stbd", aurora.Label);
                Assert.False(aurora.IsDiverted);
                Assert.Equal(off, aurora.Vessel);
            });
        Assert.Null(VoyageOverlay.Build([new VoyageMapInput("ON TIME", Assessment(VoyageStatus.OnTrack), off)], MeasureOverlayAppearance.Default));
    }

    private static VoyageAssessment Assessment(
        VoyageStatus status,
        double crossTrackNm = 0,
        TimeSpan? variance = null,
        bool delayed = false,
        int nextWaypoint = 1,
        double toGoNm = 10,
        DateTimeOffset? eta = null,
        DateTimeOffset? planned = null) => new()
        {
            VesselKey = VesselKey.ForMmsi(5),
            VoyageId = "route",
            EvaluatedAt = Now,
            Status = status,
            NearestLegIndex = Math.Max(0, nextWaypoint - 1),
            NearestPointOnRoute = new GeoPosition(47.60, -122.40),
            CrossTrack = Length.FromNauticalMiles(crossTrackNm),
            ActiveCrossTrackLimit = Length.FromNauticalMiles(0.25),
            DistanceToGo = Length.FromNauticalMiles(toGoNm),
            TotalRouteDistance = Length.FromNauticalMiles(200),
            ProgressFraction = 0.5,
            NextWaypointIndex = nextWaypoint,
            ScheduleVariance = variance,
            IsScheduleDelayed = delayed,
            EstimatedArrival = eta,
            PlannedArrival = planned,
        };
}
