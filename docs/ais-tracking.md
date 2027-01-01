# AIS vessel tracking

EncDotNet.S100 tracks live AIS vessels through three cooperating layers:

- `EncDotNet.S100.DynamicSources.Ais` turns decoded AIS messages
  (`IAisMessageSource`) into `DynamicFeature` targets. Use
  `AisDynamicFeatureSource` for a single feed, or `AggregatedAisFeatureSource`
  to fuse multiple prioritized feeds with past-track trails, dead reckoning and
  own-ship encounter analysis. It also includes `NmeaAisMessageSource` and
  `NmeaAisDecoder` for local `!AIVDM`/`!AIVDO` NMEA 0183 streams.
- `EncDotNet.S100.Tracking` provides the source-agnostic tracking engine behind
  `AggregatedAisFeatureSource`: plausibility gating, multi-source priority
  fusion, gap-segmented past-track history, WGS-84 dead reckoning, adaptive
  lifecycle states, and encounter analysis (CPA/TCPA, BCR/TBCR, COLREGs
  classification, planned-route encounters and alert hysteresis).
- Driver and add-in packages supply wire protocols behind `IAisMessageSource`:
  `EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters` for the
  [Open Waters](https://openwaters.io/ais/) stream, which needs no key,
  `EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo` for
  [aisstream.io](https://aisstream.io) and services that speak its protocol,
  and `EncDotNet.S100.Addins.Ais` (`GrpcAisMessageSource`) for out-of-process
  or remote gRPC AIS add-ins.

AIS targets and encounter assessments are a situational awareness aid for
exploring data, not for navigation or collision avoidance.

```mermaid
flowchart LR
  W0[Open Waters WebSocket] --> D0[OpenWatersMessageSource]
  W1[aisstream.io-protocol WebSocket] --> D1[AisStreamIoMessageSource]
  W2[Local VHF / TCP / UDP / log] --> D2[NmeaAisMessageSource]
  W3[Out-of-proc or remote gRPC add-in] --> D3[GrpcAisMessageSource]
  D0 & D1 & D2 & D3 --> S[AisDynamicFeatureSource or AggregatedAisFeatureSource]
  T[EncDotNet.S100.Tracking] --> S
  S --> P[DynamicSourceProcessor + VesselPortrayal.Ais]
  P --> H[Your app / PNG / Mapsui / s100 / SoundCharts]
```

## Install the packages

For single-feed or multi-feed AIS tracking with an internet feed and local
NMEA streams:

```bash
dotnet add package EncDotNet.S100.DynamicSources.Ais
dotnet add package EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters
```

For aisstream.io, or another service that speaks its protocol, add
`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo` instead.

`EncDotNet.S100.DynamicSources.Ais` pulls in `EncDotNet.S100.Tracking` and
`EncDotNet.S100.Nmea`. Add these packages when you need them:

- `EncDotNet.S100.Tracking` on its own for source-agnostic target tracking,
  dead reckoning and CPA/TCPA analysis without AIS or UI dependencies.
- `EncDotNet.S100.Addins.Ais` and `EncDotNet.S100.Addins.Host` to host local
  or remote gRPC AIS add-ins.
- `EncDotNet.S100` (which includes `EncDotNet.S100.Datasets.Pipelines` and
  `EncDotNet.S100.Portrayals`) to portray and render AIS targets over charts,
  and `EncDotNet.S100.Renderers.Mapsui` for interactive maps.

## Stream live vessels from one source

Create a driver, pass it to `AisDynamicFeatureSource`, subscribe to `Changed`,
and call `Sweep` on your own timer to drop targets that stop reporting. The
[AIS sample](../samples/EncDotNet.S100.Samples.Ais/README.md) runs this
pattern from the command line.

```csharp
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.Pipelines;

var driver = new OpenWatersMessageSource(
    new OpenWatersOptions(),
    () => new ClientWebSocketTextTransport());

// The Oslofjord. Without a token, Open Waters serves up to 100 square degrees.
var area = new BoundingBox(
    southLatitude: 58.5,
    westLongitude: 9.5,
    northLatitude: 60.0,
    eastLongitude: 11.0);

await using var ais = new AisDynamicFeatureSource(
    id: "ais",
    messageSource: driver,
    request: new AisSubscriptionRequest { Areas = [area] });

ais.Changed += (_, change) =>
{
    var byId = ais.CurrentFeatures.ToDictionary(f => f.Id);
    foreach (var id in change.ChangedIds)
    {
        if (change.Kind == DynamicSourceChangeKind.Removed)
        {
            Console.WriteLine($"- {id}");
        }
        else if (byId.TryGetValue(id, out var vessel))
        {
            var pos = vessel.Coordinates[0];
            var name = vessel.Attributes.TryGetValue("vesselName", out var n) ? n : "(unnamed)";
            var sog = vessel.Motion?.SpeedOverGround?.TotalKnots;
            var cog = vessel.Motion?.CourseOverGround?.TotalDegrees;
            Console.WriteLine($"{id} {name} [{vessel.Kind}] {pos.Latitude:F4},{pos.Longitude:F4} SOG={sog:0.0} kn COG={cog:0}°");
        }
    }
};

using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
using var sweepTimer = new PeriodicTimer(TimeSpan.FromSeconds(1));
while (await sweepTimer.WaitForNextTickAsync(cts.Token))
{
    ais.Sweep(DateTimeOffset.UtcNow);
}
```

Show `OpenWatersMessageSource.Attribution` wherever you show its targets.
To use aisstream.io, or another service that speaks its protocol, swap the
driver for `AisStreamIoMessageSource`:

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;

var driver = new AisStreamIoMessageSource(
    new AisStreamIoOptions { ApiKey = apiKey },
    () => new ClientWebSocketTextTransport());
```

To read from a local VHF receiver, UDP/TCP multiplexer or recorded NMEA log
instead of an internet feed, swap the driver for `NmeaAisMessageSource`:

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Nmea;

var input = NmeaInput.Parse("udp:10110")
    ?? throw new InvalidOperationException("Invalid NMEA input.");
var driver = new NmeaAisMessageSource(input);
```

- `CurrentFeatures` is a thread-safe snapshot.
- `Changed` fires on the thread that delivered the AIS event (or the thread
  that called `Sweep`). Marshal to a UI thread if your handler updates UI
  state.

## Fuse multiple AIS feeds with tracking and CPA/TCPA

When you combine feeds (for example a local VHF receiver and an internet feed), or
want past-track trails, dead reckoning and own-ship collision-avoidance
analysis, use `AggregatedAisFeatureSource`:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

var vhf = new NmeaAisMessageSource(NmeaInput.Parse("udp:10110")!);
var web = new OpenWatersMessageSource(
    new OpenWatersOptions(),
    () => new ClientWebSocketTextTransport());

var area = new BoundingBox(58.5, 9.5, 60.0, 11.0);

await using var aggregated = new AggregatedAisFeatureSource(
    id: "ais",
    providers:
    [
        new AisProviderEntry
        {
            ProviderId = "vhf-local",
            MessageSource = vhf,
            Priority = 100,
            AreaUse = AisAreaUse.Ignore, // local antenna only hears its surroundings
        },
        new AisProviderEntry
        {
            ProviderId = "openwaters",
            MessageSource = web,
            Priority = 50,
            AreaUse = AisAreaUse.Required, // wait for an area before connecting
        },
    ],
    request: new AisSubscriptionRequest { Areas = [area] },
    trafficOptions: new AisTrafficOptions
    {
        Thresholds = EncounterThresholds.Coastal,
        PastTrackLength = TimeSpan.FromMinutes(15),
    });

// Update own ship to evaluate CPA/TCPA, BCR/TBCR and COLREGs encounters.
var ownShip = new EncounterParticipant
{
    Id = TargetId.OwnShip,
    Position = new GeoPosition(59.20, 10.50),
    CourseOverGround = Angle.FromDegrees(90),
    SpeedOverGround = Speed.FromKnots(10),
};
var encounters = aggregated.UpdateOwnShip(ownShip, DateTimeOffset.UtcNow);
foreach (var e in encounters.Where(x => x.IsDangerous))
{
    Console.WriteLine(
        $"{e.TargetId}: {e.ColregsKind}, CPA={e.Cpa.TotalNauticalMiles:0.00} NM in {e.Tcpa.TotalMinutes:0.0} min");
}

// Dead-reckon all tracked vessels 3 minutes ahead:
var predicted = aggregated.FeaturesAt(DateTimeOffset.UtcNow.AddMinutes(3));

// Monitor each provider's connection state and message rate:
foreach (var status in aggregated.ProviderStatuses)
{
    Console.WriteLine($"{status.ProviderId}: {status.Connection.State}, {status.MessagesLastMinute} msg/min");
}
```

You can also add or remove providers at runtime (`AddProvider`,
`RemoveProviderAsync`), change trust ranking on the fly
(`SetProviderPriority`), pin specific MMSIs regardless of the viewed area
(`UpdatePinnedMmsis`), exclude own vessel's MMSI from encounters
(`SetEncounterExclusions`) and adjust limits live via `TrafficOptions`.

`RemoveProviderAsync` takes a `forget` argument. Pass `true` for a simulated or
recorded provider, so that its vessels are removed at once. A vessel that another
provider also reports is removed too, because its track is a mix of both, and comes
back with that provider's next report. With `false`, its vessels stay until
they've been silent long enough to be dropped. `ForgetVessels` removes every
vessel and keeps the providers.

To find close approaches between vessels in an area, with no own ship, pass
`GetWatchVessels()` to an `AreaEncounterMonitor`
(`EncDotNet.S100.Tracking.Watch`). To find vessels crossing reporting lines,
pass each of `GetReportedVessels()` to `ReportingMonitor.Observe`: it gives
their last reported positions and times, not positions projected to now.

To watch vessels at anchor, pass the same vessels to `AnchorWatch.Update`
through `ReportedVessel.ToAnchorWatchVessel()`. See the
[Tracking README](../src/EncDotNet.S100.Tracking/README.md#example-anchor-watch).

## How AIS tracking works

The AIS stack separates wire decoding, target tracking, portrayal and hosting
so you can swap providers, combine multiple feeds or run headless without
rewriting target logic.

### Driver boundary and sentinel collapse

`AisDynamicFeatureSource` and `AggregatedAisFeatureSource` never parse NMEA
AIVDM sentences, WebSocket JSON or gRPC frames directly. An `IAisMessageSource`
driver decodes its wire format and raises two denormalised record families on
an `IAisSubscription`:

- `AisPositionReport`: folds Class A position reports (AIS message types 1, 2
  and 3) and Class B position reports (types 18 and 19) into one record with
  WGS-84 position, `CourseOverGround` (`Angle?`), `Heading` (`Angle?`),
  `SpeedOverGround` (`Speed?`), `NavigationStatus` (`AisNavigationStatus?`)
  and `RateOfTurnDegPerMin`.
- `AisStaticVoyageData`: folds Class A static and voyage data (type 5) and
  Class B static data (type 24 parts A and B) into one record with vessel
  name, call sign, IMO number, `ShipType`, `ShipTypeClass`, `Dimensions`
  (`AisDimensions`), `DraughtMetres`, `Destination` and `Eta`.
- `AisTargetLost` (optional): raised by drivers that receive an explicit
  disappearance signal. Services such as aisstream.io leave it silent and rely
  on `Sweep`.

`IAisMessageSource.Subscribe` returns the subscription idle: it connects and
raises events only once you call `IAisSubscription.Start()`. Attach the event
handlers first, so no report arrives before a handler is there to receive it.
`AisDynamicFeatureSource` and `AggregatedAisFeatureSource` do this for you.

Every `IAisSubscription` also exposes `ConnectionStatus` (`AisConnectionStatus`
with `AisConnectionState`, error message, its [error code](error-codes.md) in
`Failure`, and `RetryAt`) and `ConnectionStatusChanged`, so a host can distinguish a
quiet feed from an unreachable or misconfigured one.

Drivers collapse AIS wire "not available" sentinels (`511` heading, `360.0`
COG, `102.3` SOG and `-128` / `128` ROT) to `null` at the driver boundary, so
downstream code never checks for magic numbers.

### Per-MMSI feature projection and static-data merge

Position reports arrive every 2 seconds to 3 minutes, while static and voyage
records arrive every 6 minutes (ITU-R M.1371-5 §4.2.1). Both
`AisDynamicFeatureSource` and `AggregatedAisFeatureSource` cache the latest
`AisStaticVoyageData` per MMSI and merge it into every projected
`DynamicFeature`. `AggregatedAisFeatureSource` merges static metadata at field
granularity across providers so a feed missing dimensions or destination never
overwrites fields already supplied by another feed.

Each target's `DynamicFeature` has:

| Field | Value |
|---|---|
| `Id` | `ais:{mmsi}` (from `AisDynamicFeatureSource.FeatureIdForMmsi`), stable across updates. |
| `Kind` | `vessel.ais.{token}`, where `{token}` comes from `AisShipTypeClassExtensions.ToKindToken` (for example `vessel.ais.cargo`, `vessel.ais.tanker`, `vessel.ais.passenger`, `vessel.ais.unknown`). |
| `GeometryType` | `GeometryType.Point`, with one `GeoPosition` in `Coordinates`. |
| `Motion` | `DynamicMotion` carrying `CourseOverGround`, `Heading` and `SpeedOverGround`. |
| `VesselGeometry` | `DynamicVesselGeometry` built from `AisDimensions` when length and beam are positive: `LengthMetres` (`A + B`), `BeamMetres` (`C + D`), `BowOffsetMetres` (`A`) and `PortOffsetMetres` (`C`). `null` until dimensions arrive. |
| `Attributes` | Constants in `AisTargetAttributes`: `"mmsi"`, optional `"navigationStatus"`, `"rateOfTurnDegPerMin"`, `"vesselName"`, `"callSign"`, `"imoNumber"`, `"destination"`, `"eta"`, `"draughtMetres"`, `"shipType"` (raw `int` code from ITU-R M.1371-5 Table 53) and `"shipTypeClass"` (`AisShipTypeClass`). `AggregatedAisFeatureSource` adds tracking, encounter, past-track and provider-report attributes. |
| `LastUpdated` | UTC timestamp of the last position report. |

### Target tracking, dead reckoning and encounters

`AggregatedAisFeatureSource` delegates kinematic tracking to `TargetTracker`
in `EncDotNet.S100.Tracking`:

- **Plausibility and priority fusion.** Inbound fixes are checked for
  implausible jumps and deduplicated across providers within a configurable
  window, preferring higher-priority providers (for example local VHF over an
  internet aggregator).
- **Past-track history.** Accepted fixes are stored in gap-segmented,
  online-thinned `TrackSegment` lists (`TrackSample` points), bounded by
  `TargetTrackerOptions` and trimmed to `AisTrafficOptions.PastTrackLength`
  when projected.
- **WGS-84 dead reckoning (`TargetKinematics`).** `FeaturesAt(time)` projects
  targets forward using constant velocity or damped constant turn rate (CTRV)
  when rate of turn is active. A requested time up to one minute before now is
  drawn at now so a live map whose clock advances by the minute stays smooth.
- **Encounter analysis (`EncounterAnalyzer`, `EncounterAlertTracker`).**
  Evaluates closest point of approach (CPA/TCPA, refined along curved CTRV
  paths when turning), bow crossing range and time (BCR/TBCR), projected path
  intersection and COLREGs Rules 13–15 encounter classification (head-on,
  crossing give-way/stand-on, overtaking) against own ship or a planned route.
  `EncounterAlertTracker` applies Schmitt-trigger hysteresis and debounce so
  alerts don't chatter at threshold boundaries.

### Optimistic ship-type filtering and stale-target aging

When `AisSubscriptionRequest.ShipTypes` sets an allow-list, a vessel's first
position report often arrives before its type-5 or type-24 static record. Both
AIS sources admit the vessel optimistically while its class is unknown; once
`AisStaticVoyageData` arrives, any disallowed class is evicted with a
`Removed` event.

Neither `AisDynamicFeatureSource` nor `AggregatedAisFeatureSource` runs an
internal timer. Call `Sweep` on your own schedule (typically once per second).
`AisDynamicFeatureSource` drops targets older than `DefaultRetainWindow` (6
minutes — twice ITU-R M.1371-5 §4.2.1's 3-minute anchored interval).
`AggregatedAisFeatureSource` delegates aging to `TargetTracker.Sweep`, which
transitions targets through speed-aware `TargetLifecycleState` stages before
expiring them.

### Multi-area subscriptions, antimeridian splitting and deferred start

`AisSubscriptionRequest.Areas` accepts one or more WGS-84 `BoundingBox`es (for
example, the map viewport and a watch box around own ship). Any box that
crosses the antimeridian is split automatically by `AisArea`, so drivers only
see boxes within ±180° where west is less than east.

Pass `deferSubscription: true` when your host waits for a map viewport before
connecting:

- Before `Start()`, `UpdateAreas` records the boxes without opening a socket.
- `Start()` subscribes once with the recorded areas (`IsStarted` becomes
  `true`).
- After `Start()`, `UpdateAreas` forwards the new boxes to
  `IAisSubscription.TryUpdateAreas`. `AisStreamIoMessageSource` and
  `GrpcAisMessageSource` update in place and return `true`. Through
  `IAreaFilteredDynamicSource` / `IMultiAreaDynamicSource` (used by
  `DynamicSourceProcessor`), a driver returning `false` is automatically
  disposed and re-subscribed.

On `AggregatedAisFeatureSource`, each `AisProviderEntry.AreaUse` controls how
that provider handles the host's areas: `Filter` (pass the areas, or subscribe
worldwide when none are set), `Ignore` (always subscribe unfiltered, suited to
a local VHF antenna), or `Required` (don't connect until an area is supplied,
suited to a worldwide cloud feed). `S100Sources.AisStream` sets `Activation`
to `SourceActivation.BelowViewportSpan(50)` by default
(`AisFeedOptions.ActivationSpanDegrees`).

### Vessel portrayal and picking

`VesselPortrayal.Ais` (in `EncDotNet.S100.Portrayals.Application`) portrays
AIS `DynamicFeature` targets into S-100 Part 9 drawing instructions so they
render identically in headless PNGs and interactive Mapsui maps:

- **Course vector:** projects ahead at `SpeedOverGround` (6 minutes by
  default) with an arrowhead.
- **Solid or dashed:** the vector and hull outline are solid while a target is
  `Active`, and dashed when its position is an estimate: it is `Coasting` or
  `Lost`, or `FeaturesAt` was asked for a time more than a minute after now
  (`AisTargetAttributes.IsPrediction`).
- **Hull vs disc:** when `VesselGeometry` is present and the hull spans at
  least 22 pixels on screen (`VesselPortrayal.MinVesselPixels`), it draws the
  true-scale hull outline (tapered over the forward 30 % of length) and a
  consistent common reference point (CCRP) cross at the GPS antenna position;
  farther out, or without dimensions, it draws a disc. The switch uses the
  display scale denominator, so it happens at the same scale at every
  latitude.
- **Class colours:** tankers draw red, passenger vessels teal, high-speed
  craft purple, unknown ship type grey, and all other classes green.
- **Display plane:** both AIS sources set `Metadata.Plane =
  S98DisplayPlane.Vessels` (plane 75), placing vessels above chart layers.
- **Picking:** `DynamicSourceProcessor.GetFeatureInfo` (and
  `DynamicSourceProcessor.Describe`) builds a `VesselSection` carrying name,
  MMSI, COG, heading, SOG, length and beam for any feature with an MMSI or
  hull geometry.

## Filter and move the watched areas

`AisSubscriptionRequest` filters by areas, MMSI, ship-type class and message
family:

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines;

var request = new AisSubscriptionRequest
{
    Areas = [new BoundingBox(37.4, -123.0, 38.2, -122.0)],
    ShipTypes = [AisShipTypeClass.Cargo, AisShipTypeClass.Tanker, AisShipTypeClass.Passenger],
    Include = AisMessageKinds.PositionReports | AisMessageKinds.StaticVoyageData,
};

await using var ais = new AisDynamicFeatureSource("ais", driver, request, deferSubscription: true);
ais.Start();

// Later, when the user pans to a new area:
var moved = new BoundingBox(47.4, -122.7, 47.9, -122.2);
if (!ais.UpdateAreas([moved]))
{
    // The driver can't update in place; recreate the source for the new area.
}
```

Pass `Mmsis` to watch a specific list of vessels, or set `Include =
AisMessageKinds.PositionReports` when you only want positions without static
voyage records.

## Use standalone target tracking and route encounters

You can use `EncDotNet.S100.Tracking` directly — without AIS message types or
a map — to track arbitrary targets (AIS, radar, telemetry), dead-reckon them,
and check encounters against own ship or a planned route:

```csharp
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

var tracker = new TargetTracker(new TargetTrackerOptions
{
    SourcePriorities = new Dictionary<string, int>
    {
        ["vhf-local"] = 100,
        ["aisstream"] = 50,
    },
});

var t0 = DateTimeOffset.UtcNow;
tracker.Ingest(new TargetObservation
{
    Id = TargetId.ForMmsi(366999111),
    SourceId = "vhf-local",
    Timestamp = t0,
    Position = new GeoPosition(47.60, -122.40),
    CourseOverGround = Angle.FromDegrees(0),
    SpeedOverGround = Speed.FromKnots(12),
});

var ownShip = new EncounterParticipant
{
    Id = TargetId.OwnShip,
    Position = new GeoPosition(47.62, -122.42),
    CourseOverGround = Angle.FromDegrees(90),
    SpeedOverGround = Speed.FromKnots(10),
};

var projected = tracker.ProjectAll(t0);
var participants = projected.Select(p => EncounterParticipant.FromProjected(p));
var encounters = EncounterAnalyzer.EvaluateAgainstReference(
    ownShip,
    participants,
    t0,
    EncounterThresholds.Coastal);
```

See the [`EncDotNet.S100.Tracking` README](../src/EncDotNet.S100.Tracking/README.md)
for `TargetKinematics`, `EncounterAnalyzer.EvaluateAgainstRoute` and
`EncounterAlertTracker`.

## Monitor managed fleets and voyages

To track named fleets of vessels by IMO number across live AIS feeds — with
automatic MMSI binding and reflagging, persisted last-known positions, voyage
adherence, underway passage risk checks, proactive alerts and external fleet
sync add-ins — see [Fleet and voyage monitoring](fleet-monitoring.md).

## Render AIS targets over charts

Wrap `AisDynamicFeatureSource` or `AggregatedAisFeatureSource` with
`DynamicSourceProcessor` and `VesselPortrayal.Ais` to treat AIS targets as an
`IDatasetProcessor`. That gives you headless rendering, S-98 display-plane
ordering and feature picking through the same pipeline as file datasets:

```csharp
using EncDotNet.S100;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Application;

var area = new BoundingBox(59.85, 10.60, 59.95, 10.80);

var driver = new OpenWatersMessageSource(
    new OpenWatersOptions(),
    () => new ClientWebSocketTextTransport());

await using var ais = new AisDynamicFeatureSource(
    "ais",
    driver,
    new AisSubscriptionRequest { Areas = [area] });

// Wait briefly for initial position reports to arrive before capturing a frame.
await Task.Delay(TimeSpan.FromSeconds(5));

using var aisProcessor = new DynamicSourceProcessor(
    ais,
    VesselPortrayal.Ais,
    new SpecRef(SpecName.Ais, default));

using var chart = S100Dataset.Open("path/to/chart.000");
using var renderer = new PngS100DatasetRenderer();

byte[] png = await renderer.RenderAsync(
    layers: [new S100Layer { Dataset = chart }],
    overlays: [aisProcessor],
    options: new S100CompositeOptions
    {
        Viewport = new Viewport
        {
            MinLatitude = area.SouthLatitude,
            MinLongitude = area.WestLongitude,
            MaxLatitude = area.NorthLatitude,
            MaxLongitude = area.EastLongitude,
            WidthPixels = 1200,
            HeightPixels = 900,
            ScaleDenominator = 40_000,
        },
    });

File.WriteAllBytes("chart-with-ais.png", png);
```

You can also inspect or pick targets through `aisProcessor.HitTestFeatures(lat,
lon, radiusMeters)` and `aisProcessor.GetFeatureInfo(featureRef)`.

## Show AIS targets in a Mapsui app

In a Mapsui app built with [Add S-100 data to a Mapsui app](mapsui-app.md),
add the AIS feed as a live dataset processor on `IS100MapSession`. Because
`DynamicSourceProcessor` implements `ILiveDatasetProcessor`, the session
listens to its `Changed` event, coalesces bursts and redraws automatically.
It also participates in S-98 plane ordering and `MapView.PickAsync`:

```csharp
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;

// Build the built-in AIS processor from S100Sources.OpenWaters, which needs no key.
// A token in ENCDOTNET_OPENWATERS_TOKEN or OpenWatersFeedOptions.Token raises its limits.
var registration = S100Sources.OpenWaters;
var context = new SourceCreationContext
{
    Options = new OpenWatersFeedOptions { ActivationSpanDegrees = 10 },
};

var processor = registration.Create(context);
var dataset = new MapDataset(
    new MapDatasetId(registration.Id),
    registration.DisplayName,
    processor.Metadata);

// AddDatasetAsync takes ownership of the processor when it returns true.
if (!await MapView.Session.AddDatasetAsync(dataset, processor))
{
    (processor as IDisposable)?.Dispose();
}
else if (processor is IHostedDatasetProcessor hosted)
{
    // Point the subscription at the visible map extent, then start streaming.
    hosted.UpdateArea(new GeographicBounds(9.5, 58.5, 11.0, 60.0));
    hosted.Start();
}
```

When your map viewport changes, call `hosted.UpdateArea(visibleBounds)` (and
check `registration.ActivationFor(options)` to pause or avoid subscribing when
zoomed out beyond `ActivationSpanDegrees`). Remember to call `Sweep` on the
underlying AIS source (`((DynamicSourceProcessor)processor).Source`) on a
periodic timer so silent targets age out.

> [!NOTE]
> `AisVesselRenderer` in `EncDotNet.S100.Renderers.Mapsui` is obsolete. Use
> `DynamicSourceProcessor` with `VesselPortrayal.Ais` (or
> `PortrayedDynamicFeatureRenderer` over `VesselPortrayal.Ais` if you host a
> source through `IS100MapSession.DynamicSources`).

## Connect an out-of-process or remote gRPC AIS add-in

To plug in an AIS provider written in any language (.NET, Python, Go, Rust,
Node) without linking it into your process, implement the
`encdotnet.s100.addins.ais.v1.AisProvider` gRPC service from
[`EncDotNet.S100.Addins.Protocol`](../src/EncDotNet.S100.Addins.Protocol/README.md)
and connect it with `GrpcAisMessageSource` from
[`EncDotNet.S100.Addins.Ais`](../src/EncDotNet.S100.Addins.Ais/README.md):

- **Local add-in:** discover `addin.json` manifests with `AddinDiscovery`,
  enforce user trust via `IAddinTrustStore`, and launch lazily over a Unix
  Domain Socket with `AddinHostManager` / `OutOfProcAddinHost` in
  [`EncDotNet.S100.Addins.Host`](../src/EncDotNet.S100.Addins.Host/README.md),
  then pass the host to `new GrpcAisMessageSource(host, config)`.
- **Remote endpoint:** probe the endpoint with `AisEndpointProbe`, open a
  `GrpcChannel` through `AddinChannelFactory` (`https` required outside
  localhost), and pass the channel to `new GrpcAisMessageSource(channel,
  metadata, config)`.

Pass the resulting `GrpcAisMessageSource` to `AggregatedAisFeatureSource` or
`AisDynamicFeatureSource` like any other `IAisMessageSource`.

For how add-ins are found, reviewed and started, see [Add-ins](addins.md). To
write an AIS add-in in .NET, see [Create an add-in](create-an-addin.md).

## Write an in-process AIS driver

To feed AIS from a custom protocol, aggregator or test fixture inside your own
process, implement `IAisMessageSource` and `IAisSubscription`:

```csharp
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

public sealed class ReplayAisMessageSource : IAisMessageSource
{
    public AisSourceMetadata Metadata { get; } = new()
    {
        DisplayName = "AIS log replay",
        Kind = DynamicSourceKind.Replayed,
        Description = "Replays recorded AIS position and static records.",
    };

    public IAisSubscription Subscribe(AisSubscriptionRequest request) =>
        new ReplaySubscription(request);

    private sealed class ReplaySubscription : IAisSubscription
    {
        private AisSubscriptionRequest _active;

        public ReplaySubscription(AisSubscriptionRequest request) => _active = request;

        public AisSubscriptionRequest ActiveRequest => _active;
        public AisConnectionStatus ConnectionStatus => AisConnectionStatus.Connected;

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<AisPositionReport>? PositionReportReceived;
        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
        public event EventHandler<AisTargetLost>? TargetLost;

        // Emit decoded messages from your transport or replay loop, applying
        // _active.Covers, _active.Mmsis and _active.Include before raising events.
        internal void EmitPosition(uint mmsi, double lat, double lon, double sogKnots, double cogDegrees)
        {
            if (!_active.Include.HasFlag(AisMessageKinds.PositionReports))
                return;
            if (_active.Mmsis is { Count: > 0 } mmsis && !mmsis.Contains(mmsi))
                return;
            if (!_active.Covers(lat, lon))
                return;

            PositionReportReceived?.Invoke(this, new AisPositionReport
            {
                Mmsi = mmsi,
                Timestamp = DateTimeOffset.UtcNow,
                Latitude = lat,
                Longitude = lon,
                SpeedOverGround = Speed.FromKnots(sogKnots),
                CourseOverGround = Angle.FromDegrees(cogDegrees),
            });
        }

        // Begin raising events: the caller has attached its handlers. Open your
        // transport or replay loop here, never in the constructor or Subscribe.
        public void Start()
        {
        }

        // Return false if your driver needs a new subscription to change areas.
        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
        {
            _active = _active with { Areas = areas };
            return true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
```

Convert AIS wire sentinels to `null` inside your driver before constructing
`AisPositionReport` and `AisStaticVoyageData`, and drop hull dimension blocks
that aren't positive.

To expose a custom AIS source to hosts that use `SourceRegistry`, wrap it in a
`SourceRegistration` and call `registry.AddDataSource(registration, replace:
true)`.

## Use AIS from `s100`, MCP and SoundCharts

Two built-in AIS sources are registered in `SourceRegistry.Default`:

- `ais.openwaters` (`S100Sources.OpenWaters`, options `OpenWatersFeedOptions`)
  streams from Open Waters and needs no key. It runs in views up to 10° wide,
  the area the anonymous stream serves; set `ENCDOTNET_OPENWATERS_TOKEN` to
  use a token.
- `ais.aisstream` (`S100Sources.AisStream`, options `AisFeedOptions`) streams
  from aisstream.io once `ENCDOTNET_AIS_STREAM_KEY` is set, or from another
  service that speaks its protocol at `AisFeedOptions.Endpoint`, which may
  need no key.

Use them from these hosts:

- **`s100` CLI:** list sources with `s100 sources`, draw AIS targets over a
  chart with `s100 render --layer chart.000 --bbox ... --source ais.openwaters`,
  or pick targets near a point with
  `s100 identify --source ais.openwaters --lat ... --lon ...`. See
  [`sources`](cli.md#sources) and
  [Live sources in a render](cli.md#live-sources-in-a-render).
- **MCP server:** pass `--source ais.openwaters` to `s100 mcp serve` or call
  `add_data_source` with `id: "ais.openwaters"`, then set the area with
  `set_viewport`. Targets then answer `identify_features`, `describe_feature`
  and `render_to_image`.
- **SoundCharts:** choose **Add a live feed** in the Datasets panel and select
  **AIS targets** to show the aggregated AIS layer, with multiple inputs
  (Open Waters, aisstream.io or a service that speaks its protocol, local
  NMEA `!AIVDM`/`!AIVDO`, and gRPC add-ins), close approach alerts, the
  Vessels panel and route traffic. Add and configure inputs in the Library
  under **Live feeds** > **AIS targets**. Keys and tokens are saved in the
  operating system's secret store; `ENCDOTNET_AIS_STREAM_KEY` and
  `ENCDOTNET_OPENWATERS_TOKEN` take precedence when set.

## API keys and service behaviour

- **Key redaction:** `AisStreamIoMessageSource` sends the API key in the
  WebSocket subscribe frame (never in the URL) and passes every outgoing frame
  through `AisStreamIoJson.RedactApiKey` before logging. Without a key it
  sends no `APIKey` field. `OpenWatersMessageSource` sends its token as a
  bearer token when it connects and never logs it.
- **Reconnect and deadlines:** `AisStreamIoSubscription` sends the subscribe
  frame within `AisStreamIoOptions.SubscribeDeadline` (default 3 seconds). On
  disconnect or transport error it reconnects with truncated exponential
  backoff from `InitialReconnectBackoff` (250 ms) up to
  `MaxReconnectBackoff` (30 s), keeping the same `IAisSubscription` instance,
  sending its current areas and MMSIs again, and reporting state through
  `ConnectionStatus`.
- **Stalled connections:** both WebSocket drivers give up on a connect after
  `ConnectTimeout` (15 seconds) and drop a connection that delivers nothing
  for `IdleTimeout` (60 seconds for aisstream.io, 2 minutes for Open Waters),
  then reconnect as above with the failure reported as `TimedOut`. The idle
  check is skipped for subscriptions with an MMSI filter, such as pinned
  vessels, which can be quiet for long periods; for those, the default
  `ClientWebSocketTextTransport` socket fails the connection when the peer
  stops answering keep-alive pings. Set either timeout to `null` to turn it
  off.
- **Area limits:** Open Waters states each connection's limits when it
  connects: without a token, 100 square degrees and 10 MMSIs. The driver
  shrinks larger areas about their centres to fit.
- **Third-party services:** [Open Waters](https://openwaters.io/ais/) and
  [aisstream.io](https://aisstream.io) are external services not affiliated
  with EncDotNet.S100. Use them under their terms, and show the attribution
  Open Waters asks for (`OpenWatersMessageSource.Attribution`). aisstream.io
  stops issuing API keys and shuts down on 31 December 2026.

## See also

- [`EncDotNet.S100.DynamicSources.Ais` README](../src/EncDotNet.S100.DynamicSources.Ais/README.md)
- [`EncDotNet.S100.Tracking` README](../src/EncDotNet.S100.Tracking/README.md)
- [`EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters` README](../src/EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters/README.md)
- [`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo` README](../src/EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo/README.md)
- [`EncDotNet.S100.Addins.Ais` README](../src/EncDotNet.S100.Addins.Ais/README.md)
- [`EncDotNet.S100.Addins.Host` README](../src/EncDotNet.S100.Addins.Host/README.md)
- [AIS console sample](../samples/EncDotNet.S100.Samples.Ais/README.md)
- [AIS dynamic feature source design note](design/ais-source.md)
- [Dynamic feature sources design note](design/dynamic-feature-source.md)
