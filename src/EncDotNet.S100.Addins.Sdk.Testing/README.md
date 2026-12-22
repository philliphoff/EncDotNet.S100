# EncDotNet.S100.Addins.Sdk.Testing

Tests an out-of-process add-in over the same gRPC channel SoundCharts uses. It
has:

- **`AddinTestHost`**, which runs an add-in in the test process or starts it
  as a program;
- a test client per capability, which reads a call's events in the
  background;
- a conformance suite for `AddinHost` and for each capability, which checks
  the rules in [Add-in protocol](../../docs/addin-protocol.md).

The suites only need a channel, so they check an add-in written in any
language.

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk.Testing
```

## Example

Run an add-in built with the SDK in the test process, and check it with the
suites (xunit):

```csharp
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Testing;

public sealed class HarbourAisTests
{
    [Fact]
    public async Task The_addin_follows_the_protocol()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAisProvider<HarbourAisProvider>());

        (await AddinLifecycleConformance.RunAsync(host.Channel)).ThrowIfFailed();
        (await AisProviderConformance.RunAsync(host.Channel)).ThrowIfFailed();
    }
}
```

Start a built add-in as SoundCharts does, from its folder:

```csharp
await using var host = await AddinTestHost.StartProcessAsync(
    "dotnet",
    ["HarbourAis.dll"],
    workingDirectory: addinFolder);

(await AisProviderConformance.RunAsync(host.Channel)).ThrowIfFailed();
Assert.Equal(0, await host.CloseInputAndWaitForExitAsync(TimeSpan.FromSeconds(5)));
```

Read a call's events with a test client:

```csharp
var client = host.CreateAisClient();
await using var stream = await client.SubscribeAsync(new AisSubscribeCommand { IncludePositions = true });
var batch = await stream.NextAsync(TimeSpan.FromSeconds(5));
```

`AisSubscribeCommand` is in `EncDotNet.S100.Addins.Protocol.Ais.V1`.

## Main types

- **`AddinTestHost`:**
  - `StartAsync(configure, identity, hostServices)` builds an add-in with the
    SDK and runs it in the test process. `configure` does what the add-in's
    `Program` does. Its `IHostContext` reads `hostServices`, or has no host
    when that's `null`.
  - `StartProcessAsync(fileName, arguments, workingDirectory, readyTimeout, hostServices)`
    starts a program with `--uds <path>` and `S100_ADDIN_UDS_PATH`, gives it a
    new `S100_ADDIN_DATA_DIR`, and waits for `READY`. With `hostServices`, it
    sets `S100_ADDIN_HOST_UDS_PATH` and `S100_ADDIN_HOST_TOKEN` as SoundCharts
    does. Unlike SoundCharts, it passes on the rest of the test's environment.
    `Log` has its standard error.
  - `Channel` is the channel to the add-in. `CreateHostClient`,
    `CreateAisClient`, `CreatePositionClient`, `CreateSonarClient` and
    `CreateAlertsClient` make clients on it.
  - `CloseInputAndWaitForExitAsync` and `WaitForExitAsync` return a started
    program's exit code, or `null` if it didn't exit in time.
- **`AisTestClient`, `PositionTestClient`, `SonarTestClient`, `AlertsTestClient`:**
  a capability's calls. `SubscribeAsync` opens the stream and sends the
  subscribe command; `Open` opens it without one.
  `AlertsTestClient.AcknowledgeAsync` acknowledges an alert as the user does.
- **`FakeHostServices`:** stands in for SoundCharts' host services on a socket
  of its own, checking the token as SoundCharts does.
  - `OwnShip` (`SetFix`, `SetVessel`, `ClearFix`, `Set`), `Environment`
    (`SetChartedDepth`, `SetDepths`, `Calls`) and `View` (`Set`) hold what the
    add-in reads. A watch call gets the value now and each change.
  - `SetStatus(serviceId, status)` makes a service not granted
    (`PERMISSION_DENIED`) or not in the host (`UNIMPLEMENTED`), to test how
    the add-in copes.
- **`AddinTestStream<TEvent>`, `AddinTestDuplexStream<TCommand, TEvent>`:** a
  call. `NextAsync(timeout)` returns the next event, or `null` at the end of
  the call or the timeout; it throws the call's `RpcException`.
  `ReadForAsync`, `Discard`, `SendAsync` and `CompleteAsync` do what they say.
- **`AddinLifecycleConformance`, `AisProviderConformance`,
  `PositionProviderConformance`, `SonarProviderConformance`,
  `AlertsProviderConformance`:**
  `RunAsync(channel, …)` runs a suite and returns an `AddinConformanceReport`.
  A capability suite takes `AddinConformanceOptions`: the option values to
  send (`Config`) and how long to wait. On a busy computer, such as a CI
  runner, set a longer `ResponseTimeout`: it limits the waits for an answer,
  the first report and a command to take effect, and an add-in that is
  quicker isn't kept waiting.
- **`AddinConformanceReport`:** each check by name, with `Passed`, `Failures`
  and `ThrowIfFailed`, which throws an `AddinConformanceException` that lists
  the failures.

The AIS suite asks for boxes around the first position the add-in sends, so
the add-in must send at least one position for a subscription that covers
everywhere.

## Versions

| SDK release | Core protocol version | Suites |
|---|---|---|
| First release with this package | 1 | `AddinHost`, `ais.provider.v1`, `position.provider.v1`, `sonar.provider.v1`, `alerts.provider.v1` |

The package is released with the repository's other packages and shares
their version.
