# EncDotNet.S100.Addins.Sonar

Reads sonar pings from a `sonar.provider.v1` service: an add-in that runs in its
own process, or a service on another computer. Use it to connect a sonar whose
manufacturer's software can't be part of your program.

> Not for navigation.

## Types

| Type | Purpose |
| --- | --- |
| `GrpcSonarSource` | An `ISonarSource` over the service. `ForAddin` takes an add-in of an `AddinHostManager`; `ForEndpoint` takes an address. |
| `SonarEndpointProbe` | Asks an address once what it is, without sending it any option or secret. |

## Read an add-in's pings

The add-in must have been found and allowed. Its process starts when the pings
are first read, and can be shared with its AIS and position services.

```csharp
using EncDotNet.S100.Addins.Sonar;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;

var bow = GrpcSonarSource.ForAddin(
    addins, // an AddinHostManager
    "acme.sonar",
    new SonarSourceMetadata { Id = "bow", DisplayName = "Bow sonar", Kind = DynamicSourceKind.Live },
    resolveConfig: manifest => new Dictionary<string, string> { ["Range"] = "200" },
    TimeProvider.System,
    onCapabilities: sonar => Console.WriteLine(sonar.Model));

// Places the pings. See the EncDotNet.S100.DynamicSources.Sonar README.
var pipeline = new SonarIngestPipeline(bow, poses, offsets, ping => swath.IngestPing(ping), TimeProvider.System);
await pipeline.RunAsync(cancellationToken);
```

- A service says whether its pings are made up. When that doesn't match the
  source's `Kind`, no ping is read and the subscription's status says why.
  `onCapabilities` is called first, so you can make a source of the right kind.
- A connection that fails is opened again, after 1 s at first and up to 30 s.
- An address must use `https`, unless it's on this computer.
- A ping that makes no sense, such as one whose arrays differ in length, is
  counted and left out.

## Write an add-in

Serve `AddinHost` and `SonarProvider` from
[EncDotNet.S100.Addins.Protocol](../EncDotNet.S100.Addins.Protocol/README.md),
and describe the program in an `addin.json` with the capability
`sonar.provider.v1`.
[EncDotNet.S100.Addins.Sonar.Sample](https://github.com/philliphoff/EncDotNet.S100/tree/main/tools/EncDotNet.S100.Addins.Sonar.Sample)
is a whole one that makes up a seabed.

- Give each return's place from the transducer: forward, to starboard and down,
  in meters. The host knows where the vessel and the transducer are.
- Give each ping the time it was measured, not the time it was sent.
- Send pitch, roll and heave when the sonar has its own motion sensor. The host
  uses them in place of own ship's for that ping. When the returns are already
  level, set `is_motion_compensated` and the host levels nothing.
- Set `is_simulated` when the pings are made up, so that nobody takes them for
  real depths.

## See also

- [EncDotNet.S100.DynamicSources.Sonar](../EncDotNet.S100.DynamicSources.Sonar/README.md):
  place pings and build the swath.
- [Forward-looking sonar](../../docs/live-sonar.md#use-an-add-in): use an add-in
  in SoundCharts.
- [Sonar inputs](../../docs/design/sonar-inputs.md#add-ins): why the protocol is
  as it is.
