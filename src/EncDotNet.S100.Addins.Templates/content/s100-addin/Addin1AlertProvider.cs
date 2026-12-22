using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;

namespace Addin1;

/// <summary>
/// Raises an alarm when the charted depth under own ship is less than the
/// least depth in the options. Replace the check with your own.
/// </summary>
public sealed class Addin1AlertProvider(IHostContext host) : AlertProvider<Addin1Options>
{
    private const string AlarmId = "shallow";

    protected override async Task RunAsync(IAlertSession<Addin1Options> session, CancellationToken cancellationToken)
    {
        if (await host.Environment.GetStatusAsync(cancellationToken) is not HostServiceAvailability.Available and var status)
        {
            session.SetStatus(AlertsProviderState.Error, $"The charted depths are {status}.");
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        await foreach (var ship in host.OwnShip.WatchAsync(session.Options.Interval, cancellationToken))
        {
            if (ship.Fix is not { } fix)
            {
                session.SetStatus(AlertsProviderState.Starting, "Waiting for own ship's position.");
                continue;
            }

            var sample = await host.Environment.SampleDepthAsync(fix.Latitude, fix.Longitude, cancellationToken: cancellationToken);
            session.SetStatus(AlertsProviderState.Watching);
            if (HostDepths.Choose(sample) is { } depth && depth.DepthMetres < session.Options.LeastDepthMetres)
            {
                session.Raise(new Alert(AlarmId, AlertSeverity.Alarm, "Shallow water")
                {
                    Text = $"Charted depth {depth.DepthMetres:0.0} m.",
                    Latitude = fix.Latitude,
                    Longitude = fix.Longitude,
                });
            }
            else
            {
                session.Clear(AlarmId);
            }
        }
    }
}
