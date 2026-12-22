using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;

// A depth alarm: it reads own ship and the charted depths from the host, and
// raises an alarm when the water under the keel, or ahead of it, is too shallow.
// The host grants it host.ownship.v1 and host.environment.v1 when the user
// trusts it, and passes their socket and token in its environment.
var builder = AddinApplication.CreateBuilder(args);
builder.UseHostServices(services => services.OwnShip().Environment());
builder.AddAlertProvider<DepthAlarm>();

await using var app = builder.Build();
return await app.RunAsync();
