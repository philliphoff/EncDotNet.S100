using Addin1;
using EncDotNet.S100.Addins.Sdk;
#if (ais)
using EncDotNet.S100.Addins.Sdk.Ais;
#elif (position)
using EncDotNet.S100.Addins.Sdk.Position;
#elif (alerts)
using EncDotNet.S100.Addins.Sdk.Alerts;
#elif (fleet)
using EncDotNet.S100.Addins.Sdk.Fleet;
#elif (routes)
using EncDotNet.S100.Addins.Sdk.Routes;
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
#elif (alerts)
// Reads own ship and the charted depths; SoundCharts asks the user to grant them.
builder.UseHostServices(services => services.OwnShip().Environment());
builder.AddAlertProvider<Addin1AlertProvider>();
#elif (fleet)
builder.AddFleetProvider<Addin1FleetProvider>();
#elif (routes)
builder.AddRouteProvider<Addin1RouteProvider>();
#else
builder.AddSonarProvider<Addin1SonarProvider>();
#endif

await using var app = builder.Build();
return await app.RunAsync();
