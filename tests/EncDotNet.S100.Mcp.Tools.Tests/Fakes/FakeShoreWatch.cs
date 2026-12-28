using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Tests.Fakes;

/// <summary>
/// A shore watch made of real <c>Tracking.Watch</c> values: one harbour area
/// with a North sector (ticked in My sectors) and a calling-in line, one
/// alerting encounter in the sector and one quiet one outside it, a due and
/// an overdue report, and a vessel dragging its anchor.
/// </summary>
internal sealed class FakeShoreWatch : IShoreWatch
{
    public static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    public static readonly TargetId Alpha = TargetId.ForMmsi(235000001);
    public static readonly TargetId Bravo = TargetId.ForMmsi(235000002);
    public static readonly TargetId Tug = TargetId.ForMmsi(235000003);

    private readonly List<WatchArea> _areas = [];
    private readonly List<ReportItem> _reports = [];
    private int _next = 2;

    public FakeShoreWatch()
    {
        var sector = new WatchSector("sector-1", "North", [new GeoPosition(50.05, -1.0), new GeoPosition(50.05, -0.9), new GeoPosition(50.1, -0.9), new GeoPosition(50.1, -1.0)]);
        var line = new ReportingLine("line-1", "Calling-in point 1", [new GeoPosition(50.05, -1.0), new GeoPosition(50.05, -0.9)])
        {
            Directions = [Angle.FromDegrees(0)],
            TrafficFlow = TrafficFlow.Inbound,
            CommunicationChannels = ["VHF 12"],
            CallSign = "Harbour VTS",
            Source = new WatchFeatureLink("chart-1", "42", "RadioCallingInPoint"),
        };
        Harbour = new WatchArea("area-1", "Harbour", [new GeoPosition(50.0, -1.0), new GeoPosition(50.0, -0.9), new GeoPosition(50.1, -0.9), new GeoPosition(50.1, -1.0)])
        {
            Limits = WatchLimits.Harbour,
            Sectors = [sector],
            ReportingLines = [line],
            Source = new WatchFeatureLink("chart-1", "7", "VesselTrafficServiceArea"),
        };
        _areas.Add(Harbour);

        _reports.Add(Report("report-1", Alpha, "ALPHA", Now.AddMinutes(-2), ReportItemState.Due, sector));
        _reports.Add(Report("report-2", Bravo, null, Now.AddMinutes(-9), ReportItemState.Overdue, sector));
    }

    public WatchArea Harbour { get; }

    public List<(string? DatasetId, string FeatureId, string? FeatureType, WatchLimitsPreset? Limits)> Watched { get; } = [];

    public IReadOnlyList<GeoPosition>? LastRing { get; private set; }

    public ShoreWatchSnapshot Read()
    {
        var sector = Harbour.Sectors[0];
        return new ShoreWatchSnapshot
        {
            Time = Now,
            IsWatching = true,
            Areas = new WatchAreaSet(_areas),
            MySectors = new WatchSectorSelection([new WatchSectorKey(Harbour.Id, sector.Id)]),
            Encounters =
            [
                Encounter(new TargetPair(Alpha, Bravo), new WatchLocation(Harbour, sector), AreaEncounterQuiet.None, EncounterAlertState.Alerting),
                Encounter(new TargetPair(Alpha, Tug), new WatchLocation(Harbour, null), AreaEncounterQuiet.ServiceCraft, EncounterAlertState.Clear),
            ],
            IgnoredPairs = [new IgnoredPair(new TargetPair(Bravo, Tug), Harbour.Id, Now.AddMinutes(10))],
            Reports = [.. _reports],
            Anchored =
            [
                new AnchoredVessel
                {
                    Report = new AnchorWatchVessel(new ReportingVessel(Bravo) { Name = "BRAVO" }, new GeoPosition(50.071, -0.95), Now),
                    Locations = [new WatchLocation(Harbour, sector)],
                    AnchorPosition = new GeoPosition(50.07, -0.95),
                    AnchoredAt = Now.AddHours(-3),
                    SwingRadius = Length.FromMetres(80),
                    DistanceFromAnchor = Length.FromMetres(111),
                    DraggingSince = Now.AddMinutes(-4),
                },
            ],
            VesselNames = new Dictionary<TargetId, string> { [Alpha] = "ALPHA", [Bravo] = "BRAVO" },
        };
    }

