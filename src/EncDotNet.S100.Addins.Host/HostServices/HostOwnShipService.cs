using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.DynamicSources;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>host.ownship.v1</c> from an <see cref="IHostOwnShipSource"/>.</summary>
internal sealed class HostOwnShipService : OwnShip.OwnShipBase
{
    /// <summary>The shortest interval <c>Watch</c> allows.</summary>
    internal static readonly TimeSpan MinimumWatchInterval = TimeSpan.FromMilliseconds(200);

    private readonly IHostOwnShipSource _source;
    private readonly TimeProvider _time;

    public HostOwnShipService(IHostOwnShipSource source, TimeProvider? timeProvider)
    {
        _source = source;
        _time = timeProvider ?? TimeProvider.System;
    }

    public override Task<OwnShipState> Get(GetOwnShipRequest request, ServerCallContext context) =>
        Task.FromResult(ToState(_source.Read(), context.GetAddinCaller()));

    public override Task Watch(WatchOwnShipRequest request, IServerStreamWriter<OwnShipState> responseStream, ServerCallContext context)
    {
        var caller = context.GetAddinCaller();
        return HostWatch.RunAsync(
            () => ToState(_source.Read(), caller),
            handler => _source.Changed += handler,
            handler => _source.Changed -= handler,
            HostWatch.Interval(request.MinIntervalMs, MinimumWatchInterval),
            _time,
            responseStream,
            context.CancellationToken);
    }

    internal static OwnShipState ToState(HostOwnShip ownShip, AddinCaller caller)
    {
        var state = new OwnShipState();
        if (ownShip.Fix is { } fix)
        {
            if (fix.SourceAddinId is { } addinId && string.Equals(addinId, caller.AddinId, StringComparison.OrdinalIgnoreCase))
            {
                state.FixWithheld = true;
            }
            else
            {
                state.Fix = ToFix(fix);
            }
        }

        if (ownShip.Vessel is { } vessel)
        {
            state.Vessel = ToVessel(vessel);
        }

        return state;
    }

    private static OwnShipFix ToFix(HostOwnShipFix fix)
    {
        var result = new OwnShipFix
        {
            TimestampUnixMs = fix.Timestamp.ToUnixTimeMilliseconds(),
            Latitude = fix.Latitude,
            Longitude = fix.Longitude,
            Mode = fix.Kind switch
            {
                DynamicSourceKind.Simulated => OwnShipFixMode.Simulated,
                DynamicSourceKind.Replayed => OwnShipFixMode.Replayed,
                _ => OwnShipFixMode.Live,
            },
            SourceId = fix.SourceId ?? string.Empty,
            SourceName = fix.SourceName ?? string.Empty,
            IsStale = fix.IsStale,
        };

        if (fix.CourseOverGround is { } cog)
        {
            result.CourseOverGroundDeg = cog.TotalDegrees;
        }

        if (fix.SpeedOverGround is { } sog)
        {
            result.SpeedOverGroundKnots = sog.TotalKnots;
        }

        if (fix.Heading is { } heading)
        {
            result.HeadingDeg = heading.TotalDegrees;
        }

        if (fix.RateOfTurnDegreesPerMinute is { } rot)
        {
            result.RateOfTurnDegPerMin = rot;
        }

        if (fix.HorizontalAccuracy is { } accuracy)
        {
            result.HorizontalAccuracyMetres = accuracy.TotalMetres;
        }

        return result;
    }

    private static OwnShipVessel ToVessel(HostOwnShipVessel vessel)
    {
        var result = new OwnShipVessel();
        if (vessel.Length is { } length)
        {
            result.LengthMetres = length.TotalMetres;
        }

        if (vessel.Beam is { } beam)
        {
            result.BeamMetres = beam.TotalMetres;
        }

        if (vessel.BowOffset is { } bow)
        {
            result.BowOffsetMetres = bow.TotalMetres;
        }

        if (vessel.PortOffset is { } port)
        {
            result.PortOffsetMetres = port.TotalMetres;
        }

        if (vessel.Draught is { } draught)
        {
            result.DraughtMetres = draught.TotalMetres;
        }

        if (vessel.AirDraft is { } airDraft)
        {
            result.AirDraftMetres = airDraft.TotalMetres;
        }

        return result;
    }
}
