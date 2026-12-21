using System.Threading.Channels;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>host.ownship.v1</c> from an <see cref="IHostOwnShipSource"/>.</summary>
internal sealed class HostOwnShipService : OwnShip.OwnShipBase
{
    /// <summary>The interval <c>Watch</c> uses when the add-in doesn't ask for one.</summary>
    internal static readonly TimeSpan DefaultWatchInterval = TimeSpan.FromSeconds(1);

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

    public override async Task Watch(WatchOwnShipRequest request, IServerStreamWriter<OwnShipState> responseStream, ServerCallContext context)
    {
        var caller = context.GetAddinCaller();
        var interval = request.MinIntervalMs == 0
            ? DefaultWatchInterval
            : TimeSpan.FromMilliseconds(Math.Max(request.MinIntervalMs, MinimumWatchInterval.TotalMilliseconds));
        var ct = context.CancellationToken;

        // One pending change is enough: the state is read afresh when it's sent.
        var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        EventHandler onChanged = (_, _) => changes.Writer.TryWrite(true);
        _source.Changed += onChanged;
        try
        {
            OwnShipState? last = null;
            while (true)
            {
                var state = ToState(_source.Read(), caller);
                if (!state.Equals(last))
                {
                    await responseStream.WriteAsync(state, ct).ConfigureAwait(false);
                    last = state;
                    await Task.Delay(interval, _time, ct).ConfigureAwait(false);
                }

                await changes.Reader.ReadAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The add-in ended the call.
        }
        finally
        {
            _source.Changed -= onChanged;
        }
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
            Mode = fix.IsSimulated ? OwnShipFixMode.Simulated : OwnShipFixMode.Live,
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
