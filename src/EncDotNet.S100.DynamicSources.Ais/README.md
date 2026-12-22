# EncDotNet.S100.DynamicSources.Ais

`EncDotNet.S100.DynamicSources.Ais` turns AIS messages into vessel targets
that a map host draws alongside chart data. `AisDynamicFeatureSource`
implements `IDynamicFeatureSource` from
[`EncDotNet.S100.Core`](../EncDotNet.S100.Core/README.md), and
`IAisMessageSource` is the interface AIS drivers implement. Reference it when
you add live AIS targets to a host. SoundCharts uses it.

## Install

```bash
dotnet add package EncDotNet.S100.DynamicSources.Ais
```

You also need a driver, such as
[`EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters`](../EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters/README.md),
which needs no key, or
[`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo`](../EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo/README.md).

## Example: track vessels in an area

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.Pipelines;

var driver = new OpenWatersMessageSource(
    new OpenWatersOptions(),
    () => new ClientWebSocketTextTransport());

await using var ais = new AisDynamicFeatureSource(
    "ais",
    driver,
    new AisSubscriptionRequest { Areas = [new BoundingBox(58.5, 9.5, 60.0, 11.0)] });

ais.Changed += (_, _) => Console.WriteLine($"{ais.CurrentFeatures.Count} targets");

// Call Sweep on your own schedule, typically once a second, to drop stale targets.
ais.Sweep(DateTimeOffset.UtcNow);
```

The `BoundingBox` arguments are south latitude, west longitude, north latitude
and east longitude. This one covers the Oslofjord, within the 100 square
degrees Open Waters serves without a token.

## Main entry points

| Type | Purpose |
| --- | --- |
| `AisDynamicFeatureSource` | Single-driver `IDynamicFeatureSource`, `IStartableDynamicSource` and `IAreaFilteredDynamicSource`. Turns each position report into a `DynamicFeature`, merges each MMSI's static and voyage data, and removes stale targets (6 minutes by default) when you call `Sweep`. Pass `deferSubscription: true` to wait until `Start()` is called; `UpdateAreas` changes the area filter. |
| `AggregatedAisFeatureSource` | Multi-provider `IDynamicFeatureSource`, `ITimeDependentDynamicSource` and `IPinnedTargetsDynamicSource` backed by `EncDotNet.S100.Tracking`. Fuses `0..N` prioritized `IAisMessageSource` drivers, merges static metadata across feeds, keeps past-track trails, dead-reckons via `FeaturesAt` (a time up to a minute before now is drawn at now, since a live map's time moves by the minute), evaluates own-ship encounters (CPA/TCPA/BCR/COLREGs), and keeps pinned MMSIs (`UpdatePinnedMmsis`) subscribed regardless of area via a secondary MMSI-filtered stream on area-filtered providers. `GetWatchVessels` gives every vessel as a `WatchVessel` for `AreaEncounterMonitor`, which finds close approaches between vessels in watch areas and needs no own ship. `GetReportedVessels` gives them as `ReportedVessel`s, where they last reported, for `ReportingMonitor`; `ReportedVessel.ToAnchorWatchVessel()` makes the input of an `AnchorWatch`. `GetStaticVoyageData` gives what each vessel last said about itself, also for vessels that sent no position yet. |
| `AisProviderEntry` / `AisProviderStatus` | A named, prioritized provider of `AggregatedAisFeatureSource`, and its connection, messages in the last 60 seconds and last arrival. `SetProviderPriority` ranks a provider while the source runs. `AreaUse` says what the provider does with the area in view: ignore it, filter by it, or wait for it before connecting. |
| `AisTrafficOptions` | The close approach limits, whether alerts are on and include stationary targets, and the length of predicted paths and past tracks. Set `AggregatedAisFeatureSource.TrafficOptions` to change them while it runs. |
| `AisTargetAttributes` / `AisTargetSourceReport` | The names of the attributes each target carries, and which providers report it. |
| `AisConnectionStatus` / `AisConnectionFailure` | What an `IAisSubscription`'s connection is doing, its last error and the kind of failure, and when it's tried again. |
| `IAisMessageSource` / `IAisSubscription` | The subscription interface over a source of decoded AIS messages, supporting optional live `TryUpdateAreas` and `TryUpdateMmsis` updates. Drivers implement it, for example for the Open Waters or aisstream.io WebSocket services, a local antenna's NMEA output, a gRPC add-in, or a recorded-log replay. `Subscribe` returns the subscription idle: attach its event handlers, then call `Start()`, so no report is raised before a handler can receive it. |
| `IWebSocketTextTransport` / `ClientWebSocketTextTransport` | The WebSocket connection the internet drivers use, exchanging text frames: an interface tests can fake, and the implementation over `ClientWebSocket`, which sends request headers such as `Authorization` and reassembles fragmented frames. Its default socket (`CreateDefaultSocket`) fails a connection whose peer stops answering keep-alive pings for `DefaultKeepAliveTimeout` (30 s). |
| `WebSocketTextTransportExtensions` / `ReceiveIdleWatchdog` | What the WebSocket drivers use to notice a stalled connection: `ConnectWithTimeoutAsync` gives up on a connect that hangs with a `TimeoutException`, and `ReceiveIdleWatchdog` completes `Expired` once no frame has arrived for its timeout. Both run on a `TimeProvider`. |
| `NmeaAisMessageSource` / `NmeaAisDecoder` | Built-in `IAisMessageSource` and ITU-R M.1371-5 6-bit armored `!AIVDM`/`!AIVDO` decoder (types 1/2/3, 5, 18, 24) reading from any `INmeaLineSource`. |
| `AisSubscriptionRequest` / `AisMessageKinds` | Filters by one or more areas, MMSI and ship-type class, and selects the message families. An area across the antimeridian is split, so a driver never sees one. |
| `AisPositionReport` / `AisStaticVoyageData` / `AisTargetLost` | Decoded AIS payloads, with fields named so callers don't need AIS message-type numbers. |
| `AisShipType` / `AisShipTypeClass` (with `ToClass` and `ToKindToken`) | Raw ship-type codes and the display classes from ITU-R M.1371-5 Table 53, used in `DynamicFeature.Kind`. |
| `AisShipTypeFacts` / `AisHazardCategory` / `AisServiceCraft` | Facts from a ship type, navigation status and draught: the hazard or pollutant category in the second digit of types 2x and 4x–9x (`HazardCategory`, `IsHazardous`), the harbour service of types 31, 32, 50, 52 and 53 (`ServiceCraft`, `IsServiceCraft`), whether a vessel tows (`IsTowing`, from types 31–32 or status 11–12), and `IsDeepDraught` against a given draught. Use them to tag, filter or quiet vessels. |
| `AisNavigationStatus` | Navigation status, per ITU-R M.1371-5 §3.3.7.2.1. |
| `AisDimensions` | Hull dimensions A, B, C and D, converted to length, beam, bow offset and port offset. |

## How the layers fit

The wire format stays in the driver assembly:

```text
[recorded log | local antenna | aggregator service]
   │   wire bytes
   ▼
