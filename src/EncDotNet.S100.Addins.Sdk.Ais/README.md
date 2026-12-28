# EncDotNet.S100.Addins.Sdk.Ais

Serves the `ais.provider.v1` capability from an add-in built with
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md). The
add-in reports vessels as records; the package does the rest of the protocol:

- reads the host's commands and keeps the area and MMSI filter up to date;
- drops reports the filter, or the subscription, doesn't want;
- checks each report and batches them;
- sends a status before the first reports.

For the rules it follows, see [Add-in protocol](../../docs/addin-protocol.md#aisproviderv1).

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Ais
```

## Example

```csharp
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Ais;

var builder = AddinApplication.CreateBuilder(args);
builder.AddAisProvider<HarbourAisProvider>();

await using var app = builder.Build();
return await app.RunAsync();

internal sealed class HarbourAisProvider : AisProvider<HarbourOptions>
{
    protected override async Task RunAsync(IAisSession<HarbourOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(AisProviderState.Streaming);
        while (!cancellationToken.IsCancellationRequested)
        {
            await session.ReportAsync(
                new AisPositionReport
                {
                    Mmsi = 366900001,
                    Timestamp = DateTimeOffset.UtcNow,
                    Latitude = 47.60,
                    Longitude = -122.40,
                    SpeedOverGroundKnots = 12,
                },
                cancellationToken);
            await Task.Delay(session.Options.Interval, cancellationToken);
        }
    }
}
```

`HarbourOptions` is an `[AddinOptions]` record; see the SDK README. A
provider without options derives from `AisProvider<AddinNoOptions>`.

`AddAisProvider` registers the capability and the provider's options type.
The provider is created for each subscription, through dependency injection,
so it can take services in its constructor. State that outlives a
subscription goes in a singleton service.

## Main types

- **`AisProvider<TOptions>`:** the base class. Override one of:
  - `RunAsync(session, cancellationToken)`, which reports through the
    session until the subscription ends;
  - `ReadAsync(session, cancellationToken)`, which returns the reports as an
    `IAsyncEnumerable<AisReport>`.

  Optional overrides: `SourceKind` (`Live`; return `Simulated` or `Replayed`
  when the traffic is made up or recorded), `ReportsLostTargets`, `MaxAreaSpanDegrees` (0 for no
  limit) and `StreamOptions`.
- **`IAisSession<TOptions>`:** one subscription.
  - `Options` are the bound and validated options.
  - `Subscription` says whether positions and static data are wanted.
  - `Filter` is the current filter; `WaitForFilterChangeAsync` waits for the
    next one, for a provider that asks its source for an area.
  - `Report` and `ReportAsync` queue a report; they wait when the queue is
    full.
  - `SetStatus(state, message)` reports the source's state.
  - `Raw` is the subscribe command as sent.
- **Records:** `AisPositionReport`, `AisStaticData` and `AisTargetLost`, all
  `AisReport`, with `AisDimensions`. Units are in the property names.
- **`AisFilter`, `AisArea`:** the host's areas and MMSIs. `AisArea` crosses
  the antimeridian when `West` is greater than `East`.
- **`AisProviderState`:** `Connecting`, `Streaming`, `Reconnecting`,
  `AuthenticationFailed`, `RateLimited` and `Error`.

A report that isn't valid, such as an MMSI of 0 or a latitude above 90, is
dropped and logged. An exception from the provider is logged, sent as an
`Error` status, and ends the call.

## Versions

| SDK release | Core protocol version | Capability |
|---|---|---|
| First release with this package | 1 | `ais.provider.v1` |

The package is released with the repository's other packages and shares
their version. A capability gets a new version, such as `ais.provider.v2`,
only for a change an existing host can't read; the same provider class will
then serve both.
