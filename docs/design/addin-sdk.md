# Add-in SDK for .NET

> Status: **Built**. Step 1, hosting and options
> ([#2165](https://github.com/philliphoff/EncDotNet.S100/issues/2165)), step 2,
> capability packages and tests
> ([#2166](https://github.com/philliphoff/EncDotNet.S100/issues/2166)), step 3,
> build and template ([#2167](https://github.com/philliphoff/EncDotNet.S100/issues/2167)),
> and step 4, developer tools
> ([#2168](https://github.com/philliphoff/EncDotNet.S100/issues/2168)), are
> built; [As built](#as-built) lists where they differ from this proposal.
> Builds on
> [Target tracking, aggregated AIS and add-ins](ais-tracking-and-addins.md)
> and [Add-in discovery, consent and lifecycle](addins-discovery-and-trust.md).
> Nothing here changes the wire protocol or the host.
>
> The open questions of the first draft were settled on 2026-12-20; see
> [Decisions](#decisions).

An out-of-process add-in is a program that serves the
`encdotnet.s100.addins.v1.AddinHost` gRPC service and one or more capability
services, such as `ais.provider.v1`, over a Unix domain socket. Today an
author starts from `EncDotNet.S100.Addins.Protocol`, which has the generated
gRPC types and nothing else. This note proposes a set of .NET packages that
handle the parts every add-in repeats, so that an add-in's code is about its
data.

## Problem

The reference add-in, `tools/EncDotNet.S100.Addins.Ais.Sample/Program.cs`, is
489 lines. Most of them would be the same in any add-in:

- **Transport and handshake.** Read `--uds`, `--port` or
  `S100_ADDIN_UDS_PATH`; delete a stale socket file; configure Kestrel for
  HTTP/2 on the socket or port; print `READY <address>`; stop when stdin
  reaches end of file.
- **Lifecycle service.** `GetManifest`, `ValidateConfig`, `CheckHealth` and
  `Shutdown`, where `Shutdown` stops the application.
- **A manifest in two places.** Identity, capabilities and options are in
  `addin.json` and again in `GetManifest`. `OutOfProcAddinHost` rejects an
  add-in whose two copies disagree, so a missed edit shows up only at launch.
- **Options as strings.** Configuration arrives as `map<string, string>`. Each
  add-in parses and checks every value itself, and writes the same rules again
  in `ValidateConfig`.
- **Bidirectional streams.** Each capability's `Stream` call needs: a check
  that the first command is `Subscribe`; a background task that reads later
  commands (`UpdateArea`, `UpdateMmsis`, `UpdateRequest`); a lock around the
  filter they change; the fallback from `areas` to the single `area` an older
  host sends; a token linked to both the call and application shutdown; and
  cleanup of the reader task.

Some rules are easy to break and aren't visible in the generated types:

- gRPC doesn't allow two writes to one response stream at the same time. An
  add-in that reports from several threads has to queue its writes.
- The host fingerprints every file in the add-in folder. An add-in that writes
  state there, rather than to `S100_ADDIN_DATA_DIR`, changes its fingerprint,
  and the user has to review it again.
- Every rebuild also changes the fingerprint, so a developer is asked to
  review their own add-in after each build.

## Goals and constraints

- An add-in written with the SDK contains its identity, its options, and the
  code that produces its data. The SDK provides the rest.
- The manifest is written once. `addin.json` and `GetManifest` are generated
  from the same source.
- The wire protocol, `addin.json` schema, trust model and host don't change.
  An SDK add-in and a hand-written one look the same to the host.
- Native AOT and trimming keep working. `WebApplication.CreateSlimBuilder` and
  `Grpc.AspNetCore` support AOT; the SDK mustn't add reflection, so option
  binding is source-generated.
- .NET is the first language. The handshake and the conformance tests are the
  contract that other languages' SDKs would follow.

## Packages

| Package | Contents |
|---|---|
| `EncDotNet.S100.Addins.Sdk` | `AddinApplication` (transport, handshake, lifecycle service, logging to stderr, stdin watch), typed options and their binding and validation, `IAddinEnvironment`, health reporting |
| `EncDotNet.S100.Addins.Sdk.Ais` | `AisProvider<TOptions>`, `IAisSession<TOptions>` and the AIS records |
| `EncDotNet.S100.Addins.Sdk.Position` | `PositionProvider<TOptions>`, `IPositionSession<TOptions>` and the position records |
| `EncDotNet.S100.Addins.Sdk.Sonar` | `SonarProvider<TOptions>`, `ISonarSession<TOptions>` and the sonar records |
| `EncDotNet.S100.Addins.Sdk.Build` | MSBuild targets and the source generator: the options schema, `addin.json` and the add-in folder on publish |
| `EncDotNet.S100.Addins.Sdk.Testing` | `AddinTestHost`, a test client per capability, and a conformance suite per capability |
| `EncDotNet.S100.Addins.Templates` | `dotnet new s100-addin` |

Each further capability adds one `Sdk.<Capability>` package, as
`sonar.provider.v1` ([Sonar inputs](sonar-inputs.md#add-ins)) did.

Reading SoundCharts' own ship, depths and other context from an add-in is a
protocol and host change, proposed separately in
[Add-in host-context services](addin-host-context.md). The SDK side of it is
`IHostContext`.

The SDK packages are released with the repository's other packages and share
their version, which comes from the release tag. Each SDK package README has
a table of the core `protocolVersion` and the capability versions that each
release serves.

## Proposed API

The examples show the intended shape. Names aren't final.

### Application

```csharp
var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddHttpClient<SpireClient>();
builder.AddAisProvider<SpireAisProvider>();
await builder.Build().RunAsync();
```

`AddinApplication.CreateBuilder` wraps `WebApplication.CreateSlimBuilder` and:

- listens on the socket from `--uds` or `S100_ADDIN_UDS_PATH`, or on
  `--port` for a remote endpoint on this computer (`--port 0` picks a free
  port of 127.0.0.1);
- sends all logging to stderr, which the host forwards to its `ILogger`, and
  keeps stdout for the `READY` line;
- prints `READY <address>` once Kestrel accepts connections;
- stops the application when stdin reaches end of file or `Shutdown` is
  called;
- maps `AddinHost`. `GetManifest` returns the generated manifest, with each
  registered capability's identifier.

`IAddinEnvironment` gives the add-in its `AddinId`, its `DataDirectory` (from
`S100_ADDIN_DATA_DIR`, or a folder under the user's temporary directory when
run by hand) and whether it was started on a socket or a port.

`CheckHealth` reports the registered ASP.NET Core `IHealthCheck` results:
Healthy is `SERVING_STATUS_SERVING`, Degraded is `SERVING_STATUS_DEGRADED`
and Unhealthy is `SERVING_STATUS_NOT_SERVING`. With no checks registered, the
add-in reports serving.

### Identity

Identity comes from the project file:

```xml
<PropertyGroup>
  <AddinId>acme.spire-ais</AddinId>
  <AddinDisplayName>Spire AIS</AddinDisplayName>
  <AddinDescription>AIS targets from the Spire Maritime API.</AddinDescription>
  <AddinPublisher>Acme Marine</AddinPublisher>
  <Version>1.2.0</Version>
</PropertyGroup>
```

The build checks `AddinId` against the host's rule (`[A-Za-z0-9._-]`, no
`..`) and fails if it doesn't match.

### Options

An options record declares the add-in's settings:

```csharp
[AddinOptions]
public sealed partial record SpireOptions
{
    [AddinOption("API key", Secret = true, EnvironmentVariable = "SPIRE_TOKEN")]
    public required string ApiKey { get; init; }

    [AddinOption("Poll interval")]
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(10);

    [AddinOption("Region")]
    public SpireRegion Region { get; init; } = SpireRegion.Global;
}
```

From it, the source generator writes:

- the `OptionFieldSchema` list and the default values for `GetManifest` and
  `addin.json`. The kind follows the property type: `string` is text, `bool`
  boolean, integers integer, `double` number, `TimeSpan` duration, `Uri` URL,
  and an enum is a choice of its member names. `required` sets `required`.
- a binder from the configuration map to the record;
- `ValidateConfig`, from the binder's errors, including `[Range]`, and any
  `IValidateOptions<SpireOptions>` the add-in registers.

`[Range]` is the only DataAnnotations attribute the generator applies: it
writes the comparison itself, because `RangeAttribute` with a type operand
isn't safe to trim. Other rules go in an `IValidateOptions<T>`.

The generator refuses a default value on a secret, as the host does, and
writes a `ToString` that hides secret values so they don't reach the log.

The options record is the configuration of one subscription. The host sends
it again with each `Subscribe`, and the session binds it then.

### AIS provider

```csharp
public sealed class SpireAisProvider(SpireClient client) : AisProvider<SpireOptions>
{
    public override AisProviderFeatures Features =>
        AisProviderFeatures.AreaFilter | AisProviderFeatures.LiveAreaUpdate;

    protected override async Task RunAsync(IAisSession<SpireOptions> session, CancellationToken cancellationToken)
    {
        session.SetStatus(AisStreamState.Streaming, "Connected to Spire.");
        await foreach (var message in client.StreamAsync(session.Options.Region, cancellationToken))
        {
            if (session.Filter.Accepts(message.Mmsi, message.Position))
            {
                session.Report(message.ToPositionReport());
            }
        }
    }
}
```

The SDK runs `RunAsync` once for each `Stream` call, after a valid
`Subscribe`. The session provides:

- `Options`: the bound, validated options record.
- `Subscription`: what the host asked for, such as whether to include static
  data.
- `Filter`: the current areas and MMSIs. The SDK applies `UpdateArea` and
  `UpdateMmsis` to it as they arrive. `Accepts` handles areas that cross the
  antimeridian. `WaitForChangeAsync` lets an add-in whose upstream service
  takes a query area send a new query when the area changes.
- `Report` methods for positions, static data and lost targets. They can be
  called from any thread. The SDK queues them and writes `AisServerBatch`
  messages from one writer, at most every `BatchInterval` (default 200 ms)
  or every `MaxBatchSize` reports. When the queue is full, `Report` waits.
- `SetStatus`, which goes out with the next batch.

The SDK answers `GetCapabilities` from `Features`, ignores heartbeats, and
ends `RunAsync` through the token when the call ends or the application
stops.

`RunAsync` has an alternative for simulators and replays: override
`ReadAsync(IAisSession<TOptions>, CancellationToken)` to return an
`IAsyncEnumerable<AisEvent>`. The SDK applies the filter and writes the
events.

### Position provider

`PositionProvider<TOptions>` works in the same way, with `ReportFix`,
`ReportHeading` and `SetStatus`. `session.MinUpdateInterval` reflects the
host's `UpdateRequest` commands. The SDK answers `GetCurrentPosition` with the
last fix the add-in reported, unless the add-in overrides it, and reports
`SupportsOneShotQuery` to match.

### Records and generated types

The capability packages expose their own records, such as `AisPositionReport`
and `PositionFix`, and map them to the protobuf messages. They follow
[API conventions](api-conventions.md), including quantity types where the
library has them. This keeps an add-in's code the same if a later capability
version changes the messages, and gives one place to check values, such as a
latitude out of range. `session.Raw` gives access to the generated types for
a field the records don't have yet.

The SDK records don't reuse the library's, such as `AisMessage` in
`EncDotNet.S100.DynamicSources.Ais`. That package depends on Core, Nmea and
Tracking, which an add-in doesn't need, and a provider class isn't meant to
run inside SoundCharts. See [Decisions](#decisions).

### Capability versions

A capability gets a new version, such as `ais.provider.v2`, only for a change
that an existing host or add-in can't read. Adding an optional field to a
message is compatible and stays in the same version, and the SDK records grow
by adding members.

When a capability has two versions, one provider class serves both. The
capability package maps the records to each version's messages, the manifest
lists both identifiers, and the host uses the highest version it supports.
The SDK builds this mapping when the second version exists, not before.

### Shared streaming core

The AIS and position packages are built on one internal base,
`StreamingCapability<TCommand, TEvent, TSession>`. It reads commands, keeps
the session state, owns the single writer and handles cancellation. A new
streaming capability writes a session type and its mapping. A capability with
only unary calls, such as a pick contributor, uses a simpler base.

## Build and publish

`EncDotNet.S100.Addins.Sdk.Build` adds two things to the build:

- **`addin.json`**, written to the output folder from the project properties,
  the registered capabilities and the options schema. `executable` and
  `arguments` follow how the add-in was published: `dotnet` and the
  assembly's file name for a framework-dependent build, or the program's file
  name for a self-contained or native AOT build. To know the capabilities at
  build time, the generator reads the `Add<Capability>Provider<T>` calls, or
  an `[assembly: AddinCapability]` attribute for a capability registered
  another way.
- **`dotnet publish -p:AddinPack=true`**, which writes the add-in folder ready
  to copy into the add-ins folder, and optionally a `.zip` of it. The publish
  sets `Deterministic` and leaves out files that would change between
  identical builds, so a rebuild without changes keeps its fingerprint.

At startup in a Debug build, `AddinApplication` compares the generated
manifest with the `addin.json` next to it and logs any difference. This
catches a hand-edited `addin.json`.

## Developer loop

- **Run from the IDE.** The template adds a launch profile that starts
  SoundCharts with the build output as an add-ins folder and
  `--allow-addin <id>`, so a rebuild doesn't ask for review. SoundCharts reads
  add-ins from its data folder and from `AisOverlaySettings.AddinDirectories`
  today; this needs a general `--addin-dir <PATH>` option on the viewer.
- **Attach a debugger.** A second profile runs the add-in with `--port 0`.
  The developer adds the printed address as a remote endpoint in SoundCharts.
- **`s100 addin` commands.**
  - `s100 addin validate <folder>` reads `addin.json` with `AddinDiscovery`,
    starts the add-in with `OutOfProcAddinHost`, completes the handshake and
    compares `GetManifest` with `addin.json`. It uses the host's own code, so
    it reports the errors SoundCharts would.
  - `s100 addin probe <folder-or-address> --capability <id>` connects to an
    add-in, subscribes with the given options and prints what arrives, as
    `AisEndpointProbe` and `PositionEndpointProbe` do for one capability
    each.
  - `s100 addin pack` runs the publish above for a project.

## Testing

```csharp
await using var host = await AddinTestHost.StartAsync<Program>(
    options => options.Config["ApiKey"] = "test");

var ais = host.Ais();
await ais.SubscribeAsync(area: PugetSound);
var batch = await ais.NextBatchAsync();
Assert.All(batch.Positions, p => Assert.True(PugetSound.Contains(p.Position)));

await AisProviderConformance.RunAsync(host);
```

`AddinTestHost` starts the add-in in the test process on a real socket, so the
test covers the transport too. `StartProcessAsync` starts a published add-in
as a child process through `OutOfProcAddinHost`, as SoundCharts would.

`host.Channel` is a `GrpcChannel` to the add-in. A host-side test wraps it in
the host's own client, such as `GrpcAisMessageSource`, to run the code
SoundCharts uses against an SDK add-in without a child process.

Each conformance suite checks the behaviour the host depends on but the
`.proto` files don't state. For `ais.provider.v1`:

- the first command must be `Subscribe`, and anything else ends the call with
  `InvalidArgument`;
- reports respect the areas and MMSIs, including after `UpdateArea` and
  `UpdateMmsis`;
- an add-in that receives only `area` treats it as one area;
- a status arrives before or with the first batch;
- the add-in exits when stdin reaches end of file, and after `Shutdown`.

The host's own tests in `tests/EncDotNet.S100.Addins.Tests` can then run the
conformance suites against the sample add-in, so the host and the SDK check
the same rules.

## Alternatives considered

- **Leave authors with `Addins.Protocol` and a fuller sample.** A sample can be
  copied, but every copy then has to be kept up to date by hand, and
  `addin.json` still has to match `GetManifest`.
- **Load add-in assemblies into SoundCharts.** This would remove the
  transport, but loses crash isolation, the scrubbed environment and the
  per-add-in trust review, and ties add-ins to the viewer's .NET and package
  versions. [Data source and pick extensions](data-source-and-pick-extensions.md)
  §2.5 already leaves runtime assembly loading out of scope.
- **Generate `addin.json` at run time from `GetManifest`.** The host must read
  the manifest without starting the program, so `addin.json` has to exist
  before the first run. Generating it at build time keeps that rule.
- **Bind options by reflection.** Simpler to write, but breaks trimming and
  native AOT, which give the smallest add-in to install.

## Decisions

The questions left open in the first draft were settled on 2026-12-20.

1. **In-process providers.** A provider class runs only out of process. The
   SDK records stay separate from the library's, so an add-in doesn't depend
   on Core, Nmea or Tracking. Host-side tests reach an add-in through
   `AddinTestHost.Channel` and the host's own gRPC client. See
   [Records and generated types](#records-and-generated-types).
2. **Capability versions.** A new capability version is only for a breaking
   change, records grow by adding members, and one provider class serves
   every version of its capability. The per-version mapping is built when a
   second version exists. See [Capability versions](#capability-versions).
3. **SDK version.** The SDK is released with the repository's other packages
   and shares their version. Each SDK package README lists the protocol and
   capability versions its release serves. See [Packages](#packages).
4. **Protocol reference.** The handshake is spread across the protocol
   README, two design notes and the AIS tracking guide, and leaves out the
   `READY` line's address, socket path limits and Unix domain sockets on
   Windows, exit codes, the host's timeouts, the environment variables that
   survive the scrub, and `--port` mode. Step 2 writes a reference page,
   `docs/addin-protocol.md`, that states them for an add-in in any language.
   The conformance suites test the same rules.

## As built

The steps differ from the proposal above in these ways:

- **Shared streaming core.** It's a set of public helpers in
  `EncDotNet.S100.Addins.Sdk.Streaming`, not a base class:
  `AddinEventQueue<TItem, TStatus>` batches events and keeps the latest
  status, and `AddinStreams` reads commands and runs a provider against the
  queue. Each capability package writes its own session, mapping and call.
- **Units.** The records use `double` with the unit in the name, such as
  `SpeedOverGroundKnots`, not quantity types: those are in Core, which an
  add-in doesn't reference.
- **Features.** There's no `Features` flags property. The SDK applies the
  area and MMSI filter itself, so `GetCapabilities` always reports filter
  support; the provider overrides virtual properties for the rest, such as
  `ReportsLostTargets`, `MaxAreaSpanDegrees` or `ProvidesHeading`.
- **Filtering.** The SDK drops reports the filter or the subscription doesn't
  want, so a provider doesn't have to call `Filter.Accepts`. It can still use
  `Filter` and `WaitForFilterChangeAsync` to ask its source for less.
- **Position queries.** `GetCurrentPositionAsync` is a provider override
  that's given the latest fix of a running subscription. Returning `null`
  ends the call with `UNIMPLEMENTED`, which the host answers by subscribing.
- **Sonar.** `EncDotNet.S100.Addins.Sdk.Sonar` was added in step 2.
- **Testing.** `AddinTestHost.StartAsync` takes a delegate that configures the
  builder, rather than a `Program` type. `StartProcessAsync` starts the
  program itself, as the host does, rather than through
  `OutOfProcAddinHost`, so the testing package doesn't depend on the host.
  Each conformance suite takes a channel and returns a report of named
  checks, so it works with an add-in in any language. `EncDotNet.S100.Addins.Tests`
  runs the suites against the sample add-ins through `OutOfProcAddinHost`.
- **No `Sdk.Build` package.** The build targets are in
  `EncDotNet.S100.Addins.Sdk`, which already carried the identity targets.
- **Capabilities at build time.** Rather than have the generator find the
  `Add<Capability>Provider<T>` calls, the build runs the built add-in with
  `--write-manifest`, and it writes the manifest it reports at run time. That
  covers capabilities registered with `AddCapability` too, and needs no
  `[assembly: AddinCapability]`. A self-contained add-in is built once more,
  framework-dependent, to run it, since it may be for another operating system.
  `AddinArgument` items are the arguments the host passes, such as one that
  turns on a capability.
- **Startup check.** It runs in every build, not only Debug, and logs a
  warning for each difference. The SDK is a package built in Release, so it
  can't tell how the add-in was built.
- **Template.** `dotnet new s100-addin` takes `--capability ais|position|sonar`,
  `--addin-id` and `--publisher`. The template's projects reference the SDK
  packages of the template package's own version. CI checks it with
  `tools/package-check/check-addin-template.sh` against the freshly packed
  packages: it builds each capability, starts it, and checks that a clean
  rebuild publishes the same files.
- **`--addin-dir`.** A folder given with `--addin-dir` is searched before
  SoundCharts' own add-ins folder, so a developer's build replaces an
  installed copy with the same id. Like any search folder, it may be an
  add-in's own folder, so it can be the build output.
- **Launch profiles.** The template's **SoundCharts** profile is an
  `Executable` profile that runs the program `SOUNDCHARTS_PATH` names, so it
  works in Visual Studio and Rider but not with `dotnet run`, which uses the
  **Remote endpoint** profile.
- **`s100 addin validate`** also computes the fingerprint and asks for the
  add-in's health. Differences beyond what the host refuses are warnings, and
  only errors fail it, with exit code `11`.
- **`s100 addin probe`** uses the generated gRPC clients rather than the
  host's capability sources, so it prints the messages as the add-in sends
  them, as JSON lines, before the host's checks and conversions.
- **`s100 addin pack`** evaluates the project first, to refuse one without an
  `AddinId` before building it, then runs `dotnet publish -p:AddinPack=true`.

## Work breakdown

1. **Hosting and options** ([#2165](https://github.com/philliphoff/EncDotNet.S100/issues/2165)). `EncDotNet.S100.Addins.Sdk` with
   `AddinApplication`, `IAddinEnvironment`, health, and the options source
   generator. Rewrite the sample add-in on it.
2. **Capability packages and tests** ([#2166](https://github.com/philliphoff/EncDotNet.S100/issues/2166)). `Sdk.Ais`, `Sdk.Position` and `Sdk.Sonar` on the shared
   streaming core, `Sdk.Testing` with the conformance suites, and the
   `docs/addin-protocol.md` reference page. Run the suites from
   `EncDotNet.S100.Addins.Tests`.
3. **Build and template** ([#2167](https://github.com/philliphoff/EncDotNet.S100/issues/2167)). Build targets for `addin.json` and the publish step,
   and the `dotnet new s100-addin` template.
4. **Developer tools** ([#2168](https://github.com/philliphoff/EncDotNet.S100/issues/2168)). `--addin-dir` on the viewer, the template's launch
   profiles, and `s100 addin validate`, `probe` and `pack`.