[driver assembly, such as .Drivers.AisStreamIo]
   │   IAisMessageSource (this assembly)
   ▼
[AisDynamicFeatureSource]
   │   IDynamicFeatureSource
   ▼
[SoundCharts, or your host]
```

`AisDynamicFeatureSource` works only with typed records, so you can test it
without wire-format fixtures.

## Draw the targets

Wrap the source in `DynamicSourceProcessor`
(`EncDotNet.S100.Datasets.Pipelines.DynamicSources`) with `VesselPortrayal.Ais`
(`EncDotNet.S100.Portrayals.Application`) to render AIS targets headless or in
a Mapsui `IS100MapSession` with S-98 plane ordering (`S98DisplayPlane.Vessels`)
and feature picking. Hosts that use `SourceRegistry` can use the built-in
`S100Sources.OpenWaters` or `S100Sources.AisStream` registration directly.

If you host the source through `IS100MapSession.DynamicSources` instead, the
source sets `RendererKey = "vessel.ais"`: register a
`PortrayedDynamicFeatureRenderer` (`EncDotNet.S100.Renderers.Mapsui`) over
`VesselPortrayal.Ais` under that key.

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): practical and conceptual
  guide to streaming, filtering, rendering and writing custom AIS drivers.
- [AIS console sample](../../samples/EncDotNet.S100.Samples.Ais/README.md):
  runnable console app.
- [AIS dynamic feature source](../../docs/design/ais-source.md): the design
  note.
- [Dynamic feature sources](../../docs/design/dynamic-feature-source.md): the
  base interfaces.
- [AIS zoom-gated subscription](../../docs/design/ais-zoom-gated-subscription.md):
  how SoundCharts waits to subscribe until the visible area is smaller than a
  configurable span.
