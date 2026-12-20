# Create an add-in

This page builds an AIS add-in in C# with the add-in SDK: a program that
SoundCharts starts and that streams one synthetic vessel circling a point. Use
it as the starting point for an add-in that reads a real receiver or service.
For how add-ins work, see [Add-ins](addins.md).

## Prerequisites

- The [.NET 10 SDK](https://dotnet.microsoft.com/download).
- SoundCharts, to run the add-in. See [Getting started](getting-started.md#desktop-app).

## 1. Create the project

```bash
dotnet new console -n HarbourAis
cd HarbourAis
dotnet add package EncDotNet.S100.Addins.Sdk
```

> [!NOTE]
> If `EncDotNet.S100.Addins.Sdk` isn't on NuGet yet, clone the
> [repository](https://github.com/philliphoff/EncDotNet.S100) and reference
> the projects instead, as the sample add-in in
> `tools/EncDotNet.S100.Addins.Ais.Sample` does. A package reference brings the
> options generator and the build targets with it; project references name them:
>
> ```xml
> <ItemGroup>
>   <ProjectReference Include="<clone>/src/EncDotNet.S100.Addins.Sdk/EncDotNet.S100.Addins.Sdk.csproj" />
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

The AIS capability is the `AisProvider` gRPC service. SoundCharts opens one
`Stream` call for each subscription. The first command on the call is
`Subscribe`, with the option values. The add-in answers with batches of
positions. Create `HarbourAisProvider.cs`:

```csharp
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Sdk;
using Grpc.Core;

namespace HarbourAis;

public sealed class HarbourAisProvider(AddinOptionsBinder<HarbourOptions> optionsBinder) : AisProvider.AisProviderBase
{
    private const uint Mmsi = 366999001;

    public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
        Task.FromResult(new AisProviderCapabilities());

    public override async Task Stream(
        IAsyncStreamReader<AisClientCommand> requestStream,
        IServerStreamWriter<AisServerBatch> responseStream,
        ServerCallContext context)
    {
        var ct = context.CancellationToken;
        if (!await requestStream.MoveNext(ct) || requestStream.Current.Subscribe is not { } subscribe)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "The first command must be Subscribe."));
        }

        var options = optionsBinder.BindOrThrow(subscribe.Config);

        // This provider ignores later commands (area and MMSI updates, heartbeats),
        // but it reads them so the host's writes don't back up.
        var commands = Task.Run(async () =>
        {
            while (await requestStream.MoveNext(ct))
            {
            }
        }, ct);

        var batch = new AisServerBatch
        {
            Status = new AisStreamStatusProto { State = AisStreamState.Streaming, Message = "Circling." },
        };
        if (subscribe.IncludeStatic)
        {
            batch.StaticData.Add(new AisStaticVoyageDataProto
            {
                Mmsi = Mmsi,
                TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                VesselName = "HARBOUR SAMPLE",
                ShipType = 52,
            });
        }

        for (var step = 0; !ct.IsCancellationRequested; step++)
        {
            var angle = step * Math.PI / 30;
            batch.Positions.Add(new AisPositionReportProto
            {
                Mmsi = Mmsi,
                TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Latitude = options.Latitude + 0.01 * Math.Sin(angle),
                Longitude = options.Longitude + 0.015 * Math.Cos(angle),
                SpeedOverGroundKnots = 6,
                CourseOverGroundDeg = (360 - step * 6) % 360,
            });
            await responseStream.WriteAsync(batch, ct);
            batch = new AisServerBatch();
            await Task.Delay(options.Interval, ct);
        }

        await commands;
    }
}
```

`BindOrThrow` reads the options from the subscription. If a value is missing
or wrong, it ends the call with `InvalidArgument` and a message such as
`Latitude must be between -90 and 90.`

This provider sends every position wherever the user is looking. A provider
for a real feed should send only targets inside the areas in
`subscribe.Areas`, and follow the `UpdateArea` commands that come later on the
call; [`tools/EncDotNet.S100.Addins.Ais.Sample`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.Ais.Sample)
shows how. Write to `responseStream` from one task at a time: gRPC doesn't
allow two writes at once.

## 5. Write the program

Replace `Program.cs`:

```csharp
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Sdk;
using HarbourAis;

var builder = AddinApplication.CreateBuilder(args);
builder.AddOptions<HarbourOptions>();
builder.AddCapability<HarbourAisProvider>(AddinCapabilities.AisProviderV1);

await using var app = builder.Build();
return await app.RunAsync();
```

`CreateBuilder` reads the identity from step 2. `RunAsync` follows the host's
handshake:

- It listens on the socket SoundCharts passes, or on `--port`.
- It prints the `READY` line.
- It sends logging to standard error.
- It stops when standard input ends or SoundCharts calls `Shutdown`.

`builder.Services` is an ordinary service collection, for the add-in's own
services such as an `HttpClient`.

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
   dotnet publish -c Release -o publish/harbour-ais
   ```

2. Create `publish/harbour-ais/addin.json`. Its identity, capabilities and
   secret options must match the add-in's:

   ```json
   {
     "id": "example.harbour-ais",
     "version": "0.1.0",
     "displayName": "Harbour AIS",
     "description": "One synthetic vessel circling a point.",
     "publisher": "Example Marine",
     "executable": "dotnet",
     "arguments": ["HarbourAis.dll"],
     "capabilities": ["ais.provider.v1"],
     "options": [
       { "name": "Latitude", "label": "Latitude", "kind": "number", "defaultValue": "47.6" },
       { "name": "Longitude", "label": "Longitude", "kind": "number", "defaultValue": "-122.35" },
       { "name": "Interval", "label": "Update interval", "kind": "duration", "defaultValue": "00:00:02" },
       { "name": "ApiKey", "label": "API key", "kind": "secret" }
     ]
   }
   ```

3. In SoundCharts, choose **Settings**, then **Add-ins**, then
   **Open add-ins folder**, and copy the `harbour-ais` folder into it.
4. Choose **Refresh**. **Harbour AIS** appears as
   **New add-in · not run yet**.
5. Choose **Review…**, check the details, and choose **Run add-in**.
6. In the Library, under **Live feeds** > **AIS targets**, switch on the
   **Harbour AIS** input. The vessel appears near the latitude and longitude
   in its settings.

Any change to the add-in's files, including a rebuild, makes SoundCharts ask
for a review again. Make changes in the project and publish again, rather than
editing the installed folder.

## Test the add-in

`AddinApplication.StartAsync` starts the add-in in the test process without
the `READY` line or the standard input watch. Pass an identity and a socket
path, then call the add-in with the gRPC clients from
`EncDotNet.S100.Addins.Protocol`:

```csharp
var socket = Path.Combine(Path.GetTempPath(), "harbour-test.sock");
var builder = AddinApplication.CreateBuilder(["--uds", socket], new AddinIdentity("example.harbour-ais", "0.1.0"));
builder.AddOptions<HarbourOptions>();
builder.AddCapability<HarbourAisProvider>(AddinCapabilities.AisProviderV1);
await using var app = builder.Build();
await app.StartAsync();
```

To test the options without starting anything, read the descriptors from
`HarbourOptions.Descriptors`, and bind values with
`new AddinOptionsBinder<HarbourOptions>([]).Bind(config)`, which returns the
options or the error messages.

## Run without dotnet

`executable` can name the add-in's own program instead of `dotnet`. Publish it
self-contained for one platform, with `dotnet publish -r linux-x64
--self-contained`, and set `executable` to `HarbourAis` (`HarbourAis.exe` on
Windows) and `arguments` to `[]`.
