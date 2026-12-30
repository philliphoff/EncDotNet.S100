# Create an add-in

This page builds an AIS add-in in C# with the add-in SDK: a program that
SoundCharts starts and that streams one synthetic vessel circling a point. Use
it as the starting point for an add-in that reads a real receiver or service.
For how add-ins work, see [Add-ins](addins.md).

To start from a template instead, install `EncDotNet.S100.Addins.Templates`
and run `dotnet new s100-addin`; see
[`EncDotNet.S100.Addins.Templates`](../src/EncDotNet.S100.Addins.Templates/README.md).
The template creates the project that steps 1 to 5 build by hand, and supports
`--capability ais`, `position`, `sonar`, `alerts`, `fleet` or `routes`. For a
complete `routes.provider.v1` example, see `tools/EncDotNet.S100.Addins.Routes.Sample`
in the repository.

## Prerequisites

- The [.NET 10 SDK](https://dotnet.microsoft.com/download).
- SoundCharts, to run the add-in. See [Getting started](getting-started.md#desktop-app).

## 1. Create the project

```bash
dotnet new console -n HarbourAis
cd HarbourAis
dotnet add package EncDotNet.S100.Addins.Sdk
dotnet add package EncDotNet.S100.Addins.Sdk.Ais
```

> [!NOTE]
> If the SDK packages aren't on NuGet yet, clone the
> [repository](https://github.com/philliphoff/EncDotNet.S100) and reference
> the projects instead, as the sample add-in in
> `tools/EncDotNet.S100.Addins.Ais.Sample` does. A package reference brings the
> options generator and the build targets with it; project references name them:
>
> ```xml
> <ItemGroup>
>   <ProjectReference Include="<clone>/src/EncDotNet.S100.Addins.Sdk/EncDotNet.S100.Addins.Sdk.csproj" />
>   <ProjectReference Include="<clone>/src/EncDotNet.S100.Addins.Sdk.Ais/EncDotNet.S100.Addins.Sdk.Ais.csproj" />
>   <ProjectReference Include="<clone>/src/EncDotNet.S100.Addins.Sdk.Generators/EncDotNet.S100.Addins.Sdk.Generators.csproj"
>                     OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
> </ItemGroup>
> <Import Project="<clone>/src/EncDotNet.S100.Addins.Sdk/build/EncDotNet.S100.Addins.Sdk.targets" />
> ```

## 2. Give the add-in an identity

Add these properties to `HarbourAis.csproj`, in its `<PropertyGroup>`:

```xml
<AddinId>example.harbour-ais</AddinId>
<Version>0.1.0</Version>
<AddinDisplayName>Harbour AIS</AddinDisplayName>
<AddinDescription>One synthetic vessel circling a point.</AddinDescription>
<AddinPublisher>Example Marine</AddinPublisher>
```

`AddinId` is required. It may use ASCII letters, digits, `.`, `-` and `_`, and
the build fails if it doesn't. The add-in reports its version from `Version`,
or from `AddinVersion` if you set it.

Each build writes `addin.json`, the file SoundCharts reads before it starts
the add-in, beside the program in `bin/`. It has this identity and the
capabilities and options of steps 3 to 5.

## 3. Declare the options

Options are the settings SoundCharts shows for the add-in. Declare them as a
`partial record` marked with `[AddinOptions]`. Create `HarbourOptions.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

namespace HarbourAis;

[AddinOptions]
public sealed partial record HarbourOptions
{
    [AddinOption("Latitude", Description = "The centre of the vessel's circle, in degrees.")]
    [Range(-90.0, 90.0)]
    public double Latitude { get; init; } = 47.6;

    [AddinOption("Longitude", Description = "The centre of the vessel's circle, in degrees.")]
    [Range(-180.0, 180.0)]
    public double Longitude { get; init; } = -122.35;

    [AddinOption("Update interval")]
    [Range(typeof(TimeSpan), "00:00:01", "00:01:00")]
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(2);

    [AddinOption("API key", Secret = true, Description = "Not used; shows how a secret option looks.")]
    public string? ApiKey { get; init; }
}
```

The SDK's source generator writes the rest of the record when you build:

- **Kinds** come from the property types. `double` is a number, `TimeSpan` a
  duration. A `string` is text, or a secret with `Secret = true`. `bool`,
  `int`, `long`, `Uri` and enums are supported too, and so are nullable
  versions of each.
- **Defaults** come from the property initializers. A secret can't have one.
- **Required options** are the `required` properties.
- **Checks:** reading a value checks its kind and any `[Range]`. For other
  rules, register an `IValidateOptions<HarbourOptions>` in the add-in's
  services.
- **`ToString`** shows `***` for a secret.

## 4. Serve the AIS capability

SoundCharts subscribes to the AIS capability once for each AIS input. For each
subscription, the SDK creates the provider, binds the options and calls
`RunAsync`, which reports targets until the subscription ends. Create
`HarbourAisProvider.cs`:

```csharp
using EncDotNet.S100.Addins.Sdk.Ais;

namespace HarbourAis;

public sealed class HarbourAisProvider : AisProvider<HarbourOptions>
{
    private const uint Mmsi = 366999001;

    protected override async Task RunAsync(IAisSession<HarbourOptions> session, CancellationToken cancellationToken)
    {
        var options = session.Options;
        session.SetStatus(AisProviderState.Streaming, "Circling.");
        await session.ReportAsync(
            new AisStaticData
            {
                Mmsi = Mmsi,
                Timestamp = DateTimeOffset.UtcNow,
                VesselName = "HARBOUR SAMPLE",
                ShipType = 52,
            },
            cancellationToken);

        for (var step = 0; !cancellationToken.IsCancellationRequested; step++)
        {
            var angle = step * Math.PI / 30;
            await session.ReportAsync(
                new AisPositionReport
                {
                    Mmsi = Mmsi,
                    Timestamp = DateTimeOffset.UtcNow,
                    Latitude = options.Latitude + (0.01 * Math.Sin(angle)),
                    Longitude = options.Longitude + (0.015 * Math.Cos(angle)),
                    SpeedOverGroundKnots = 6,
                    CourseOverGroundDegrees = (360 - (step * 6)) % 360,
                },
                cancellationToken);
            await Task.Delay(options.Interval, cancellationToken);
        }
    }
}
```

`session.Options` holds the values from the subscription. If one is missing
or wrong, the SDK ends the call before `RunAsync` with a message such as
`Latitude must be between -90 and 90.`

The SDK sends only what SoundCharts asked for: it drops positions outside the
areas the user is looking at, targets outside an MMSI filter, and static data
when the input doesn't want it. A provider for a busy feed can ask its source
for less instead: `session.Filter` has the current areas and MMSIs, and
`session.WaitForFilterChangeAsync` waits for the next. For the other members,
see [`EncDotNet.S100.Addins.Sdk.Ais`](../src/EncDotNet.S100.Addins.Sdk.Ais/README.md).

## 5. Write the program

Replace `Program.cs`:

```csharp
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Ais;
using HarbourAis;

var builder = AddinApplication.CreateBuilder(args);
builder.AddAisProvider<HarbourAisProvider>();

await using var app = builder.Build();
return await app.RunAsync();
```

`CreateBuilder` reads the identity from step 2. `AddAisProvider` serves the
AIS capability and registers `HarbourOptions`. `RunAsync` follows the host's
handshake:

- It listens on the socket SoundCharts passes, or on `--port`.
- It prints the `READY` line.
- It sends logging to standard error.
- It stops when standard input ends or SoundCharts calls `Shutdown`.

`builder.Services` is an ordinary service collection, for the add-in's own
services such as an `HttpClient`. The provider can take them in its
constructor.

## 6. Run it by hand

Build the add-in and start it on a free port:

```bash
dotnet run -- --port 0
```

It logs to standard error and prints its address on standard output:

```text
READY http://127.0.0.1:35595
```

Press Ctrl+C to stop it. While it runs, you can add the address in SoundCharts
as a **Remote endpoint** AIS input, which also lets you debug the add-in in your
editor.

## 7. Install it in SoundCharts

1. Publish the add-in into a folder of its own:

   ```bash
   dotnet publish -c Release -p:AddinPack=true
   ```

   The add-in's folder is `bin/addin/any/example.harbour-ais`, with the
   program and its `addin.json`:

   ```json
   {
     "id": "example.harbour-ais",
     "version": "0.1.0",
     "protocolVersion": 1,
     "displayName": "Harbour AIS",
     "description": "One synthetic vessel circling a point.",
     "publisher": "Example Marine",
     "executable": "dotnet",
     "arguments": [
       "HarbourAis.dll"
     ],
     "capabilities": [
       "ais.provider.v1"
     ],
     "options": [
       ...
     ]
   }
   ```

   Add `-p:AddinPackZip=true` to zip the folder too, into
   `bin/addin/example.harbour-ais-0.1.0-any.zip`.

2. In SoundCharts, choose **Settings**, then **Add-ins**, then
   **Open add-ins folder**, and copy the `example.harbour-ais` folder into it.
3. Choose **Refresh**. **Harbour AIS** appears as
   **New add-in · not run yet**.
4. Choose **Review…**, check the details, and choose **Run add-in**.
5. In the Library, under **Live feeds** > **AIS targets**, switch on the
   **Harbour AIS** input. The vessel appears near the latitude and longitude
   in its settings.

Any change to the add-in's files makes SoundCharts ask for a review again.
Publishing unchanged sources again gives the same files, so it doesn't. Make
changes in the project and publish again, rather than editing the installed
folder.

## Check it with s100

The [`s100` command-line tool](cli.md) checks an add-in folder the way
SoundCharts does. From the project folder:

```bash
dotnet build
s100 addin validate bin/Debug/net10.0
```

`addin validate` starts the add-in, completes the handshake and compares what
it says about itself with `addin.json`. It prints the fingerprint that
SoundCharts shows for review, and any error SoundCharts would refuse the
add-in for.

`addin probe` subscribes to the add-in and prints what it sends, one JSON
object a line:

```bash
s100 addin probe bin/Debug/net10.0 --option Latitude=47.6 --count 3
```

`s100 addin pack --zip` does step 7's publish.

## Run it in SoundCharts while you work

Reviewing the add-in after each rebuild gets in the way. Start SoundCharts
with your build output as an extra add-ins folder, and allow the add-in for
that run:

```bash
SoundCharts --addin-dir bin/Debug/net10.0 --allow-addin example.harbour-ais
```

SoundCharts looks in that folder before its own add-ins folder, so your build
replaces an installed copy. Switch the input on in the Library, as in step 7.
To debug the add-in, attach your editor's debugger to the `HarbourAis` process
that SoundCharts starts, or run the add-in yourself as in step 6 and add its
address as a remote endpoint.

A project made from the template has two launch profiles in
`Properties/launchSettings.json`:

- **Remote endpoint** runs the add-in with `--port 0`. `dotnet run` uses it,
  and it's the profile to debug: add the printed address in SoundCharts.
- **SoundCharts** starts SoundCharts with the two options above, in Visual
  Studio and Rider. Set the `SOUNDCHARTS_PATH` environment variable to the
  SoundCharts program first: on macOS, `SoundCharts.app/Contents/MacOS/SoundCharts`.

## Test the add-in

Add a test project next to the add-in's, with the testing package:

```bash
cd ..
dotnet new xunit -n HarbourAis.Tests
cd HarbourAis.Tests
dotnet add reference ../HarbourAis/HarbourAis.csproj
dotnet add package EncDotNet.S100.Addins.Sdk.Testing
```

`AddinTestHost.StartAsync` runs the add-in in the test process, on a socket of
its own. The conformance suites then check it as SoundCharts would talk to it:

```csharp
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Testing;
using HarbourAis;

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

The testing package also starts a published add-in as a program, and has a
client per capability to check what the add-in sends; see
[`EncDotNet.S100.Addins.Sdk.Testing`](../src/EncDotNet.S100.Addins.Sdk.Testing/README.md).

To test the options without starting anything, read the descriptors from
`HarbourOptions.Descriptors`, and bind values with
`new AddinOptionsBinder<HarbourOptions>([]).Bind(config)`, which returns the
options or the error messages.

## Serve the fleet capability

To supply externally managed fleets, vessel profiles and optional planned
voyage routes from a fleet management system, scaffold a `fleet.provider.v1`
add-in with the template:

```bash
dotnet new s100-addin -n MyFleetSync --capability fleet --addin-id example.fleet-sync --publisher "Example Marine"
```

The project references
[`EncDotNet.S100.Addins.Sdk.Fleet`](../src/EncDotNet.S100.Addins.Sdk.Fleet/README.md),
subclasses `FleetProvider<TOptions>`, and registers it with
`builder.AddFleetProvider<T>()`. Inside `RunAsync(IFleetSession<TOptions>
session, CancellationToken cancellationToken)`:

- call `session.PublishSnapshotAsync(fleets, voyages, syncedAt, cancellationToken)`
  for a full replacement snapshot, or `session.PublishUpdateAsync(delta,
  syncedAt, cancellationToken)` for incremental upserts and removals;
- wait for on-demand refreshes from SoundCharts' **Sync now** button with
  `session.WaitForRefreshAsync(cancellationToken)`;
- test protocol compliance with `FleetProviderConformance.RunAsync(host.Channel)`
  and `host.CreateFleetClient()` from `EncDotNet.S100.Addins.Sdk.Testing`, or
  from the command line with `s100 addin probe --capability fleet`.

In SoundCharts, connect the add-in from the **Vessels** panel via **Fleet
sources…** > **Add add-in** (or **Add remote endpoint** when running with
`--port 0`). See
[`tools/EncDotNet.S100.Addins.Fleet.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.Fleet.Sample)
for a complete working example.

## Read from SoundCharts

An add-in can read own ship, the charted depths, the maps and managed fleets
from SoundCharts through the [host services](addins.md#host-services). The
alerts template reads own ship and depths for a depth alarm:

```bash
dotnet new s100-addin -n DepthAlarm --capability alerts --addin-id example.depth-alarm --publisher "Example Marine"
```

`Program.cs` declares the services it reads, and serves the alerts capability:

```csharp
var builder = AddinApplication.CreateBuilder(args);
builder.UseHostServices(services => services.OwnShip().Environment());
builder.AddAlertProvider<DepthAlarmAlertProvider>();
```

`UseHostServices` lists `host.ownship.v1` and `host.environment.v1` in
`addin.json`, and SoundCharts asks the user to grant them when allowing the
add-in. The provider takes an `IHostContext` and reads through it:

```csharp
public sealed class DepthAlarmAlertProvider(IHostContext host) : AlertProvider<DepthAlarmOptions>
{
    protected override async Task RunAsync(IAlertSession<DepthAlarmOptions> session, CancellationToken cancellationToken)
    {
        await foreach (var ship in host.OwnShip.WatchAsync(session.Options.Interval, cancellationToken))
        {
            if (ship.Fix is not { } fix)
            {
                continue;
            }

            var sample = await host.Environment.SampleDepthAsync(fix.Latitude, fix.Longitude, cancellationToken: cancellationToken);
            if (HostDepths.Choose(sample) is { } depth && depth.DepthMetres < session.Options.LeastDepthMetres)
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

- `WatchAsync` sends own ship now and on each change.
- `HostDepths.Choose` picks the depth SoundCharts uses, with the water level
  when SoundCharts applied one.
- Raising the same alert again sends nothing; `Clear` removes it.

The user may not grant a service, and the add-in has no host when it runs by
hand. Check `host.Environment.GetStatusAsync()` first, and report anything
other than `Available` with `session.SetStatus(AlertsProviderState.Error, …)`
instead of failing. To show the alerts, switch on **Raise alerts** for the
add-in in **Settings**, **Add-ins**.

The [`tools/EncDotNet.S100.Addins.DepthAlarm.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.DepthAlarm.Sample)
project in the repository also looks ahead along the course, and takes the
draught from own ship.

To watch SoundCharts' managed fleets, vessel presence, assigned voyage
adherence, underway passage risk and active fleet alerts instead, declare
`host.fleet.v1` with `AddinHostServicesBuilder.Fleet()` and read through
`IHostContext.Fleet`:

```csharp
var builder = AddinApplication.CreateBuilder(args);
builder.UseHostServices(services => services.Fleet());
builder.AddAlertProvider<FleetWatchAlertProvider>();
```

Inside the provider, call `host.Fleet.GetAsync(cancellationToken)` or iterate
`host.Fleet.WatchAsync(TimeSpan.FromSeconds(1), cancellationToken)`. The
[`tools/EncDotNet.S100.Addins.FleetWatch.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.FleetWatch.Sample)
project combines `host.fleet.v1` with `alerts.provider.v1` and optional JSON
webhook forwarding for diverted, off-track and risky voyages.

### Test it with fake host services

`FakeHostServices` stands in for SoundCharts' services. Pass it to
`AddinTestHost`, then set what the add-in reads:

```csharp
await using var services = await FakeHostServices.StartAsync();
services.Environment.SetChartedDepth(3);
services.OwnShip.SetFix(50.8, -1.1);
await using var host = await AddinTestHost.StartAsync(
    builder => builder
        .UseHostServices(s => s.OwnShip().Environment())
        .AddAlertProvider<DepthAlarmAlertProvider>(),
    hostServices: services);

await using var stream = await host.CreateAlertsClient().SubscribeAsync();
var events = await stream.ReadForAsync(TimeSpan.FromSeconds(2));
Assert.Contains(events.SelectMany(e => e.Raised), alert => alert.Id == "shallow");
```

`services.SetStatus(AddinHostServices.EnvironmentV1, HostServiceStatus.NotGranted)`
tests the add-in without the depths, and `services.Fleet.Set(new HostFleetState { ... })`
drives `host.fleet.v1` watchers. `AlertsProviderConformance` checks the
alerts it sends.

## Run without dotnet

To publish a program that runs without .NET installed, publish it
self-contained for one platform:

```bash
dotnet publish -c Release -r win-x64 --self-contained -p:AddinPack=true
```

`addin.json` then starts the program itself, `HarbourAis.exe` here, and the
folder is `bin/addin/win-x64/example.harbour-ais`. You can publish for another
operating system than the one you build on. A single-file publish works the
same way.
