# EncDotNet.S100.Addins.Alerts

Reads the alerts of an `alerts.provider.v1` service: an add-in that runs in
its own process, or a service on another computer. An alerts add-in watches
for something, such as too little water ahead, often by reading the host
services, and raises alerts that the host shows. See
[Add-ins](../../docs/addins.md) and the
[add-in protocol](../../docs/addin-protocol.md#alertsproviderv1).

> Not for navigation.

## Types

| Type | Purpose |
| --- | --- |
| `AddinAlertFeed` | Keeps the service running while started, holds the alerts it has raised and not cleared, and sends acknowledgements. `ForAddin` takes an add-in of an `AddinHostManager`; `ForEndpoint` takes an address. |
| `AddinAlert` | One alert: its id, severity, title, text, position, time and whether it's acknowledged. |
| `AddinAlertSeverity` | Alarm, warning or caution, after IMO's bridge alert management (MSC.302(87)). |
| `AddinAlertFeedState` | Stopped, connecting, watching or waiting to try again. |
| `AddinAlertFeedOptions` | The waits between tries and the most alerts held. |

## Show an add-in's alerts

The add-in must have been found and allowed. Its process starts when the feed
starts, and can be shared with its other capabilities.

```csharp
using EncDotNet.S100.Addins.Alerts;

await using var feed = AddinAlertFeed.ForAddin(
    addins, // an AddinHostManager
    "acme.depth-alarm",
    resolveConfig: manifest => new Dictionary<string, string>(),
    TimeProvider.System);

feed.Changed += (_, _) =>
{
    foreach (var alert in feed.Alerts)
    {
        Console.WriteLine($"{alert.Severity}: {alert.Title} {(alert.IsAcknowledged ? "(acknowledged)" : "")}");
    }
};
feed.Start();

// When the user acknowledges one:
feed.Acknowledge("shallow-ahead");
```

`Changed` is raised on a background thread. When the call fails, every alert
is cleared and the feed tries again after a wait that grows from one second
to 30. An alert whose severity goes up needs acknowledging again.
