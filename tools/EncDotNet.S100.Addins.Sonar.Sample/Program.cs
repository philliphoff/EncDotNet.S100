using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Sonar;
using Microsoft.Extensions.DependencyInjection;

// A sonar add-in with no sonar: it makes up a flat seabed with a shoal ahead.
// SoundCharts starts an add-in with a socket. With --port, it's a remote endpoint
// on this computer instead, to add by its address (http://localhost:<port>);
// --port 0 takes a free port, and READY gives the address.
// The tests also use --as-live, --motion-compensated, --motion and --fail.
var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddSingleton(new SampleSonar(
    IsSimulated: !args.Contains("--as-live"),
    IsMotionCompensated: args.Contains("--motion-compensated"),
    SendsMotion: args.Contains("--motion"),
    Fails: args.Contains("--fail")));
builder.AddSonarProvider<SampleSonarProvider>();

await using var app = builder.Build();
return await app.RunAsync();

/// <summary>How the sample behaves, from its command line.</summary>
/// <param name="IsSimulated">Whether it says its pings are made up.</param>
/// <param name="IsMotionCompensated">Whether it says its returns are level.</param>
/// <param name="SendsMotion">Whether it sends motion with each ping.</param>
/// <param name="Fails">Whether it reports a sonar that's switched off.</param>
internal sealed record SampleSonar(bool IsSimulated, bool IsMotionCompensated, bool SendsMotion, bool Fails);
