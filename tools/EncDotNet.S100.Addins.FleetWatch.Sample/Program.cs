using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;
using Microsoft.Extensions.DependencyInjection;

// A fleet watch add-in: it reads managed fleets, vessels and assigned voyages
// from the host (host.fleet.v1), raises alerts on diverted, off-track and risky
// voyages (alerts.provider.v1), and optionally forwards JSON alert payloads to
// a configured webhook URL.
var builder = AddinApplication.CreateBuilder(args);
builder.Services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(5) });
builder.UseHostServices(services => services.Fleet());
builder.AddAlertProvider<FleetWatch>();

await using var app = builder.Build();
return await app.RunAsync();
