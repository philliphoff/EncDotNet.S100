using System.Globalization;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Services.Voyages;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary><see cref="FleetAlertText"/>: an alert's sentence from its facts, not from the monitor's English.</summary>
public sealed class FleetAlertTextTests : IDisposable
{
    private const string Monitor = "The monitor's English";
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public FleetAlertTextTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    public static TheoryData<FleetAlert, string> Alerts => new()
    {
        { Alert(FleetAlertKind.VesselSilent, silence: TimeSpan.FromMinutes(130)), "PETREL silent for 2 h 10 min" },
        { Alert(FleetAlertKind.VesselSilent), "PETREL stopped reporting" },
        { Alert(FleetAlertKind.DraftDiscrepancy, draft: 1.7), "PETREL: AIS draft differs from the profile by +1.7 m" },
        { Alert(FleetAlertKind.DraftDiscrepancy, draft: -0.5), "PETREL: AIS draft differs from the profile by −0.5 m" },
        { Alert(FleetAlertKind.DraftDiscrepancy), "PETREL: AIS draft differs from the profile" },
        { Alert(FleetAlertKind.MmsiRebound, oldMmsi: 200418306, newMmsi: 366100100), "PETREL changed MMSI from 200 418 306 to 366 100 100" },
        { Alert(FleetAlertKind.MmsiRebound, newMmsi: 366100100), "PETREL now uses MMSI 366 100 100" },
        { Alert(FleetAlertKind.VoyageDiverted, offMiles: -6.2), "PETREL diverted from Bay run, off track 6.2 NM port" },
        { Alert(FleetAlertKind.VoyageOffTrack, offMiles: 0.4), "PETREL on Bay run is off track 0.4 NM stbd" },
        { Alert(FleetAlertKind.VoyageSignalLost, silence: TimeSpan.FromMinutes(25)), "Signal lost for PETREL on Bay run, 25 min ago" },
        { Alert(FleetAlertKind.VoyageSignalLost), "Signal lost for PETREL on Bay run" },
        { Alert(FleetAlertKind.VoyageArrived), "PETREL arrived on Bay run" },
        { Alert(FleetAlertKind.VoyageArrived, route: null), "PETREL arrived on assigned route" },
        { Alert(FleetAlertKind.VoyageDelayed, late: TimeSpan.FromMinutes(80)), "PETREL delayed 1 h 20 min on Bay run" },
        { Alert(FleetAlertKind.VoyageDelayed), "PETREL delayed on Bay run" },
        // The viewer wrote these itself.
        { Alert(FleetAlertKind.VoyageRiskAdded), Monitor },
        { Alert(FleetAlertKind.VoyageRiskWorsened), Monitor },
        { Alert(FleetAlertKind.UkcBreach, observedUkc: 0.4, requiredUkc: 1.0), "PETREL: UKC 0.4 m (req 1.0 m)" },
        { Alert(FleetAlertKind.UkcBreach, observedUkc: -0.2, requiredUkc: 1.2, ttr: TimeSpan.FromSeconds(130), depthBasis: "charted_only"), "PETREL: UKC -0.2 m (req 1.2 m) in 2m 10s · Charted only" },
        { Alert(FleetAlertKind.UkcBreach), "PETREL: under-keel clearance below required margin" },
        { Alert(FleetAlertKind.GroundingAhead, ttr: TimeSpan.FromSeconds(95), depthBasis: "datum_unverified"), "PETREL: grounding hazard ahead in 1m 35s · Datum unverified" },
        { Alert(FleetAlertKind.GroundingAhead), "PETREL: grounding hazard ahead" },
    };

    [Theory]
    [MemberData(nameof(Alerts), DisableDiscoveryEnumeration = true)]
    public void Summary_SaysWhatHappened(FleetAlert alert, string expected) =>
        Assert.Equal(expected, FleetAlertText.Summary(alert));

    private static FleetAlert Alert(
        FleetAlertKind kind,
        TimeSpan? silence = null,
        double? draft = null,
        uint? oldMmsi = null,
        uint? newMmsi = null,
        double? offMiles = null,
        TimeSpan? late = null,
        string? route = "Bay run",
        double? observedUkc = null,
        double? requiredUkc = null,
        TimeSpan? ttr = null,
        string? depthBasis = null) => new()
        {
            AlertId = "a",
            VesselKey = VesselKey.ForMmsi(366100100),
            VesselName = "PETREL",
            Kind = kind,
            Severity = FleetAlertSeverity.Warning,
            State = FleetAlertState.New,
            Title = Monitor,
            Summary = Monitor,
            SilenceDuration = silence,
            DraftDiscrepancy = draft is { } d ? Depth.FromMetres(d) : null,
            PreviousMmsi = oldMmsi,
            NewMmsi = newMmsi,
            CrossTrackError = offMiles is { } off ? Length.FromNauticalMiles(off) : null,
            ScheduleVariance = late,
            RouteName = route,
            ObservedUkc = observedUkc is { } obs ? Length.FromMetres(obs) : null,
            RequiredUkc = requiredUkc is { } req ? Depth.FromMetres(req) : null,
            TimeToReach = ttr,
            DepthBasis = depthBasis,
            RaisedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
}
