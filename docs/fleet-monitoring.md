# Fleet and voyage monitoring

EncDotNet.S100 monitors managed fleets of vessels across live AIS feeds,
planned voyages and changing chart, warning and weather conditions. The core
types live in `EncDotNet.S100.Tracking`, with route-risk helpers in
`EncDotNet.S100.Navigation` and `EncDotNet.S100.Datasets.Pipelines`, and
out-of-process gRPC integration in `EncDotNet.S100.Addins.Fleet` and
`EncDotNet.S100.Addins.Sdk.Fleet`.

- `FleetMonitor`, `FleetDefinition`, `VesselProfile`, `ImoNumber`, `VesselKey`
  and `IVesselLastKnownStore` (`EncDotNet.S100.Tracking.Fleet`) track named
  fleets against a `TargetTracker` with IMO-primary identity, live MMSI
  auto-binding and reflagging, last-known position persistence and draft
  discrepancy checks.
- `VoyageMonitor`, `VoyageAssignment`, `VoyageLeg`, `VoyageAssessment` and
  `VoyageThresholds` (`EncDotNet.S100.Tracking.Voyage`) track each vessel's
  progress along an assigned route, with Schmitt-trigger off-track and
  diversion hysteresis, live ETA and schedule variance.
- `VoyageRiskEvaluator` (`EncDotNet.S100.Navigation`) and `FleetPassages`
  (`EncDotNet.S100.Datasets.Pipelines.Navigation`) slice the remaining passage
  from a vessel's position, apply the vessel's draft and weather limits, and
  diff consecutive checks for added, worsened and resolved findings.
- `FleetAlertMonitor`, `FleetAlertOptions`, `FleetAlert` and `FleetAlertKind`
  (`EncDotNet.S100.Tracking.Fleet`) turn fleet presence, voyage adherence,
  risk changes and MMSI rebinds into deduplicated, acknowledgeable alerts.
- `AddinFleetFeed` (`EncDotNet.S100.Addins.Fleet`) synchronises read-only
  fleets and voyage routes from `fleet.provider.v1` add-ins or remote HTTPS
  endpoints, and `host.fleet.v1` lets add-ins read live fleet state from a
  host such as SoundCharts.

Fleet tracking, voyage adherence and underway risk checks are situational
awareness and planning aids for exploring data, not for navigation.

```mermaid
flowchart LR
  AIS["AIS feeds / TargetTracker"] --> FM[FleetMonitor]
  AIS --> VM[VoyageMonitor]
  LKS[IVesselLastKnownStore] <--> FM
  FP["fleet.provider.v1 / AddinFleetFeed"] --> FM
  FP --> VM
  FM --> FAM[FleetAlertMonitor]
  VM --> FAM
  VM --> VRE["FleetPassages + VoyageRiskEvaluator"]
  VRE --> FAM
  FAM --> Host["Your app / s100 / MCP / SoundCharts"]
  Host --> HF["host.fleet.v1 add-ins"]
```

## Install the packages

Reference the packages your application needs:

```bash
dotnet add package EncDotNet.S100.Tracking
```

Add these packages when you use the higher-level features:

- `EncDotNet.S100.Navigation` and `EncDotNet.S100.Datasets.Pipelines` for
  `VoyageRiskEvaluator` and `FleetPassages`.
- `EncDotNet.S100.DynamicSources.Ais` to connect live AIS feeds (see
  [AIS vessel tracking](ais-tracking.md)).
- `EncDotNet.S100.Addins.Fleet` and `EncDotNet.S100.Addins.Host` to consume
  local or remote `fleet.provider.v1` fleet providers.
- `EncDotNet.S100.Addins.Sdk` and `EncDotNet.S100.Addins.Sdk.Fleet` to write a
  .NET fleet provider add-in.

## Identify vessels by IMO number and durable key

