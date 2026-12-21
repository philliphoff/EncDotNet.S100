using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Pipelines;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>host.view.v1</c> from an <see cref="IHostViewSource"/>.</summary>
internal sealed class HostViewService : View.ViewBase
{
    /// <summary>The shortest interval <c>Watch</c> allows: the view changes on every frame of a pan.</summary>
    internal static readonly TimeSpan MinimumWatchInterval = TimeSpan.FromMilliseconds(250);

    private readonly IHostViewSource _source;
    private readonly TimeProvider _time;

    public HostViewService(IHostViewSource source, TimeProvider? timeProvider)
    {
        _source = source;
        _time = timeProvider ?? TimeProvider.System;
    }

    public override Task<ViewState> Get(GetViewRequest request, ServerCallContext context) =>
        Task.FromResult(ToState(_source.Read()));

    public override Task Watch(WatchViewRequest request, IServerStreamWriter<ViewState> responseStream, ServerCallContext context) =>
        HostWatch.RunAsync(
            () => ToState(_source.Read()),
            handler => _source.Changed += handler,
            handler => _source.Changed -= handler,
            HostWatch.Interval(request.MinIntervalMs, MinimumWatchInterval),
            _time,
            responseStream,
            context.CancellationToken);

    internal static ViewState ToState(HostView view)
    {
        var state = new ViewState
        {
            Palette = view.Palette switch
            {
                PaletteType.Day => DisplayPalette.Day,
                PaletteType.Dusk => DisplayPalette.Dusk,
                PaletteType.Night => DisplayPalette.Night,
                _ => DisplayPalette.Unspecified,
            },
        };

        foreach (var map in view.Maps)
        {
            var result = new MapView
            {
                MapId = map.MapId,
                Active = map.IsActive,
                FollowsClock = map.FollowsClock,
                ClockOffsetMs = map.FollowsClock ? (long)map.ClockOffset.TotalMilliseconds : 0,
            };

            if (map.Extent is { } extent)
            {
                result.Extent = new GeoBox
                {
                    South = extent.SouthLatitude,
                    West = extent.WestLongitude,
                    North = extent.NorthLatitude,
                    East = extent.EastLongitude,
                };
            }

            if (map.ScaleDenominator is { } scale)
            {
                result.ScaleDenominator = scale;
            }

            if (!map.FollowsClock && map.Time is { } time)
            {
                result.TimeUnixMs = time.ToUnixTimeMilliseconds();
            }

            state.Maps.Add(result);
        }

        return state;
    }
}
