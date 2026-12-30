# EncDotNet.S100.Addins.Sdk

Writes an EncDotNet.S100 out-of-process add-in in .NET. Reference it from the
add-in's own program, not from a host. It handles what every add-in repeats:

- listening on the socket the host passes, or on a port;
- the `READY` handshake;
- the `AddinHost` lifecycle service;
- typed options and their checks;
- logging to standard error;
- stopping when the host goes away.

The add-in's own code then only serves its capabilities.

For how add-ins work, see [Add-ins](../../docs/addins.md). For a step-by-step
example, see [Create an add-in](../../docs/create-an-addin.md).

## Install

```bash
dotnet add package EncDotNet.S100.Addins.Sdk
```

The package includes the options source generator (as an analyzer) and the
MSBuild targets that read the add-in's identity, so it needs nothing else. A
project inside this repository references the projects instead; see
`tools/EncDotNet.S100.Addins.Ais.Sample/EncDotNet.S100.Addins.Ais.Sample.csproj`.

To create an add-in project, use the `s100-addin` template in
[`EncDotNet.S100.Addins.Templates`](../EncDotNet.S100.Addins.Templates/README.md).

## Example

```xml
<PropertyGroup>
  <AddinId>example.harbour-ais</AddinId>
  <Version>0.1.0</Version>
  <AddinDisplayName>Harbour AIS</AddinDisplayName>
</PropertyGroup>
```

```csharp
[AddinOptions]
public sealed partial record HarbourOptions
{
    [AddinOption("Update interval")]
    [Range(typeof(TimeSpan), "00:00:01", "00:01:00")]
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(2);

    [AddinOption("API key", Secret = true)]
    public string? ApiKey { get; init; }
}
```

```csharp
var builder = AddinApplication.CreateBuilder(args);
builder.AddAisProvider<HarbourAisProvider>();

await using var app = builder.Build();
return await app.RunAsync();
```

`HarbourAisProvider` derives from `AisProvider<HarbourOptions>` in
[`EncDotNet.S100.Addins.Sdk.Ais`](../EncDotNet.S100.Addins.Sdk.Ais/README.md),
which registers the options too.

## Capability packages

| Package | Capability |
|---|---|
| [`EncDotNet.S100.Addins.Sdk.Ais`](../EncDotNet.S100.Addins.Sdk.Ais/README.md) | `ais.provider.v1` |
| [`EncDotNet.S100.Addins.Sdk.Position`](../EncDotNet.S100.Addins.Sdk.Position/README.md) | `position.provider.v1` |
| [`EncDotNet.S100.Addins.Sdk.Sonar`](../EncDotNet.S100.Addins.Sdk.Sonar/README.md) | `sonar.provider.v1` |
| [`EncDotNet.S100.Addins.Sdk.Alerts`](../EncDotNet.S100.Addins.Sdk.Alerts/README.md) | `alerts.provider.v1` |
| [`EncDotNet.S100.Addins.Sdk.Fleet`](../EncDotNet.S100.Addins.Sdk.Fleet/README.md) | `fleet.provider.v1` |
| [`EncDotNet.S100.Addins.Sdk.Testing`](../EncDotNet.S100.Addins.Sdk.Testing/README.md) | Tests and conformance suites for all of them |

For a capability without a package, serve its gRPC service from
[`EncDotNet.S100.Addins.Protocol`](../EncDotNet.S100.Addins.Protocol/README.md)
with `AddCapability`, and bind each call's options with
`AddinOptionsBinder<T>.BindOrThrow`. The `EncDotNet.S100.Addins.Sdk.Streaming`
namespace has the parts the capability packages share.

## Main types