A ship's Maritime Mobile Service Identity (MMSI) changes when the ship changes
flag state or transponder, whereas its 7-digit International Maritime
Organization (IMO) number stays with the hull for life. Fleet monitoring
therefore treats the IMO number as the primary identity and the MMSI as a
live binding.

- **`ImoNumber`** validates 7-digit IMO numbers against the IMO Resolution
  A.1117(30) check-digit rule (`ImoNumber.Parse`, `TryParse`, `TryCreate` and
  `IsValid`). `TryParse` accepts plain digits (`"9074729"`) as well as
  `"IMO9074729"` and `"IMO 9074729"`.
- **`VesselKey`** gives every fleet vessel a canonical string key:
  `imo:9074729` when an IMO number is known (`VesselKey.ForImo`), or a
  provisional `mmsi:366999111` key (`VesselKey.ForMmsi`) for vessels without
  an IMO number (such as Class B craft). `VesselKey.FromIdentity(imo, mmsi)`
  picks IMO first and falls back to MMSI.

### Live MMSI auto-binding and reflagging

You can register a vessel with only its IMO number and no MMSI. Feed decoded
AIS static messages (Type 5 or Type 24) to `FleetMonitor.IngestStaticMetadata`
as `VesselStaticMetadata`:

- When a static report's `Imo` matches an unbound vessel (`VesselBindingStatus.Unbound`),
  `FleetMonitor` binds the vessel to the report's MMSI (`VesselBindingStatus.Bound`)
  and raises `VesselBindingChanged` with `IsReflag == false`.
- When a static report's `Imo` matches a vessel already bound to a different
  MMSI, `FleetMonitor` rebinds it to the new MMSI (`VesselBindingStatus.Rebound`)
  and raises `VesselBindingChanged` with `IsReflag == true`, carrying
  `PreviousMmsi`, `NewMmsi` and `OccurredAt`.

Pass `fleetMonitor.GetPinnedTargetIds()` to `TargetTracker.SetPinnedTargets`
whenever your fleets or bindings change. Pinned targets transition to
`TargetLifecycleState.Silent` instead of expiring from the tracker when AIS
coverage drops, and retain longer track history (`TargetTrackerOptions.PinnedHistoryRetention`).

### Presence states and last-known persistence

When you pass an `IVesselLastKnownStore` to `FleetMonitor` (such as
`InMemoryVesselLastKnownStore`, or your own JSON or database implementation),
`FleetMonitor.Evaluate` records each observed fleet vessel's latest position,
course, speed, heading, source and bound MMSI. On subsequent evaluations —
including after an application restart — every vessel has one of four
`FleetVesselPresence` states:

| State | Meaning |
|---|---|
| `Live` | Actively reporting in `TargetTracker` (`TargetLifecycleState.Active`). |
| `Stale` | Overdue in `TargetTracker` (`Coasting` or `Lost`). |
| `Silent` | Currently silent in `TargetTracker`, or absent from the tracker with a stored fix in `IVesselLastKnownStore`. |
| `Unheard` | Not in `TargetTracker` and no stored fix in `IVesselLastKnownStore`. |

## Define fleets and vessel profiles

A `FleetDefinition` groups managed `VesselProfile` entries under a stable `Id`,
display `Name`, optional `ShortLabel` (for compact map marks and badges),
optional `ColourKey` and `IsReadOnly` flag. Register or replace fleets with
`FleetMonitor.AddOrUpdateFleet`, and remove them with `RemoveFleet`.

Each `VesselProfile` holds the vessel's identity and operational limits:

- **Identity:** `Key` (required), `Imo`, `BoundMmsi`, `Name` and `CallSign`.
- **Hull and clearances:** `Length`, `Beam`, `Draft`, `Squat`, `RequiredUkc`,
  `AirDraft` and `RequiredAirGap`.
- **Weather limits:** `MaxWindSpeed` and `MaxWaveHeight`.
- **Context:** `Notes` and `Metadata` (arbitrary string key/value pairs).

### Draft discrepancies

