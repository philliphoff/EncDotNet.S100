# EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters

`EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters` is an
`IAisMessageSource` driver for the [Open Waters](https://openwaters.io/ais/)
AIS stream at `wss://ais.openwaters.io/v1/stream`. Reference it with
[`EncDotNet.S100.DynamicSources.Ais`](../EncDotNet.S100.DynamicSources.Ais/README.md)
to show live AIS targets without an API key. An Open Waters token is optional
and raises the service's limits.

## Install

```bash
dotnet add package EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters
```

It uses only the .NET base class library
(`System.Net.WebSockets.ClientWebSocket` and `System.Text.Json`).

## Example: create the driver

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;

var driver = new OpenWatersMessageSource(
    new OpenWatersOptions(),
    () => new ClientWebSocketTextTransport());
```

Pass the driver to `AisDynamicFeatureSource` with an area; see the
[`EncDotNet.S100.DynamicSources.Ais` example](../EncDotNet.S100.DynamicSources.Ais/README.md#example-track-vessels-in-an-area).
To use a token, set `OpenWatersOptions.Token`. The driver sends it as a bearer
token when it connects, never in a frame, and doesn't log it.

The [AIS sample](https://github.com/philliphoff/EncDotNet.S100/tree/main/samples/EncDotNet.S100.Samples.Ais)
uses this driver when no aisstream.io key is set.

## Main entry points

| Type | Purpose |
| --- | --- |
| `OpenWatersMessageSource` | The `IAisMessageSource` backed by the Open Waters stream. `Attribution` is the credit to show with its data. |
| `OpenWatersOptions` | The optional token, the endpoint, whether to ask for a snapshot, the welcome wait, connect and idle timeouts, and reconnect backoff. |

The transport, `IWebSocketTextTransport` and `ClientWebSocketTextTransport`,
is in `EncDotNet.S100.DynamicSources.Ais`, shared with the aisstream.io driver.

## Service behaviour

- Each connection starts with a welcome frame that states its limits. Without
  a token, a subscription covers at most 100 square degrees, such as a 10° by
  10° box, and names at most 10 MMSIs. The driver waits for the welcome
  (`WelcomeTimeout`, 5 seconds by default) and fits the subscribe frame to it.
- Areas larger than the limit are shrunk about their centres to fit, so a wide
  view gets the targets around its middle. More MMSIs than the limit allows
  are filtered by the driver instead of the service.
- With `Snapshot` on (the default), the service sends each vessel's last known
  report as soon as you subscribe, so targets appear without waiting for
  vessels to report again.
- Each event carries the NMEA 0183 `!AIVDM` sentences of one AIS message. The
  driver decodes them with `NmeaAisDecoder` and stamps each message with the
  time the service received it. An `!AIVDO` sentence is the reporting
  station's own vessel, so the driver doesn't mark it as yours.
- To change the area, the driver sends a new subscribe frame on the same
  connection. `TryUpdateAreas` always returns `true`.
- When the service refuses a subscription or closes the connection, the driver
  reconnects with backoff from 1 second to 1 minute. A refused token is
  reported with `AisConnectionStatus.IsAuthenticationFailure`.
- A connect that takes longer than `ConnectTimeout` (15 seconds by default) is
  abandoned and retried. A connection that delivers no frame for
  `IdleTimeout` (2 minutes by default; `null` turns it off) is dropped and
  reconnected, unless the subscription has an MMSI filter, since a few pinned
  vessels can rightly be quiet for longer. Both count as
  `AisConnectionFailure.TimedOut`. `OpenWatersMessageSource` takes an
  optional `TimeProvider` for the timeouts and backoff.

## The Open Waters service

Open Waters is a third-party service, not part of this project. Its data comes
from several sources, such as the Norwegian and Finnish coastal
administrations and volunteer receivers, each under its own licence. Show
`OpenWatersMessageSource.Attribution` wherever you show the targets. Personal
use is free; check the service's terms before using it in a product. Coverage
depends on those sources and is densest in Nordic waters.

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): streaming, rendering and
  writing custom AIS drivers.
- [`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo`](../EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo/README.md):
  the driver for aisstream.io and services that speak its protocol.
