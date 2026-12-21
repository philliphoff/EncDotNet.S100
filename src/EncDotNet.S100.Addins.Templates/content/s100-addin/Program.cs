using Addin1;
using EncDotNet.S100.Addins.Sdk;
#if (ais)
using EncDotNet.S100.Addins.Sdk.Ais;
#elif (position)
using EncDotNet.S100.Addins.Sdk.Position;
#else
using EncDotNet.S100.Addins.Sdk.Sonar;
#endif

// SoundCharts starts the add-in with --uds <socket>. Run it by hand with
// --port 0 to add it in SoundCharts as a remote endpoint instead.
var builder = AddinApplication.CreateBuilder(args);
#if (ais)
builder.AddAisProvider<Addin1AisProvider>();
#elif (position)
builder.AddPositionProvider<Addin1PositionProvider>();
#else
builder.AddSonarProvider<Addin1SonarProvider>();
#endif

await using var app = builder.Build();
return await app.RunAsync();