When both `VesselProfile.Draft` and an AIS static report's `Draught` are
available, `FleetMonitor.Evaluate` compares them. If their absolute difference
meets or exceeds `FleetMonitor.DraftDiscrepancyTolerance` (0.5 m by default),
`FleetMemberSnapshot.HasDraftDiscrepancy` is `true` and `DraftDiscrepancy`
gives the signed difference `ReportedDraught - Profile.Draft`.

### JSON and CSV manifests

`FleetManifestJson` and `FleetCsv` read and write portable fleet files:

- **`FleetManifestJson.Serialize` / `Deserialize`** uses a trim-safe,
  camelCase JSON schema (`schemaVersion: 1`) with metric SI units (metres and
  metres per second) and supports multiple fleets per file, preserving
  `metadata` and `isReadOnly`.
- **`FleetCsv.Serialize` / `Deserialize`** reads and writes RFC-4180 CSV
  tables for a single fleet, with case-insensitive headers in any order:
  `imo,mmsi,name,callSign,lengthM,beamM,draftM,squatM,requiredUkcM,airDraftM,requiredAirGapM,maxWindKn,maxWaveM,notes`.
  At least one of `imo` or `mmsi` must be present.

### Read-only externally synced fleets

Set `FleetDefinition.IsReadOnly = true` for fleets owned by an external system
(such as a `fleet.provider.v1` add-in). Hosts such as SoundCharts and the MCP
tools treat read-only fleets as externally managed: operators can view, filter
and monitor them, but local edits (`upsert_fleet`, `add_fleet_vessel`, rename
and delete) are rejected.

## Monitor voyages and underway passage risk

`VoyageMonitor` evaluates vessels against assigned routes (`VoyageAssignment`),
each built from ordered `VoyageLeg` entries (wrapping `EncounterRouteLeg`
geometry and cross-track limits with optional `PlannedSpeed`, `PlannedArrival`
and `Name`). Register an assignment with `VoyageMonitor.SetAssignment`, and
call `Evaluate(tracker, now)` periodically (for example every 5 seconds).

### Adherence states and Schmitt-trigger hysteresis

Each `VoyageAssessment` reports `Status` (`VoyageStatus`), `NearestLegIndex`,
`NearestPointOnRoute`, signed `CrossTrack` (positive starboard, negative port),
`ActiveCrossTrackLimit`, `DistanceToGo`, `TotalRouteDistance`,
`ProgressFraction`, `NextWaypointIndex`, `EstimatedNextWaypointTime`,
`EstimatedArrival`, `PlannedArrival`, `ScheduleVariance` (`EstimatedArrival -
PlannedArrival`), `IsScheduleDelayed` and `SilenceDuration`.

To prevent alert chatter at corridor edges, `VoyageMonitor` applies dwell
timers and Schmitt-trigger hysteresis configured via `VoyageThresholds`:

| Status | Default trigger (`VoyageThresholds.Default`) |
|---|---|
| `BeforeStart` | Vessel is within `StartRadius` (0.5 NM) of the departure waypoint and hasn't entered leg 0. |
| `OnTrack` | Inside the active leg's port/starboard cross-track limit (`DefaultCrossTrackLimit` = 0.25 NM when a leg omits it) and aligned with the leg bearing. Clears back from `OffTrack` or `Diverted` after `OffTrackClearDwell` (20 s) inside `OffTrackClearFactor` (85%) of the limit. |
| `OffTrack` | Continuously outside the active cross-track limit (or off leg course) for `OffTrackDwell` (30 s). |
| `Diverted` | Continuously beyond `DiversionCrossTrack` (2.0 NM) or heading more than `DiversionCourseDifference` (110°) off leg bearing while moving for `DiversionDwell` (2 min). |
| `Arrived` | Within `ArrivalRadius` (0.5 NM) of the final waypoint. |
| `SignalLost` | No accepted observation for `SignalLostAfter` (15 min), or target is `Lost`/`Silent` in `TargetTracker`. |

