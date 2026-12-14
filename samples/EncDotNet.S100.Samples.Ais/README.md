# EncDotNet.S100.Samples.Ais

This console sample streams live AIS vessel positions from
[Open Waters](https://openwaters.io/ais/), or from
[aisstream.io](https://aisstream.io) when you set a key, and prints each
vessel as it's added, updated or removed. It shows the AIS dynamic feature source,
`AisDynamicFeatureSource`, without a UI.

## Prerequisites

- The .NET 10 SDK.

## Run the sample

1. From the repository root, run the sample:

   ```bash
   dotnet run --project samples/EncDotNet.S100.Samples.Ais
   ```

   The sample subscribes to the Oslofjord on Open Waters, which needs no key,
   and prints:

   ```text
   Connected to Open Waters, listening on [58.50,9.50 → 60.00,11.00]. Press Ctrl+C to exit.
   Data: Open Waters AIS (https://openwaters.io/ais/).
   ```

2. Press Ctrl+C to stop. The sample prints how many vessels it saw.

To choose the area, pass a bounding box as `minLat,minLon,maxLat,maxLon` in
decimal degrees. Without a token, Open Waters serves up to 100 square degrees;
a larger box is shrunk about its centre. For example, for the Gulf of Finland
off Helsinki:

```bash
dotnet run --project samples/EncDotNet.S100.Samples.Ais -- 59.8,24.4,60.3,25.4
```

To use aisstream.io instead, set the `ENCDOTNET_AIS_STREAM_KEY` environment
variable to your API key. The sample then subscribes to the whole world unless
you pass a box. aisstream.io stops issuing keys and shuts down on 31 December
2026.

## Output

Each line starts with a marker:

| Marker | Meaning |
|---|---|
| `+` | The first message from a vessel. |
| Two spaces | An update for a vessel already seen. |
| `-` | A vessel removed because it sent no message for 6 minutes. |

A line shows the vessel ID, the feature kind, the position, the speed over
ground and the course over ground:

```text
+ ais:367123450  vessel.ais.cargo       37.7785,-122.3850 SOG= 12.4kn COG=270°
```

## How it works

The sample connects three layers, described in the
[AIS source design note](../../docs/design/ais-source.md):

```text
OpenWatersMessageSource        driver: the Open Waters WebSocket connection
  ↓ IAisMessageSource
AisDynamicFeatureSource        keeps one feature per MMSI, ages out old targets
  ↓ IDynamicFeatureSource
Program.cs                     prints each Changed event to the console
```

The driver is in `EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters`, or
`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo` for aisstream.io.
[`Program.cs`](https://github.com/philliphoff/EncDotNet.S100/blob/main/samples/EncDotNet.S100.Samples.Ais/Program.cs)
subscribes to the source's `Changed` event, reads `CurrentFeatures` for added
and updated vessels, and calls `Sweep` once a second to drop stale targets.

SoundCharts uses the same `AisDynamicFeatureSource` for its AIS feed. To add
it, choose **Add a live feed** in the Datasets panel and select **AIS
targets**, then add an input, such as **Open Waters**, in the Library under
**Live feeds** > **AIS targets**.

For rendering AIS targets over charts, filtering, and writing your own driver,
see [AIS vessel tracking](../../docs/ais-tracking.md).
