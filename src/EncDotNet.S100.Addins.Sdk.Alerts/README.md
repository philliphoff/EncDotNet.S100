# EncDotNet.S100.Addins.Sdk.Alerts

Serves the `alerts.provider.v1` capability from an add-in built with
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md). The
add-in raises and clears alerts; the package does the rest of the protocol:

- binds the options the host sends, and sends `Watching` first unless the
  add-in sets another status;
- keeps one alert per id, and sends nothing when an alert is raised again
  unchanged, so a provider can raise the same alert on every check;
- batches raises and clears, sending the last change to each id;
- passes the host's acknowledgements to the provider, and asks again for an
  acknowledgement when an alert's severity goes up.

An alerts provider usually watches the host's own ship and depths through
`IHostContext`; see [Host context](../EncDotNet.S100.Addins.Sdk/README.md#host-context).
For the rules it follows, see
[Add-in protocol](../../docs/addin-protocol.md#alertsproviderv1). The sample is
`tools/EncDotNet.S100.Addins.DepthAlarm.Sample`.

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Alerts
```

## Example

```csharp
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;

var builder = AddinApplication.CreateBuilder(args);
builder.UseHostServices(services => services.OwnShip().Environment());
builder.AddAlertProvider<ShallowWaterAlarm>();

await using var app = builder.Build();
return await app.RunAsync();

internal sealed class ShallowWaterAlarm(IHostContext host) : AlertProvider<AddinNoOptions>
{
    protected override async Task RunAsync(IAlertSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        await foreach (var ship in host.OwnShip.WatchAsync(TimeSpan.FromSeconds(1), cancellationToken))
        {
            if (ship.Fix is not { } fix)
            {
                continue;
            }

            var sample = await host.Environment.SampleDepthAsync(fix.Latitude, fix.Longitude, cancellationToken: cancellationToken);
            if (HostDepths.Choose(sample) is { DepthMetres: < 5 } depth)
            {
                session.Raise(new Alert("shallow", AlertSeverity.Alarm, "Shallow water")
                {
                    Text = $"Charted depth {depth.DepthMetres:0.0} m.",
                    Latitude = fix.Latitude,
                    Longitude = fix.Longitude,
                });
            }
            else
            {
                session.Clear("shallow");
            }
        }
    }
}
```

`AddAlertProvider` registers the capability and the provider's options type.
The provider is created for each call, through dependency injection.

## Main types

- **`AlertProvider<TOptions>`:** the base class. Override
  `RunAsync(session, cancellationToken)`, which watches until the call ends,
  and optionally `OnAcknowledged(session, alertId)` and `StreamOptions`.
- **`IAlertSession<TOptions>`:** one call. `Options`, `Raw` (the subscribe
  command as sent), `Raised`, `Raise`, `Clear`, `ClearAll`,
  `IsAcknowledged(alertId)` and `SetStatus(state, message)`.
- **`Alert`:** `Id` (at most 128 characters), `Severity`, `Title` (at most
  120), and optional `Text` (at most 1000), `Latitude` and `Longitude` (both
  or neither) and `Time`.
- **`AlertSeverity`:** `Alarm`, `Warning` and `Caution`, after IMO's bridge
  alert management (MSC.302(87)).
- **`AlertsProviderState`:** `Starting`, `Watching` and `Error`.

`Raise` throws `ArgumentException` for an alert out of range. An exception
from the provider is logged, sent as an `Error` status, and ends the call; the
host clears the alerts and subscribes again later. When the call ends, the
host clears every alert the provider raised.

## Versions

| SDK release | Core protocol version | Capability |
|---|---|---|
| First release with this package | 1 | `alerts.provider.v1` |

The package is released with the repository's other packages and shares
their version.