`IsScheduleDelayed` becomes `true` when `ScheduleVariance` meets or exceeds
`ScheduleSlipThreshold` (30 min by default), independently of track adherence.

### Underway passage risk with `FleetPassages` and `VoyageRiskEvaluator`

When you have a `PassagePlan` (loaded from RTZ or S-421) and `RouteCheckSources`,
`FleetPassages` and `VoyageRiskEvaluator` check only what lies ahead of each
vessel:

- `FleetPassages.LimitsOf(profile)` turns a `VesselProfile`'s draft, squat,
  required UKC, air draft, required air gap and weather limits into
  `PassageVesselOverrides` that fill in anything the route omits.
- `FleetPassages.ToAssignment(plan, vesselKey, voyageId, routeName)` builds a
  `VoyageAssignment` directly from a `PassagePlan`, preserving per-leg
  cross-track limits, speeds and planned ETAs.
- `FleetPassages.Remaining(plan, assessment, target, now, limits)` slices the
  plan from the vessel's current leg, position and actual speed over ground
  (or from the route start if unheard or `BeforeStart`, or `null` if `Arrived`),
  preserving full-route leg numbers via `PassagePlan.FirstLegIndex`.
- `VoyageRiskEvaluator` defaults to `VoyageRiskCheckKinds.Dynamic`
  (`AreaCheck`, `WarningCheck`, `ClearanceCheck` and `WeatherCheck`), skipping
  static `ChartCheck` sweeps during underway monitoring. `Evaluate` (or
  `EvaluateFromPosition`) returns a `VoyageRiskDelta` with `Added`, `Worsened`
  and `Resolved` findings matched stably across re-slices, plus
  `HasNewOrWorsenedRisks` and `VerdictWorsened`.

For how the individual route checks work, see
[How a route check works](how-a-route-check-works.md) and
[Route checks and under-keel clearance](route-checks.md).

## Raise proactive fleet and voyage alerts

`FleetAlertMonitor` combines `FleetMonitor.Evaluate` snapshots,
`VoyageMonitor.Evaluate` assessments, chart-neutral `FleetVoyageRiskInput`
risk changes and `FleetMonitor.VesselBindingChanged` events into an ordered,
immutable `FleetAlertSnapshot` (worst severity first, then newest first).

### High-signal defaults vs. opt-in alerts

`FleetAlertOptions.Default` enables six high-signal `FleetAlertKind` values
and leaves four noisier operational signals opt-in:

| `FleetAlertKind` | Enabled by default | Condition |
|---|---|---|
| `VoyageDiverted` | Yes | Vessel entered `VoyageStatus.Diverted`. |
| `VoyageOffTrack` | Yes | Vessel entered `VoyageStatus.OffTrack`. |
| `VoyageSignalLost` | Yes | Vessel on an active voyage entered `VoyageStatus.SignalLost`. |
| `VoyageRiskAdded` | Yes | New passage risk findings appeared at or above `MinimumRiskSeverity` (default `Warning`). |
| `VoyageRiskWorsened` | Yes | Existing passage risk findings worsened at or above `MinimumRiskSeverity`. |
| `MmsiRebound` | Yes | IMO-matched vessel rebound from one MMSI to another (`IsReflag == true`). |
| `VoyageDelayed` | No (opt-in) | Vessel ETA slipped past `VoyageThresholds.ScheduleSlipThreshold`. |
| `DraftDiscrepancy` | No (opt-in) | AIS static draught differs from `VesselProfile.Draft` by at least `DraftDiscrepancyTolerance`. |
| `VesselSilent` | No (opt-in) | Previously `Live` or `Stale` fleet vessel transitioned to `Silent` (for at least `SilenceThreshold`). |
| `VoyageArrived` | No (opt-in) | Vessel reached `VoyageStatus.Arrived`. |

### Noise hygiene and operator lifecycle

`FleetAlertMonitor` enforces four rules so operators aren't flooded:

