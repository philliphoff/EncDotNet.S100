using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Sdk;
using Microsoft.Extensions.DependencyInjection;

// SoundCharts starts an add-in with --uds <socket>. With --port, it's a remote endpoint
// on this computer instead, to add by its address (http://localhost:<port>).
// --port 0 listens on a free port of 127.0.0.1, and READY gives its address.
// --enable-position adds the position capability; --position-only offers it alone;
// --no-unary-position refuses one-shot position queries.
var enablePosition = HasFlag(args, "--enable-position") || HasFlag(args, "--position-only");
var enableAis = !HasFlag(args, "--position-only");
var disableUnaryPosition = HasFlag(args, "--no-unary-position");

var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddSingleton(new SampleCapabilitiesOptions(enableAis, enablePosition, disableUnaryPosition));
builder.AddOptions<SampleOptions>();
if (enableAis)
{
    builder.AddCapability<SampleAisProviderService>(AddinCapabilities.AisProviderV1);
}

if (enablePosition)
{
    builder.AddCapability<SamplePositionProviderService>(AddinCapabilities.PositionProviderV1);
}

await using var app = builder.Build();
return await app.RunAsync();

static bool HasFlag(string[] cliArgs, string flag) =>
    cliArgs.Any(a => string.Equals(a, flag, StringComparison.Ordinal));
