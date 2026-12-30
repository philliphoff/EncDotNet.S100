using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Routes;
using Microsoft.Extensions.DependencyInjection;

// A sample route provider add-in: publishes a deterministic catalog of curated
// Puget Sound fleet passages and republishes on Refresh.
// SoundCharts starts an add-in with --uds <socket>; run with --port 0 to test
// as a remote endpoint. Tests also use --fail.
var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddSingleton(new SampleRoutes(Fails: args.Contains("--fail")));
builder.AddRouteProvider<SampleRouteProvider>();

await using var app = builder.Build();
return await app.RunAsync();

/// <summary>How the sample behaves, from its command line.</summary>
/// <param name="Fails">Whether it reports an upstream error instead of publishing routes.</param>
internal sealed record SampleRoutes(bool Fails);
