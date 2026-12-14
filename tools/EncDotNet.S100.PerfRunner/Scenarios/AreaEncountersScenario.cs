#if HAS_AREA_ENCOUNTER_MONITOR
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.PerfRunner.Scenarios;

/// <summary>
/// Shore watch close approaches (#2044): one <see cref="AreaEncounterMonitor.Update"/>
/// over 300 moving vessels in a 15 NM approach with a harbour area inside it,
/// as the viewer runs once a second. Every vessel is within the broad-phase
/// range of every other, so all 44,850 pairs are assessed.
/// </summary>
internal sealed class AreaEncountersScenario : IPerfScenario
{
    private const int VesselCount = 300;
    private const double South = 50.0;
    private const double West = 0.0;
    private const double SpanDegrees = 0.25;

    private static readonly DateTimeOffset Start = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private AreaEncounterMonitor? _monitor;
    private WatchVessel[] _vessels = [];
    private int _step;

    public string Name => "area-encounters";

    public string Description =>
        $"Shore watch: AreaEncounterMonitor.Update over {VesselCount} moving vessels in two overlapping areas.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        if (_monitor is null)
        {
            var approaches = new WatchArea("approaches", "Approaches", Box(South, West, South + SpanDegrees, West + SpanDegrees * 1.5));
            var harbour = new WatchArea("harbour", "Harbour", Box(South + 0.08, West + 0.12, South + 0.17, West + 0.26))
            {
                Limits = WatchLimits.Harbour,
            };
            _monitor = new AreaEncounterMonitor(new WatchAreaSet([approaches, harbour]));
            _vessels = Fleet();
        }

        // Each iteration is the next second of the watch.
        var now = Start.AddSeconds(_step++);
        var encounters = _monitor.Update(now, Advance(_vessels, _step));
        if (encounters.Count == 0)
        {
            throw new InvalidOperationException("Expected close approaches in a crowded approach.");
        }

        return Task.CompletedTask;
    }

    private static WatchVessel[] Fleet()
    {
        var random = new Random(2044);
        var vessels = new WatchVessel[VesselCount];
        for (var i = 0; i < VesselCount; i++)
        {
            vessels[i] = new WatchVessel
            {
                Participant = new EncounterParticipant
                {
                    Id = TargetId.ForMmsi((uint)(235_000_000 + i)),
                    Position = new GeoPosition(
                        South + random.NextDouble() * SpanDegrees,
                        West + random.NextDouble() * SpanDegrees * 1.5),
                    CourseOverGround = Angle.FromDegrees(random.NextDouble() * 360.0),
                    SpeedOverGround = Speed.FromKnots(2.0 + random.NextDouble() * 16.0),
                },
                ShipType = i % 10 == 0 ? 52 : 70,
            };
        }

        return vessels;
    }

    private static WatchVessel[] Advance(WatchVessel[] fleet, int seconds)
    {
        var moved = new WatchVessel[fleet.Length];
        for (var i = 0; i < fleet.Length; i++)
        {
            var p = fleet[i].Participant;
            var course = p.CourseOverGround.GetValueOrDefault().TotalRadians;
            var metres = p.SpeedOverGround.GetValueOrDefault().TotalMetresPerSecond * seconds;
            var lat = p.Position.Latitude + metres * Math.Cos(course) / 111_320.0;
            var lon = p.Position.Longitude + metres * Math.Sin(course) / (111_320.0 * Math.Cos(lat * Math.PI / 180.0));
            moved[i] = fleet[i] with { Participant = p with { Position = new GeoPosition(lat, lon) } };
        }

        return moved;
    }

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];
}
#endif