- **No startup silence flood:** vessels already `Silent` when first observed
  (such as vessels restored from `IVesselLastKnownStore` on startup) never
  raise `VesselSilent`. Only a live-or-stale to silent transition does.
- **Deduplication and escalation:** repeated evaluations update an alert's
  details in place without resetting `FleetAlertState.Acknowledged` back to
  `FleetAlertState.New`. An acknowledged alert re-triggers as `New` only when
  it escalates: higher severity, unseen voyage risk finding keys, or a new
  reflag MMSI.
- **Auto-clear:** alerts clear automatically when their condition resolves or
  the vessel leaves the voyage or fleet.
- **Acknowledge, mute and dismiss:** call `Acknowledge(alertId, now)` or
  `AcknowledgeAll(now)` to quiet an alert until escalation; `Mute(alertId,
  now, duration)` (default `DefaultMuteDuration` = 1 hour) and `Unmute(alertId)`
  to silence an alert temporarily until `MutedUntil` expires; or
  `Dismiss(alertId)` to hide an alert until the condition clears and recurs or
  escalates.

## Track a fleet, voyage and alerts in C#

The example below wires `TargetTracker`, `FleetMonitor`, `VoyageMonitor` and
`FleetAlertMonitor` together, including IMO auto-binding and proactive alerts:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

var imo = ImoNumber.Parse("9074729");
var vesselKey = VesselKey.ForImo(imo);

var fleet = new FleetDefinition
{
    Id = "pacific-feeder",
    Name = "Pacific Feeder",
    ShortLabel = "PF",
    Vessels =
    [
        new VesselProfile
        {
            Key = vesselKey,
            Imo = imo,
            Name = "MV CASCADE TRADER",
            Length = Length.FromMetres(148.5),
            Beam = Length.FromMetres(23.2),
            Draft = Depth.FromMetres(8.4),
            RequiredUkc = Depth.FromMetres(1.5),
            MaxWindSpeed = Speed.FromKnots(35),
            MaxWaveHeight = Length.FromMetres(4.0),
        },
    ],
};

var tracker = new TargetTracker();
var lastKnown = new InMemoryVesselLastKnownStore();
var fleetMonitor = new FleetMonitor(lastKnown);
var voyageMonitor = new VoyageMonitor();
var alertMonitor = new FleetAlertMonitor();

fleetMonitor.AddOrUpdateFleet(fleet);

// Forward reflag events (MMSI changes on an IMO-matched vessel) to the alert monitor.
fleetMonitor.VesselBindingChanged += (_, change) =>
{
    tracker.SetPinnedTargets(fleetMonitor.GetPinnedTargetIds());
    alertMonitor.RecordBindingChange(change, vesselName: "MV CASCADE TRADER", fleetIds: [fleet.Id]);
};

var t0 = DateTimeOffset.UtcNow;

// 1. An AIS Type 5 static report binds IMO 9074729 to MMSI 366999111 automatically.
fleetMonitor.IngestStaticMetadata(new VesselStaticMetadata
{
    Mmsi = 366999111,
    Imo = imo,
    Name = "MV CASCADE TRADER",
    Draught = Depth.FromMetres(8.5),
    ObservedAt = t0,
});

// 2. Assign a planned voyage with cross-track limits and planned speed.
var leg = new VoyageLeg(
    new EncounterRouteLeg
    {
        Start = new GeoPosition(47.6062, -122.3425),
        End = new GeoPosition(47.8200, -122.4950),
        PortLimit = Length.FromMetres(250),
        StarboardLimit = Length.FromMetres(250),
    },
    plannedSpeed: Speed.FromKnots(13.5),
    name: "Admiralty Inlet");

voyageMonitor.SetAssignment(new VoyageAssignment(
    vesselKey,
    voyageId: "sea-ptw",
    legs: [leg],
    routeName: "Seattle to Point No Point",
    boundTargetId: TargetId.ForMmsi(366999111),
    departure: t0));

