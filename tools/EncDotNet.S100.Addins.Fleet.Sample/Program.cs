using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Fleet;
using Microsoft.Extensions.DependencyInjection;

// A sample fleet add-in: publishes a deterministic managed fleet with vessel
// profiles and an optional planned voyage route, and republishes on Refresh.
// SoundCharts starts an add-in with --uds <socket>; run with --port 0 to test
// as a remote endpoint. Tests also use --fail.
var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddSingleton(new SampleFleet(Fails: args.Contains("--fail")));
builder.AddFleetProvider<SampleFleetProvider>();

await using var app = builder.Build();
return await app.RunAsync();

/// <summary>How the sample behaves, from its command line.</summary>
/// <param name="Fails">Whether it reports an upstream error instead of publishing a fleet.</param>
internal sealed record SampleFleet(bool Fails);
