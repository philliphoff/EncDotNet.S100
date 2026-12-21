using Avalonia.Threading;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Pipelines;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// What SoundCharts' maps show, for <c>host.view.v1</c>: each map's area,
/// scale and time, which map is active, and the palette.
/// </summary>
/// <remarks>
/// The maps and their times belong to the UI thread, so the view is read
/// there, when an add-in first reads it and after each change, and kept; an
/// add-in's call reads the kept view from any thread. <see cref="Changed"/>
/// is raised only when the kept view changes: a map that follows the clock
/// reports its offset from the clock, not its time, so the clock moving on
/// doesn't change it.
/// </remarks>
internal sealed class ViewerViewHostSource : IHostViewSource
{
    private readonly Lazy<Parts> _parts;
    private readonly Action<Action> _invoke;
    private readonly Lock _gate = new();
    private volatile HostView? _current;
    private EventHandler? _changed;

    /// <summary>Creates the source.</summary>
    /// <param name="services">The viewer's services, resolved when an add-in first reads the view.</param>
    public ViewerViewHostSource(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _parts = new Lazy<Parts>(() => new Parts(
            services.GetRequiredService<MapViews>(),
            services.GetRequiredService<MapTimes>(),
            services.GetRequiredService<TimelineRange>(),
            services.GetRequiredService<ViewerSettingsService>()));
        _invoke = static action =>
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Invoke(action);
            }
        };
    }

    /// <inheritdoc />
    public event EventHandler? Changed
    {
        add
        {
            EnsureStarted();
            lock (_gate)
            {
                _changed += value;
            }
        }

        remove
        {
            lock (_gate)
            {
                _changed -= value;
            }
        }
    }

    /// <inheritdoc />
    public HostView Read()
    {
        EnsureStarted();
        return _current ?? HostView.None;
    }

    /// <summary>The view of maps whose viewports, times and palette are given.</summary>
    /// <param name="maps">Each map's id, in the order SoundCharts keeps them.</param>
    /// <param name="active">The active map.</param>
    /// <param name="viewport">A map's viewport, or <see langword="null"/> before it's laid out.</param>
    /// <param name="hasViewTime">Whether the maps have a view time: some time-dependent data is loaded.</param>
    /// <param name="time">A map's time, whether it follows the clock, and its offset from the clock.</param>
    /// <param name="palette">The palette.</param>
    /// <returns>The view.</returns>
    internal static HostView Compute(
        IReadOnlyList<MapViewId> maps,
        MapViewId? active,
        Func<MapViewId, MapViewportSnapshot?> viewport,
        bool hasViewTime,
        Func<MapViewId, (DateTime? Time, bool Live, TimeSpan Offset)> time,
        PaletteType palette)
    {
        var result = new List<HostMapView>(maps.Count);
        foreach (var map in maps)
        {
            var view = new HostMapView(map.Value) { IsActive = map == active };
            if (viewport(map) is { } snapshot)
            {
                var centre = (snapshot.MinLatitude + snapshot.MaxLatitude) / 2;
                view = view with
                {
                    Extent = Extent(snapshot),
                    ScaleDenominator = MapScaleFormatter.ResolutionToScaleDenominator(snapshot.MercatorResolution, centre) is { } scale
                        ? Math.Round(scale)
                        : null,
                };
            }

            if (hasViewTime)
            {
                var (at, live, offset) = time(map);
                view = live
                    ? view with { FollowsClock = true, ClockOffset = offset }
                    : view with { Time = at is { } t ? new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) : null };
            }

            result.Add(view);
        }

        return new HostView(result, palette);
    }

    /// <summary>
    /// A viewport as a WGS 84 box with longitudes from -180 to 180: east
    /// less than west where it crosses the antimeridian, and the whole
    /// world where it's wider than that.
    /// </summary>
    internal static BoundingBox Extent(MapViewportSnapshot snapshot)
    {
        if (snapshot.LongitudeSpanDegrees >= 360)
        {
            return new BoundingBox(snapshot.MinLatitude, -180, snapshot.MaxLatitude, 180);
        }

        return new BoundingBox(snapshot.MinLatitude, Wrap(snapshot.MinLongitude), snapshot.MaxLatitude, Wrap(snapshot.MaxLongitude));
    }

    private static double Wrap(double longitude) =>
        longitude is >= -180 and <= 180 ? longitude : ((((longitude + 180) % 360) + 360) % 360) - 180;

    private static bool Same(HostView? a, HostView b) =>
        a is not null && a.Palette == b.Palette && a.Maps.SequenceEqual(b.Maps);

    private void EnsureStarted()
    {
        if (_current is not null)
        {
            return;
        }

        _invoke(() =>
        {
            if (_current is not null)
            {
                return;
            }

            var parts = _parts.Value;
            parts.Views.ViewportsChanged += (_, _) => Refresh();
            parts.Views.ActiveChanged += (_, _) => Refresh();
            parts.Times.TimeChanged += (_, _) => Refresh();
            parts.Times.ModeChanged += (_, _) => Refresh();
            parts.Times.ActiveMapChanged += (_, _) => Refresh();
            parts.Range.RangeChanged += Refresh;
            parts.Settings.PaletteChanged += _ => Refresh();
            _current = Compute(parts);
        });
    }

    private void Refresh() => UiThread.RunOrPost(() =>
    {
        var next = Compute(_parts.Value);
        if (Same(_current, next))
        {
            return;
        }

        _current = next;
        EventHandler? changed;
        lock (_gate)
        {
            changed = _changed;
        }

        changed?.Invoke(this, EventArgs.Empty);
    });

    private static HostView Compute(Parts parts)
    {
        var viewports = parts.Views.Current.ToDictionary(v => v.View, v => v.Snapshot);
        return Compute(
            [.. parts.Views.All.Select(v => v.Id)],
            parts.Views.ActiveId,
            map => viewports.GetValueOrDefault(map),
            parts.Range.HasViewTime,
            map => (parts.Times.TimeOf(map), parts.Times.ModeOf(map) == TimeMode.Live, parts.Times.LiveOffsetOf(map)),
            parts.Settings.SelectedPalette);
    }

    private sealed record Parts(MapViews Views, MapTimes Times, TimelineRange Range, ViewerSettingsService Settings);
}
