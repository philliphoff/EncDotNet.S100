using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;
using Grpc.Core;

/// <summary>
/// Raises an alarm when the charted depth under own ship is less than the
/// draught plus the clearance, and a warning when it is ahead, within the
/// look-ahead time at the present course and speed.
/// </summary>
/// <param name="host">The host's services.</param>
internal sealed class DepthAlarm(IHostContext host) : AlertProvider<DepthAlarmOptions>
{
    /// <summary>The alarm for shallow water under own ship.</summary>
    internal const string HereId = "depth.here";

    /// <summary>The warning for shallow water ahead.</summary>
    internal const string AheadId = "depth.ahead";

    /// <summary>How many points ahead it samples, evenly spaced.</summary>
    private const int PointsAhead = 10;

    private const double MetresPerNauticalMile = 1852;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task RunAsync(IAlertSession<DepthAlarmOptions> session, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await WhyNotAsync(cancellationToken) is { } problem)
            {
                session.ClearAll();
                session.SetStatus(AlertsProviderState.Error, problem);
                await Task.Delay(RetryDelay, cancellationToken);
                continue;
            }

            session.SetStatus(AlertsProviderState.Starting, "Waiting for own ship's position.");
            try
            {
                await foreach (var ship in host.OwnShip.WatchAsync(TimeSpan.FromSeconds(1), cancellationToken))
                {
                    await CheckAsync(session, ship, cancellationToken);
                }
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.Internal)
            {
                session.SetStatus(AlertsProviderState.Error, "Lost the host's services; trying again.");
            }

            await Task.Delay(RetryDelay, cancellationToken);
        }
    }

    private async Task<string?> WhyNotAsync(CancellationToken cancellationToken)
    {
        foreach (var service in new IHostServiceClient[] { host.OwnShip, host.Environment })
        {
            var reason = await service.GetStatusAsync(cancellationToken) switch
            {
                HostServiceAvailability.Available => null,
                HostServiceAvailability.NotGranted => "isn't granted",
                HostServiceAvailability.NoHost => "needs a host",
                _ => "isn't in this host",
            };
            if (reason is not null)
            {
                return $"{service.ServiceId} {reason}.";
            }
        }

        return null;
    }

    private async Task CheckAsync(IAlertSession<DepthAlarmOptions> session, OwnShipState ship, CancellationToken cancellationToken)
    {
        var options = session.Options;
        var draught = options.DraughtMetres > 0 ? options.DraughtMetres : ship.Vessel?.DraughtMetres;
        if (draught is not { } keel)
        {
            session.ClearAll();
            session.SetStatus(AlertsProviderState.Error, "Set the draught: the host has none for own ship.");
            return;
        }

        if (ship.Fix is not { IsStale: false } fix)
        {
            session.ClearAll();
            session.SetStatus(AlertsProviderState.Starting, "Waiting for own ship's position.");
            return;
        }

        var points = PointsAlong(fix, options.LookAheadMinutes);
        var samples = (await host.Environment.SampleDepthAsync(points, cancellationToken: cancellationToken)).Samples;
        session.SetStatus(AlertsProviderState.Watching);
        var least = keel + options.ClearanceMetres;

        Update(session, HereId, Shallow(samples[0], least), depth => new Alert(HereId, AlertSeverity.Alarm, "Shallow water")
        {
            Text = $"Charted depth {depth:0.0} m; the keel needs {least:0.0} m.",
            Latitude = fix.Latitude,
            Longitude = fix.Longitude,
        });

        var ahead = samples.Skip(1).Select(sample => (Sample: sample, Depth: Shallow(sample, least))).FirstOrDefault(s => s.Depth is not null);
        Update(session, AheadId, ahead.Depth, depth => new Alert(AheadId, AlertSeverity.Warning, "Shallow water ahead")
        {
            Text = $"Charted depth {depth:0.0} m ahead; the keel needs {least:0.0} m.",
            Latitude = ahead.Sample.Point.Latitude,
            Longitude = ahead.Sample.Point.Longitude,
        });
    }

    private static void Update(IAlertSession<DepthAlarmOptions> session, string id, double? depth, Func<double, Alert> alert)
    {
        if (depth is { } shallow)
        {
            session.Raise(alert(shallow));
        }
        else
        {
            session.Clear(id);
        }
    }

    /// <summary>The depth at a sample when it's less than <paramref name="least"/>; land counts as no depth.</summary>
    private static double? Shallow(DepthSample sample, double least)
    {
        if (sample.WaterMask == WaterMask.Land)
        {
            return 0;
        }

        return HostDepths.Choose(sample) is { DepthMetres: var depth } && depth < least ? depth : null;
    }

    /// <summary>Own ship's position, then points ahead along the course to the look-ahead time.</summary>
    private static List<GeoPoint> PointsAlong(OwnShipFix fix, int lookAheadMinutes)
    {
        var points = new List<GeoPoint> { new() { Latitude = fix.Latitude, Longitude = fix.Longitude } };
        if (lookAheadMinutes == 0 || !fix.HasCourseOverGroundDeg || !fix.HasSpeedOverGroundKnots || fix.SpeedOverGroundKnots <= 0)
        {
            return points;
        }

        var distance = fix.SpeedOverGroundKnots * MetresPerNauticalMile * lookAheadMinutes / 60;
        for (var i = 1; i <= PointsAhead; i++)
        {
            points.Add(Destination(fix.Latitude, fix.Longitude, fix.CourseOverGroundDeg, distance * i / PointsAhead));
        }

        return points;
    }

    /// <summary>The point a distance along a bearing, on a sphere: close enough over a few miles.</summary>
    private static GeoPoint Destination(double latitude, double longitude, double bearingDegrees, double metres)
    {
        const double earthRadius = 6_371_008.8;
        var lat1 = double.DegreesToRadians(latitude);
        var lon1 = double.DegreesToRadians(longitude);
        var bearing = double.DegreesToRadians(bearingDegrees);
        var angle = metres / earthRadius;
        var lat2 = Math.Asin((Math.Sin(lat1) * Math.Cos(angle)) + (Math.Cos(lat1) * Math.Sin(angle) * Math.Cos(bearing)));
        var lon2 = lon1 + Math.Atan2(Math.Sin(bearing) * Math.Sin(angle) * Math.Cos(lat1), Math.Cos(angle) - (Math.Sin(lat1) * Math.Sin(lat2)));
        return new GeoPoint
        {
            Latitude = double.RadiansToDegrees(lat2),
            Longitude = double.RadiansToDegrees(((lon2 + (3 * Math.PI)) % (2 * Math.PI)) - Math.PI),
        };
    }
}
