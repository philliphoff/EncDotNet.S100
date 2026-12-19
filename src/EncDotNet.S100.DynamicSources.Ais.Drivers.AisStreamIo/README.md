# EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo

`EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo` is an
`IAisMessageSource` driver for [aisstream.io](https://aisstream.io), a
WebSocket AIS streaming service, and for other services that speak its
protocol, such as Open Waters at `wss://ais.openwaters.io/v0/stream`.
Reference it with
[`EncDotNet.S100.DynamicSources.Ais`](../EncDotNet.S100.DynamicSources.Ais/README.md)
to show live AIS targets from one of them. aisstream.io needs an API key; set
`AisStreamIoOptions.Endpoint` to use another service.

> [!IMPORTANT]
> aisstream.io stops issuing API keys and shuts down on 31 December 2026.
> Point the driver at another service that speaks its protocol, or use the
> [Open Waters driver](../EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters/README.md),
> which needs no key.

## Install

```bash
dotnet add package EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo
```

It uses only the .NET base class library
(`System.Net.WebSockets.ClientWebSocket` and `System.Text.Json`), with no
third-party AIS or WebSocket libraries.

## Example: create the driver

```csharp
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;

var driver = new AisStreamIoMessageSource(
    new AisStreamIoOptions
    {
        ApiKey = token,
        Endpoint = new Uri("wss://ais.openwaters.io/v0/stream"),
    },
    () => new ClientWebSocketTextTransport());
```

Leave out `Endpoint` to connect to aisstream.io. Leave out `ApiKey` for a
service that needs none: the subscribe frame then has no `APIKey` field.
Open Waters' `/v0/stream` needs an Open Waters token.

Pass the driver to `AisDynamicFeatureSource`; see the
[`EncDotNet.S100.DynamicSources.Ais` example](../EncDotNet.S100.DynamicSources.Ais/README.md#example-track-vessels-in-an-area).

## Main entry points

| Type | Purpose |
| --- | --- |
| `AisStreamIoMessageSource` | The `IAisMessageSource` backed by aisstream.io or another service that speaks its protocol. Its display name is aisstream.io, or the endpoint's host. |
| `AisStreamIoOptions` | The optional API key, the endpoint (`DefaultEndpoint` is aisstream.io's), connect timeout, idle timeout, subscribe deadline and reconnect backoff. |

The transport, `IWebSocketTextTransport` and `ClientWebSocketTextTransport`,
is in `EncDotNet.S100.DynamicSources.Ais`, shared with the Open Waters driver.

Two internal types do the rest:

- `AisStreamIoSubscription` is one subscription. It reconnects automatically,
  with truncated exponential backoff from 250 ms to 30 s, and replaces the area
  filter in `TryUpdateAreas` and the MMSI filter in `TryUpdateMmsis`.
- `AisStreamIoJson` reads `PositionReport` and `ShipStaticData` messages with a
  hand-written JSON contract. It turns AIS "not available" values (511, 360,
  102.3 and -128) into missing values, and redacts the API key for logging.

## Service behaviour

- aisstream.io is a beta service with no published service level. The driver
  reconnects when the connection drops, and sends the current areas and MMSIs
  again on the new connection.
- A connect that takes longer than `ConnectTimeout` (15 seconds by default) is
  abandoned and retried with backoff.
- A connection that delivers no frame for `IdleTimeout` (60 seconds by
  default) is treated as stalled: the driver drops it and reconnects. This
  applies only to subscriptions without an MMSI filter, because a few pinned
  vessels can rightly be quiet for longer. Set `IdleTimeout` to `null` to turn
  it off. Timeouts are logged at Warning with their cause and reported as
  `AisConnectionFailure.TimedOut`.
- `ClientWebSocketTextTransport` also fails a connection whose peer stops
  answering keep-alive pings for 30 seconds, which covers pinned-vessel
  subscriptions.
- `AisStreamIoMessageSource` takes an optional `TimeProvider` for the
  timeouts and backoff, so tests can drive them with a fake clock.
- The service needs the subscribe frame within 3 seconds of connecting
  (`SubscribeDeadline`).
- To change the area filter, the driver sends the subscribe frame again on the
  same socket. `TryUpdateAreas` does this and always returns `true`.

## API key handling

The driver never logs the API key. Every outgoing frame goes through
`AisStreamIoJson.RedactApiKey` before it's logged, and a regression test checks
this.

## The aisstream.io service

aisstream.io is a third-party service, not part of this project. The package
doesn't include an API key: get your own from aisstream.io and use it under
their terms. The service's availability, coverage and protocol are outside
this project's control; if aisstream.io changes its protocol, the driver may
need an update.

## See also

- [AIS vessel tracking](../../docs/ais-tracking.md): practical and conceptual
  guide to streaming, rendering and writing custom AIS drivers.
- [AIS dynamic feature source](../../docs/design/ais-source.md): the design
  note; section 12 covers the aisstream.io protocol.
