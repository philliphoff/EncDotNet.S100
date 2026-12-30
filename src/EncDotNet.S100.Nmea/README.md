# EncDotNet.S100.Nmea

`EncDotNet.S100.Nmea` is a minimal NMEA 0183 reader: it checks sentences,
decodes the wind, temperature, pressure, heading, motion, position and depth
sentences, and reads lines from a stream, a recording, TCP or UDP. It has no dependency
beyond [`EncDotNet.S100.Core`](../EncDotNet.S100.Core/README.md) (for
`Angle`, `Speed`, `Depth` and `GeoPosition`), so the
[NMEA weather source](../EncDotNet.S100.DynamicSources.Nmea/README.md), the
own-ship position source and the
[sonar source](../EncDotNet.S100.DynamicSources.Sonar/README.md) share it.

Not for navigation.

## Install

```bash
dotnet add package EncDotNet.S100.Nmea
```

## Example: read wind from a multiplexer

```csharp
using EncDotNet.S100.Nmea;

var input = new NmeaUdpLineSource(port: 10110);
await foreach (var line in input.ReadLinesAsync(cancellationToken))
{
    if (!NmeaSentence.TryParse(line, out var sentence, out var error))
        continue; // error says why: ChecksumMismatch, MissingChecksum, ...

    if (NmeaDecoder.TryDecode(sentence, out var message) && message is MwvSentence { IsValid: true } mwv)
        Console.WriteLine($"{mwv.Reference} wind {mwv.Angle?.TotalDegrees}° {mwv.Speed?.TotalKnots:0.0} kn");
}
```

## Main entry points

| Type | Purpose |
| --- | --- |
| `NmeaSentence` | One sentence: talker, formatter and fields. `TryParse` checks the `*hh` checksum, and rejects a line without one by default, since a cut-off sentence has none. It skips an NMEA 4 tag block, keeps the last sentence when a cut-off one is glued to it, and reports why a line was rejected (`NmeaParseError`). `Format` builds a sentence with its checksum. |
| `NmeaDecoder` | Decodes by formatter, whatever the talker: `MWV` (wind angle and speed, relative or true), `MWD` (true and magnetic wind direction and speed), `MTW` (water temperature), `XDR` (transducers), `HDT`, `HDG` (with deviation and variation), `VHW` (heading and speed through the water), `RMC` (position, time, speed and course over the ground, variation), `VTG`, `GGA`, `GLL`, `GST`, `ROT`, `GSA`, `ZDA`, `DBT` and `DPT` (depth below the transducer; `DPT` with its offset). Speeds are converted from knots, m/s, km/h or statute mph. |
| `XdrSentence` | All of an `XDR`'s measurements, plus `AirTemperatureCelsius` and `PressureHectopascals`: the outside air temperature and barometric pressure, picked by type, unit, range and a name that doesn't mark them as an engine's, a tank's or a cabin's. |
| `TrueWind` | True wind from apparent wind, over the ground (heading, SOG and COG) or through the water (heading and speed through water). |
| `INmeaLineSource` | Where lines come from. `NmeaStreamLineSource` (any stream, such as a serial port's), `NmeaReplayFile` (a recording, optionally paced and looped), `NmeaUdpLineSource` and `NmeaTcpLineSource` (reconnects). `IsLive` is false for a recording. Each enumeration opens the input and closes it when it ends. |
| `NmeaRecording` | A recording and when its lines were received: `Start`, `End`, and which times they come from (`Clock`). See [Replay a recording at its own times](#replay-a-recording-at-its-own-times). |
| `INmeaConnectionSource` | An input that also reports when its connection opens, fails or drops: UDP and TCP. |

## Replay a recording at its own times

With `UseRecordedTimes`, `NmeaReplayFile` sends each line when it was received,
counted from the start of the recording, on the clock you give it. Set an
[adjustable clock](../EncDotNet.S100.Core/README.md#adjustable-clock) to the
recording's start and the lines come at the times they had, at any speed:

```csharp
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Timing;

var recording = await NmeaRecording.OpenAsync("harbour.nmea");
var clock = new AdjustableTimeProvider(TimeProvider.System);
if (recording.Start is { } start)
    clock.SetNow(start);
clock.SetRate(4);

var replay = new NmeaReplayFile(recording.Path, new NmeaReplayOptions
{
    UseRecordedTimes = true,
    Start = recording.Start,
    TimeProvider = clock,
});
await foreach (var line in replay.ReadLinesAsync())
    Console.WriteLine($"{clock.GetUtcNow():HH:mm:ss} {line}");
```

The times come from the first of these that the recording has:

1. The `c:` parameter of NMEA 4 tag blocks, in seconds or milliseconds.
2. Valid `RMC` sentences, and `ZDA`.
3. The AIS base station (message 4) heard most often.

A line without a time gets one between its neighbours'. A recording with none of
them is sent at `LineInterval`. `Start` says when the recording begins on the
clock, so an input opened later joins the others where they are; leave it out to
begin when the reading does. `NmeaInput.Parse` replays a file at its recorded
times, or at 10 lines a second when it has none, over and over.

## True wind: over the ground or through the water

`TrueWind.OverGround` uses the speed and course over the ground: it gives the
wind a buoy or a forecast reports. `TrueWind.ThroughWater` uses the speed
through the water along the heading: the sailor's true wind, which differs
from the ground wind by the current. Both need the heading, since the
apparent angle is measured from the bow. Neither corrects for mast motion,
upwash or leeway.

## Depth below what

An echo sounder measures from its transducer, so `DBT` and `DPT` both give
`BelowTransducer`. `DPT` adds an offset whose sign says where it leads: up to
the waterline when positive, down to the keel when negative. `BelowSurface`
and `BelowKeel` apply it, and each is `null` when the offset points the other
way or is missing. None of them is a charted depth: the water level is still
in them.

## See also

- [Wind and wave data](../../docs/design/weather-sources.md), §6.2: the
  design note.
- [EncDotNet.S100.DynamicSources.Nmea](../EncDotNet.S100.DynamicSources.Nmea/README.md):
  own-ship wind on the chart.
