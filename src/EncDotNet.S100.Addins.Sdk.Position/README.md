# EncDotNet.S100.Addins.Sdk.Position

Serves the `position.provider.v1` capability from an add-in built with
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md). The
add-in reports fixes and headings as records; the package does the rest of the
protocol:

- reads the host's commands and keeps its requested rate and accuracy up to
  date;
- checks each fix and sends it, with a status before the first;
- answers one-shot `GetCurrentPosition` queries.

For the rules it follows, see
[Add-in protocol](../../docs/addin-protocol.md#positionproviderv1).

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Position
```

## Example

```csharp
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Position;

var builder = AddinApplication.CreateBuilder(args);
builder.AddPositionProvider<FixedPositionProvider>();

await using var app = builder.Build();
return await app.RunAsync();

internal sealed class FixedPositionProvider : PositionProvider<AddinNoOptions>
{
    protected override async IAsyncEnumerable<PositionFix> ReadAsync(
        IPositionSession<AddinNoOptions> session,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            yield return new PositionFix
            {
                Timestamp = DateTimeOffset.UtcNow,
                Latitude = 47.60,
                Longitude = -122.40,
                Quality = PositionFixQuality.Simulated,
            };
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}
```

`ReadAsync` needs `using System.Runtime.CompilerServices;` for
`[EnumeratorCancellation]`. With `ReadAsync`, the package sends a `Streaming`
status before the first fix.

`AddPositionProvider` registers the capability and the provider's options
type. The provider is created for each subscription and each query, through
dependency injection.

## Main types

- **`PositionProvider<TOptions>`:** the base class. Override one of:
  - `RunAsync(session, cancellationToken)`, which reports through the
    session until the subscription ends;
  - `ReadAsync(session, cancellationToken)`, which returns the fixes as an
    `IAsyncEnumerable<PositionFix>`.

  `GetCurrentPositionAsync(options, accuracy, latest, cancellationToken)`
  answers a one-shot query. By default it returns `latest`, the last fix of a
  running subscription, or `null`. With `null` the call ends with
  `UNIMPLEMENTED`, and SoundCharts subscribes instead.

  Optional overrides, sent in the capabilities: `SourceKind` (`Live`; return
  `Simulated` or `Replayed` when the position is made up or recorded),
  `ProvidesHeading` (`true`),
  `ProvidesAccuracy`, `ProvidesSatellites`, `SupportsRateControl`,
  `MaxUpdateRateHz` (0 for no limit) and `StreamOptions`.
- **`IPositionSession<TOptions>`:** one subscription.
  - `Options` are the bound and validated options.
  - `Request` is the host's `DesiredAccuracy`, `MinUpdateInterval` and
    `MinDistanceMetres`; `WaitForRequestChangeAsync` waits for the next one.
  - `ReportFix`, `ReportFixAsync`, `ReportHeading` and `ReportHeadingAsync`
    queue a reading.
  - `SetStatus(state, message)` reports the source's state.
  - `Raw` is the subscribe command as sent.
- **Records:** `PositionFix` and `HeadingReading`. Units are in the property
  names.
- **Enums:** `PositionFixQuality`, `PositionAccuracy` and
  `PositionProviderState` (`Connecting`, `AcquiringFix`, `Streaming`, `NoFix`,
  `PermissionDenied`, `Unavailable`, `Reconnecting`, `AuthenticationFailed`,
  `Error`).

A fix that isn't valid, such as a latitude above 90, is dropped and logged.
An exception from the provider is logged, sent as an `Error` status, and ends
the call.

## Versions

| SDK release | Core protocol version | Capability |
|---|---|---|
| First release with this package | 1 | `position.provider.v1` |

The package is released with the repository's other packages and shares
their version. A capability gets a new version only for a change an existing
host can't read; the same provider class will then serve both.
