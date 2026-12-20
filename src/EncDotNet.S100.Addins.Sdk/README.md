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
builder.AddOptions<HarbourOptions>();
builder.AddCapability<HarbourAisProvider>(AddinCapabilities.AisProviderV1);

await using var app = builder.Build();
return await app.RunAsync();
```

`HarbourAisProvider` derives from `AisProvider.AisProviderBase` in
[`EncDotNet.S100.Addins.Protocol`](../EncDotNet.S100.Addins.Protocol/README.md)
and binds each subscription's options with
`AddinOptionsBinder<HarbourOptions>.BindOrThrow`.

## Main types

- **`AddinApplication`, `AddinApplicationBuilder`:** build and run the add-in.
  - `CreateBuilder(args)` reads the identity from the entry assembly.
  - `AddOptions<T>()` registers the options type.
  - `AddCapability<TService>(id)` serves a capability's gRPC service and lists it
    in the manifest.
  - `Services`, `Configuration` and `Logging` are the usual hosting builders.
  - `RunAsync` runs the handshake and returns the exit code: 1 when there's
    nowhere to listen.
  - `StartAsync` and `StopAsync` run the add-in without the handshake, for tests.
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
| First release with the SDK | 1 | Any, through `AddCapability`; `ais.provider.v1`, `position.provider.v1` and `sonar.provider.v1` are defined in the protocol package |

The SDK is released with the repository's other packages and shares their
version.
