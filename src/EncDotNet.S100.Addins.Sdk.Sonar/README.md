# EncDotNet.S100.Addins.Sdk.Sonar

Serves the `sonar.provider.v1` capability from an add-in built with
[`EncDotNet.S100.Addins.Sdk`](../EncDotNet.S100.Addins.Sdk/README.md). The
add-in reports pings as records; the package does the rest of the protocol:

- answers `GetCapabilities` with the sonar's model and flags;
- sends a status first, and `Streaming` with the first ping if the add-in set
  none;
- checks each ping and packs its returns into the message's arrays.

For the rules it follows, see
[Add-in protocol](../../docs/addin-protocol.md#sonarproviderv1). The sample is
`tools/EncDotNet.S100.Addins.Sonar.Sample`.

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Sonar
```

## Example

```csharp
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Sonar;

var builder = AddinApplication.CreateBuilder(args);
builder.AddSonarProvider<FlatSeabedProvider>();

await using var app = builder.Build();
return await app.RunAsync();

internal sealed class FlatSeabedProvider : SonarProvider<AddinNoOptions>
{
    public override string Model => "Flat seabed";

    public override bool IsSimulated => true;

    protected override async Task RunAsync(ISonarSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(SonarProviderState.Streaming);
        while (!cancellationToken.IsCancellationRequested)
        {
            await session.ReportPingAsync(
                new SonarPing
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    MaxRangeMetres = 100,
                    SectorWidthDegrees = 60,
                    Returns = [new SonarReturn(50, 0, 12), new SonarReturn(100, 0, 12)],
                },
                cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
    }
}
```

`AddSonarProvider` registers the capability and the provider's options type.
The provider is created for each call, through dependency injection.

## Main types

- **`SonarProvider<TOptions>`:** the base class. Override `Model`, and one of:
  - `RunAsync(session, cancellationToken)`, which reports through the
    session until the call ends;
  - `ReadAsync(session, cancellationToken)`, which returns the pings as an
    `IAsyncEnumerable<SonarPing>`.

  Optional overrides: `IsSimulated`, `IsMotionCompensated` and
  `StreamOptions`.
- **`ISonarSession<TOptions>`:** one call. `Options`, `Raw` (the request as
  sent), `ReportPing`, `ReportPingAsync` and `SetStatus(state, message)`.
- **`SonarPing`:** the time, `MaxRangeMetres`, `SectorWidthDegrees`, the
  `Returns` and an optional `SonarMotion` (pitch, roll and heave).
- **`SonarReturn`:** one return, `ForwardMetres`, `StarboardMetres` and
  `DepthMetres` from the transducer, with optional `UncertaintyMetres`,
  `Confidence` (0 to 1) and `IsInWaterTarget`.
- **`SonarProviderState`:** `Connecting`, `Streaming` and `Error`.

A ping that isn't valid, such as one with a range of 0, or with a confidence
on some returns but not others, is dropped and logged. An exception from the
provider is logged, sent as an `Error` status, and ends the call.

## Versions

| SDK release | Core protocol version | Capability |
|---|---|---|
| First release with this package | 1 | `sonar.provider.v1` |

The package is released with the repository's other packages and shares
their version. A capability gets a new version only for a change an existing
host can't read; the same provider class will then serve both.