// 3. Ingest a live AIS position report.
tracker.Ingest(new TargetObservation
{
    Id = TargetId.ForMmsi(366999111),
    SourceId = "vhf-local",
    Timestamp = t0.AddMinutes(5),
    Position = new GeoPosition(47.6240, -122.3600),
    CourseOverGround = Angle.FromDegrees(335),
    SpeedOverGround = Speed.FromKnots(13.2),
});

// 4. Evaluate fleet presence, voyage adherence and proactive alerts.
var now = t0.AddMinutes(5);
var fleetSnapshots = fleetMonitor.Evaluate(tracker, now);
var voyageAssessments = voyageMonitor.Evaluate(tracker, now);
var alerts = alertMonitor.Evaluate(now, fleetSnapshots, voyageAssessments);

foreach (var member in fleetSnapshots[0].Members)
{
    Console.WriteLine($"{member.Profile.Name}: {member.Presence} (MMSI {member.BoundMmsi})");
}

foreach (var v in voyageAssessments)
{
    Console.WriteLine($"{v.RouteName}: {v.Status}, XTD={v.CrossTrack.TotalMetres:0} m, DTG={v.DistanceToGo.TotalNauticalMiles:0.0} NM");
}

foreach (var alert in alerts.Alerts)
{
    Console.WriteLine($"[{alert.Severity}] {alert.Title}: {alert.Summary}");
}
```

To check dynamic passage risks on the rest of a vessel's `PassagePlan` and
pass new or worsened findings into `FleetAlertMonitor`:

```csharp
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking.Fleet;

var evaluator = new VoyageRiskEvaluator(routeCheckSources);
RouteCheckReport? previousReport = null;