- **`AddinApplication`, `AddinApplicationBuilder`:** build and run the add-in.
  - `CreateBuilder(args)` reads the identity from the entry assembly.
  - `AddOptions<T>()` registers the options type. An add-in has one: calling
    it again with the same type does nothing, and with another type throws.
    A capability package's `Add…Provider` calls it for the provider's options.
  - `AddCapability<TService>(id)` serves a capability's gRPC service and lists it
    in the manifest.
  - `UseHostServices(services => services.OwnShip().Environment().View().Fleet())`
    lists the host services the add-in reads in the manifest and
    `addin.json`, and registers `IHostContext` to read them; see
    [Host context](#host-context). `AddHostService(id)` lists one by its
    identifier.
  - `Services`, `Configuration` and `Logging` are the usual hosting builders.
  - `RunAsync` runs the handshake and returns the exit code: 1 when there's
    nowhere to listen.
  - `StartAsync` and `StopAsync` run the add-in without the handshake, for tests.
  - `CreateManifestJson(executable, arguments)` returns the add-in's
    `addin.json`, and `CompareWithManifestJson(json)` lists how an existing
    one differs.
- **`AddinIdentity`:** the identifier, version, display name, description and
  publisher. The SDK's MSBuild targets write them into the assembly from the
  `AddinId`, `AddinVersion` (default `Version`), `AddinDisplayName`,
  `AddinDescription` and `AddinPublisher` properties. The build fails with
  `S100ADDIN100` if `AddinId` breaks the host's rule
  (`AddinIdentifiers.IsValid` in the protocol package).
- **`[AddinOptions]`, `[AddinOption]`:** mark a `partial record` and its option
  properties. The generator implements `IAddinOptions<T>` on the record:
  - **`Descriptors`:** each option's name, label, kind, whether it's required,
    its environment variable, its choices and its default, taken from the
    property initializer.
  - **Binding** from the host's configuration map, in the invariant culture,
    with `[Range]` checks.
  - **`ToString`**, which hides a secret.

  The generator reports `S100ADDIN001` to `S100ADDIN007` for declarations it
  can't use, such as an unsupported type or a secret with a default.
- **`AddinNoOptions`:** the options type of an add-in without options.
- **`IAddinProvider`:** implemented by the capability packages' provider base
  classes, so that `Add…Provider` can register the provider's options.
- **`EncDotNet.S100.Addins.Sdk.Streaming`:** for a new capability package.
  `AddinEventQueue<TItem, TStatus>` batches events and keeps the latest
  status, with `AddinStreamOptions` for the batch interval, size and
  capacity. `AddinStreams` reads a call's subscribe command and later
  commands, ties the call to the add-in's lifetime, and runs a provider
  against the queue.
- **`AddinOptionsBinder<T>`:** binds and validates options. It also runs every
  `IValidateOptions<T>` in the services. `ValidateConfig` uses it, and so
  should a capability, on the configuration in each subscribe command.
- **`IAddinEnvironment`:** the add-in's identifier and transport, and
  `DataDirectory`, a folder it may write to. The host's
  `S100_ADDIN_DATA_DIR` is used when the host sets it. Don't write to the
  add-in's own folder: the host fingerprints it.
- **Health:** `CheckHealth` reports the ASP.NET Core health checks registered
  with `builder.Services.AddHealthChecks()`. Healthy is serving, degraded is
  degraded, and unhealthy is not serving.

## Host context

`IHostContext` reads what SoundCharts knows, through the
[host services](../../docs/addin-protocol.md#host-services). Declare the
services with `UseHostServices`, then take `IHostContext` in a provider's
constructor:

```csharp
builder.UseHostServices(services => services.OwnShip().Environment());
```

| Member | Service | Calls |
|---|---|---|
| `OwnShip` | `host.ownship.v1` | `GetAsync`, `WatchAsync(minimumInterval)`: `OwnShipState` with the fix and the vessel |
| `Environment` | `host.environment.v1` | `SampleDepthAsync(points, time)` or `SampleDepthAsync(latitude, longitude, time)`: a `DepthSample` per point; the first also names the datasets round the points that SoundCharts has open but couldn't read (`DatasetsNotRead`) |
| `View` | `host.view.v1` | `GetAsync`, `WatchAsync(minimumInterval)`: `ViewState` with each map and the palette |
| `Fleet` | `host.fleet.v1` | `GetAsync`, `WatchAsync(minimumInterval)`: `HostFleetState` with managed fleets, vessels, voyages and active fleet alerts |

The calls return the protocol's messages from
[`EncDotNet.S100.Addins.Protocol`](../EncDotNet.S100.Addins.Protocol/README.md).
The context connects to the socket in `S100_ADDIN_HOST_UDS_PATH` and sends
`S100_ADDIN_HOST_TOKEN` with every call; `AddinHostContextOptions` overrides
both.

Each member's `GetStatusAsync` says whether the add-in can call it, as a
`HostServiceAvailability`:

| Value | Meaning | A call |
|---|---|---|
| `Available` | Served and granted | Answers |
| `NotGranted` | The user didn't grant it | Throws `RpcException` with `PERMISSION_DENIED` |
| `NotInHost` | This host doesn't serve it | Throws `RpcException` with `UNIMPLEMENTED` |
| `NotDeclared` | The add-in didn't declare it | Throws `RpcException` with `PERMISSION_DENIED` |
| `NoHost` | Run by hand, or as a remote endpoint | Throws `InvalidOperationException` |

The host is asked once, with `HostInfo.GetServices`. Check the status when a
call starts, and report a service that isn't available in the provider's
status rather than failing.

`HostDepths.Choose(sample)` picks the depth SoundCharts uses at a point: the
value the host marks preferred (S-102 first, then a dredged area, a depth area
and a sounding, from the finest chart), with the water level added when the
host applied it. It never picks the sonar; `HostDepths.Sonar(sample)` returns
the sonar's value, if any. It returns `null` where nothing is charted.

## addin.json and publishing

The host reads `addin.json` before it starts an add-in. The SDK's build
writes it after each build, beside the program, and after each publish, into
the publish folder. It runs the built add-in with
`--write-manifest <path> --manifest-executable <program>` and a
`--manifest-argument <argument>` for each argument, and the add-in writes the
identity, capabilities and options it reports in `GetManifest`. The file
can't disagree with the add-in.

How `addin.json` starts the add-in follows how it was built:

| Build | `executable` | `arguments` |
|---|---|---|
| Framework-dependent | `dotnet` | The assembly's file name |
| Self-contained, single-file, or native AOT publish | The program's file name, with `.exe` for a Windows runtime identifier | None |

A self-contained add-in for another operating system can't run on the
computer that builds it, so the SDK builds it framework-dependent once more,
under `obj/`, to write the manifest.

| Property or item | Use |
|---|---|
| `AddinGenerateManifest` | `false` to write `addin.json` by hand. It's on for a program with an `AddinId`. |
| `AddinArgument` items | Arguments the host passes to the add-in, in order. They're passed when the manifest is written too, so the add-in reports the same capabilities. |
| `AddinPack` | `true` with `dotnet publish`: publishes into `<AddinPackDir>/<AddinId>/`, a folder to copy into SoundCharts' add-ins folder. The folder is emptied first. |
| `AddinPackDir` | Where `AddinPack` puts the add-in's folder; `bin/addin/<runtime identifier or any>/` by default. |
| `AddinPackZip` | `true` to zip `AddinPackDir` too, into `AddinPackZipFile`; by default `bin/addin/<id>-<version>-<runtime identifier or any>.zip`. |

Builds are deterministic, so publishing unchanged sources again gives the same
files, and SoundCharts doesn't ask for a new review.

When `RunAsync` finds an `addin.json` beside the program, it logs a warning
for each way the file differs from the add-in, such as an option's default.
That catches a file edited by hand or left from an older build.

## Options

| Property type | Option kind |
|---|---|
| `string` | Text, or secret with `Secret = true` |
| `bool` | Boolean |
| `int`, `long` | Integer |
| `double` | Number |
| `TimeSpan` | Duration, such as `00:00:10` |
| `Uri` | URL (absolute) |
| An enum | Choice of its member names, matched without regard to case |

Nullable versions of each are supported. A blank value counts as missing.

## Versions

| SDK release | Core protocol version | Capabilities |
|---|---|---|
| First release with the SDK | 1 | Any, through `AddCapability`; `ais.provider.v1`, `position.provider.v1` and `sonar.provider.v1` through the capability packages |

The SDK is released with the repository's other packages and shares their
version.
