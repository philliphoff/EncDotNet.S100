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

## Run without dotnet

`executable` can name the add-in's own program instead of `dotnet`. Publish it
self-contained for one platform, with `dotnet publish -r linux-x64
--self-contained`, and set `executable` to `HarbourAis` (`HarbourAis.exe` on
Windows) and `arguments` to `[]`.