var limits = FleetPassages.LimitsOf(vesselProfile);
var remaining = FleetPassages.Remaining(passagePlan, voyageAssessment, member.TrackedTarget, now, limits);
if (remaining is not null)
{
    var delta = evaluator.Evaluate(remaining, new RouteCheckSettings { At = now }, previousReport);
    previousReport = delta.CurrentReport;

    if (delta.HasNewOrWorsenedRisks)
    {
        var riskInput = new FleetVoyageRiskInput
        {
            VesselKey = vesselProfile.Key,
            EvaluatedAt = now,
            RouteId = voyageAssessment.VoyageId,
            RouteName = voyageAssessment.RouteName,
            AddedFindingKeys = [.. delta.Added.Select(f => f.Id)],
            WorsenedFindingKeys = [.. delta.Worsened.Select(w => w.Current.Id)],
            WorstSeverity = delta.CurrentVerdict.Kind == RouteCheckVerdictKind.MustReview
                ? FleetAlertSeverity.Critical
                : FleetAlertSeverity.Warning,
        };
        alertMonitor.Evaluate(now, fleetSnapshots, voyageAssessments, [riskInput]);
    }
}
```

## Synchronise external fleets and connect add-ins

Fleet monitoring connects to external fleet management systems and downstream
alerting tools through two gRPC contracts in `EncDotNet.S100.Addins.Protocol`.

### Receive fleets from `fleet.provider.v1`

A `fleet.provider.v1` add-in or remote HTTPS endpoint pushes full snapshots
(`is_full_snapshot = true`) and incremental updates (`is_full_snapshot = false`)
of managed `FleetDefinition` entries and optional planned voyage routes
(structured waypoints, RTZ XML or S-421 payloads).

- **In a host app:** use `AddinFleetFeed` in
  [`EncDotNet.S100.Addins.Fleet`](../src/EncDotNet.S100.Addins.Fleet/README.md)
  via `AddinFleetFeed.ForAddin` (for a local add-in managed by
  `AddinHostManager`) or `AddinFleetFeed.ForEndpoint` (for a remote HTTPS
  endpoint). Subscribe to `Changed`, read `Snapshot.Fleets` and
  `Snapshot.Voyages` (converting structured waypoints with
  `AddinFleetVoyage.TryToVoyageAssignment`), and request on-demand syncs with
  `RequestRefreshAsync`. If the provider disconnects, `AddinFleetFeed` keeps
  its last synchronised fleets while retrying with exponential backoff.
- **In a .NET add-in:** reference
  [`EncDotNet.S100.Addins.Sdk.Fleet`](../src/EncDotNet.S100.Addins.Sdk.Fleet/README.md),
  subclass `FleetProvider<TOptions>`, and call `builder.AddFleetProvider<T>()`.
  Scaffold a starter project with `dotnet new s100-addin --capability fleet`.
  See
  [`tools/EncDotNet.S100.Addins.Fleet.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.Fleet.Sample)
  and [Create an add-in](create-an-addin.md#serve-the-fleet-capability).

### Read fleet state from add-ins via `host.fleet.v1`

An add-in can read SoundCharts' managed fleets, vessel presence and
kinematics, assigned voyage adherence and passage risk, and active fleet
alerts through the `host.fleet.v1` host service.

- Declare the permission with `builder.UseHostServices(services => services.Fleet())`
  and read snapshots or live updates through `IHostContext.Fleet`
  (`GetAsync` and `WatchAsync`).
- Combine `host.fleet.v1` with `alerts.provider.v1` to raise custom bridge
  alerts in SoundCharts or forward JSON webhook payloads to external dispatch
  systems. See
  [`tools/EncDotNet.S100.Addins.FleetWatch.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.FleetWatch.Sample)
  for a complete example.

## Use fleet monitoring from `s100`, MCP and SoundCharts

- **`s100` CLI:** run [`s100 fleet status`](cli.md#fleet-status) to listen to
  AIS and report every vessel of a JSON or CSV fleet (heard or not), and
  [`s100 fleet check`](cli.md#fleet-check) to check what lies ahead of each
  vessel on its route for reports or CI. Use
  [`s100 addin probe --capability fleet`](cli.md#addin-probe) to inspect a
  `fleet.provider.v1` add-in or endpoint.
- **MCP server:** use the [Fleet tools](mcp-server.md#fleet-tools)
  (`list_fleets`, `upsert_fleet`, `add_fleet_vessel`, `get_fleet_status`,
  `assign_voyage`, `get_voyage_status`, `check_fleet_risks`, `get_fleet_alerts`
  and `acknowledge_fleet_alert`) in SoundCharts or `s100 mcp serve` (with
  `--fleet`, `--fleet-source` and `--fleet-routes`).
- **SoundCharts:** open the **Vessels** panel to create, import, export and
  scope fleets ([Manage fleets](../src/EncDotNet.S100.Viewer/README.md#manage-fleets)),
  assign routes and inspect underway passage risks
  ([Assign a route to a fleet vessel](../src/EncDotNet.S100.Viewer/README.md#assign-a-route-to-a-fleet-vessel)),
  configure proactive notifications in **Settings** > **Vessels** > **Fleet
  alerts** ([Fleet alerts](../src/EncDotNet.S100.Viewer/README.md#fleet-alerts)),
  and connect local add-ins or remote HTTPS providers in **Fleet sources…**
  ([External fleet sources](../src/EncDotNet.S100.Viewer/README.md#external-fleet-sources)).

## See also

- [AIS vessel tracking](ais-tracking.md): live AIS drivers, multi-source
  target tracking, dead reckoning and CPA/TCPA encounters.
- [Add-ins](addins.md) and [Add-in protocol](addin-protocol.md): how
  `fleet.provider.v1` and `host.fleet.v1` are discovered, reviewed and served.
- [`EncDotNet.S100.Tracking` README](../src/EncDotNet.S100.Tracking/README.md)
- [`EncDotNet.S100.Addins.Fleet` README](../src/EncDotNet.S100.Addins.Fleet/README.md)
- [`EncDotNet.S100.Addins.Sdk.Fleet` README](../src/EncDotNet.S100.Addins.Sdk.Fleet/README.md)