    public Task<WatchAreaMade> WatchFeatureAsync(string? datasetId, string featureId, string? featureType, WatchLimitsPreset? limits, CancellationToken ct = default)
    {
        Watched.Add((datasetId, featureId, featureType, limits));
        if (featureId == "7")
            return Task.FromResult(new WatchAreaMade(Harbour));
        if (featureId != "8")
            return Task.FromResult(new WatchAreaMade(null));
        var area = new WatchArea($"area-{_next++}", "Anchorage A", [new GeoPosition(50.2, -1.0), new GeoPosition(50.2, -0.9), new GeoPosition(50.3, -0.9)])
        {
            Limits = WatchLimits.FromPreset(limits ?? WatchLimitsPreset.Standard),
            Source = new WatchFeatureLink(datasetId ?? "chart-1", featureId, featureType ?? "AnchorageArea"),
        };
        _areas.Add(area);
        return Task.FromResult(new WatchAreaMade(area));
    }

    public Task<WatchAreaMade> AddAreaAsync(string? name, IReadOnlyList<GeoPosition> ring, WatchLimitsPreset? limits, CancellationToken ct = default)
    {
        LastRing = ring;
        var area = new WatchArea($"area-{_next++}", name ?? "Watch area 2", ring)
        {
            Limits = WatchLimits.FromPreset(limits ?? WatchLimitsPreset.Coastal),
        };
        _areas.Add(area);
        return Task.FromResult(new WatchAreaMade(area));
    }

    public Task<ReportItem?> AnswerReportAsync(string itemId, ReportAnswer answer, CancellationToken ct = default)
    {
        var index = _reports.FindIndex(r => r.Id == itemId);
        if (index < 0)
            return Task.FromResult<ReportItem?>(null);
        _reports[index] = _reports[index] with
        {
            State = answer == ReportAnswer.Reported ? ReportItemState.Reported : ReportItemState.NotRequired,
            AnsweredAt = Now,
        };
        return Task.FromResult<ReportItem?>(_reports[index]);
    }

    private ReportItem Report(string id, TargetId vessel, string? name, DateTimeOffset crossedAt, ReportItemState state, WatchSector sector) => new()
    {
        Id = id,
        Vessel = new ReportingVessel(vessel) { Name = name },
        Area = Harbour,
        Line = Harbour.ReportingLines[0],
        CrossedAt = crossedAt,
        Position = new GeoPosition(50.05, -0.95),
        Course = Angle.FromDegrees(5),
        From = LineSide.Right,
        Sector = sector,
        State = state,
    };

    private static AreaEncounter Encounter(TargetPair pair, WatchLocation location, AreaEncounterQuiet quiet, EncounterAlertState state) => new()
    {
        Pair = pair,
        Location = location,
        ClosestApproachPosition = new GeoPosition(50.06, -0.95),
        Assessment = new EncounterAssessment
        {
            ReferenceId = pair.First,
            TargetId = pair.Second,
            EvaluatedAt = Now,
            CurrentRange = Length.FromMetres(1200),
            TrueBearing = Angle.FromDegrees(90),
            Cpa = Length.FromMetres(150),
            Tcpa = TimeSpan.FromMinutes(4),
            IsApproaching = true,
            ReferencePositionAtCpa = new GeoPosition(50.06, -0.951),
            TargetPositionAtCpa = new GeoPosition(50.06, -0.949),
            ColregsKind = ColregsEncounterKind.HeadOn,
            IsDangerous = true,
        },
        State = state,
        TriggeredAt = state == EncounterAlertState.Alerting ? Now.AddMinutes(-1) : null,
        Quiet = quiet,
    };
}

/// <summary>Vessel tags kept in memory, as a host keeps them.</summary>
internal sealed class FakeVesselTagging : IVesselTagging
{
    private readonly List<VesselTagInfo> _tags =
    [
        new("dg", "Dangerous cargo", false),
        new("watch", "Watch", false),
        new("pilot", "Pilot required", false),
    ];

    private readonly Dictionary<uint, VesselTagEntryInfo> _entries = [];

    public IReadOnlyList<VesselTagInfo> Tags => [.. _tags];

    public VesselTagEntryInfo? Find(uint mmsi) => _entries.GetValueOrDefault(mmsi);

    public Task<VesselTagEntryInfo?> SetAsync(uint mmsi, VesselTagChange change, CancellationToken ct = default)
    {
        var tags = change.TagIds.Select(id => _tags.Single(t => t.Id == id)).ToList();
        foreach (var name in change.NewTagNames)
        {
            var made = new VesselTagInfo($"custom:{_tags.Count}", name, true);
            _tags.Add(made);
            tags.Add(made);
        }

        if (tags.Count == 0 && change.Note is null)
        {
            _entries.Remove(mmsi);
            return Task.FromResult<VesselTagEntryInfo?>(null);
        }

        var entry = new VesselTagEntryInfo(mmsi, tags, change.Note, change.Expiry, change.Expiry == VesselTagLifetime.Never ? null : FakeShoreWatch.Now.AddHours(12));
        _entries[mmsi] = entry;
        return Task.FromResult<VesselTagEntryInfo?>(entry);
    }
}
