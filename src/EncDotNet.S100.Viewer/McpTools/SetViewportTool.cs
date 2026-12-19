using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Services;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// Request payload for <see cref="SetViewportTool"/>.
/// </summary>
/// <remarks>
/// Three mutually-exclusive forms are accepted: a WGS-84 bounding box
/// (<paramref name="South"/>/<paramref name="West"/>/<paramref name="North"/>/<paramref name="East"/>),
/// a centre plus web-mercator zoom
/// (<paramref name="CenterLat"/>/<paramref name="CenterLon"/>/<paramref name="Zoom"/>),
/// or a centre plus map scale
/// (<paramref name="CenterLat"/>/<paramref name="CenterLon"/>/<paramref name="ScaleDenominator"/>).
/// Every value of the chosen form must be supplied; mixing forms (including
/// <paramref name="Zoom"/> with <paramref name="ScaleDenominator"/>) is
/// rejected with <see cref="InvalidArgument"/>. Longitudes may run past ±180°
/// in a continuous frame (to ±540°, one world copy either side), and a bbox
/// with <c>west &gt; east</c> crosses the antimeridian (issue #759).
/// </remarks>
[Description("Request for set_viewport: supply EXACTLY ONE of a WGS-84 bbox (south/west/north/east), centre+zoom (centerLatitude/centerLongitude/zoom), or centre+scale (centerLatitude/centerLongitude/scaleDenominator). Coordinates are decimal degrees; longitudes may run past ±180 (to ±540) to frame the adjacent world copy, and a bbox with west > east crosses the antimeridian. Zoom is the standard web-mercator level (0–24); scaleDenominator is the 1:N map scale the status bar shows.")]
internal sealed record SetViewportRequest(
    [property: Description("Bounding-box south edge in decimal degrees (WGS-84). Must be paired with west/north/east; mutually exclusive with centre+zoom.")] double? South = null,
    [property: Description("Bounding-box west edge in decimal degrees (WGS-84), in [-540, 540]. Must be paired with south/north/east; mutually exclusive with centre+zoom. Greater than east for a box that crosses the antimeridian.")] double? West = null,
    [property: Description("Bounding-box north edge in decimal degrees (WGS-84). Must be paired with south/west/east; mutually exclusive with centre+zoom.")] double? North = null,
    [property: Description("Bounding-box east edge in decimal degrees (WGS-84), in [-540, 540]. Must be paired with south/west/north; mutually exclusive with centre+zoom. Past 180 (e.g. 220 = 140°W) frames the world copy east of the antimeridian.")] double? East = null,
    [property: Description("Centre latitude in decimal degrees (WGS-84). Must be paired with centerLongitude and one of zoom or scaleDenominator; mutually exclusive with the bbox form.")] double? CenterLat = null,
    [property: Description("Centre longitude in decimal degrees (WGS-84), in [-540, 540]; past ±180 frames the adjacent world copy (e.g. 205 = 155°W, east of the antimeridian). Must be paired with centerLatitude and one of zoom or scaleDenominator; mutually exclusive with the bbox form.")] double? CenterLon = null,
    [property: Description("Web-mercator zoom level in [0, 24]. Must be paired with centerLatitude/centerLongitude; mutually exclusive with scaleDenominator and the bbox form.")] double? Zoom = null,
    [property: Description("Optional clockwise viewport rotation in degrees (0 = north-up). Applied on top of the bbox or centre+zoom frame, so it exercises the rotated-viewport render path (e.g. upright-label verification). Any finite value is accepted and normalised to [0, 360); must accompany a frame form.")] double? Rotation = null,
    [property: Description("Map scale denominator (e.g. 50000 for 1:50 000); positive and finite. Must be paired with centerLatitude/centerLongitude; mutually exclusive with zoom and the bbox form. Converted at the centre latitude with the 0.28 mm pixel the status bar uses, so the status bar reads back this scale.")] double? ScaleDenominator = null,
    [property: Description("Optional animation duration in milliseconds for the centre forms: the map animates to the view, as a 'go to' in the viewer does, instead of jumping. 0 or absent jumps. The echo then reports the target and the scale requested, since the live map is still on its way.")] long? DurationMs = null,
    [property: Description("With the map split: the map to move (an id from list_maps). Null moves the active map; the call doesn't change the active map.")] string? Map = null);

/// <summary>Result of <see cref="SetViewportTool"/>.</summary>
[Description("Result of set_viewport: the request mode that was applied (bbox or center) plus an echo of the resolved WGS-84 viewport and its map scale, the map that moved and the maps that moved with it through the viewport link. The echo is the precise frame the navigator was set to and is suitable for verification in scripted runs. Longitudes are in the continuous frame that was framed: west < east, and past ±180 for a frame on or across the antimeridian.")]
internal sealed record SetViewportResult(
    [property: Description("\"bbox\" when the call resolved through the south/west/north/east form; \"center\" when it resolved through a centre form (centerLatitude/centerLongitude with zoom or scaleDenominator).")] string Mode,
    [property: Description("Echoed south edge of the resolved viewport in decimal degrees, WGS-84.")] double South,
    [property: Description("Echoed west edge of the resolved viewport in decimal degrees, in the continuous frame that was framed.")] double West,
    [property: Description("Echoed north edge of the resolved viewport in decimal degrees, WGS-84.")] double North,
    [property: Description("Echoed east edge of the resolved viewport in decimal degrees, in the continuous frame that was framed (greater than west; past 180 for a box that crosses the antimeridian).")] double East,
    [property: Description("Clockwise viewport rotation in degrees that was applied (0 = north-up), normalised to [0, 360).")] double Rotation,
    [property: Description("Unrounded 1:N scale denominator of the applied viewport, as the status bar computes it. Read from the live map after the change (so it reflects zoom limits and, for a bbox, the fit to the control); for the centre forms it falls back to the requested scale when the map is not laid out yet. Null for a bbox when the map is not laid out.")] double? ScaleDenominator = null,
    [property: Description("Latitude of the live map centre after the change, decimal degrees; null when the map is not laid out.")] double? CenterLat = null,
    [property: Description("Longitude of the live map centre after the change, in the continuous frame (e.g. 205 on the world copy east of the antimeridian); null when the map is not laid out.")] double? CenterLon = null,
    [property: Description("The id of the map that was moved (as list_maps reports it): the one named by the map argument, or the active map when none was named. Null when the host has no map ids.")] string? Map = null,
    [property: Description("The ids of the other maps that moved with it through the viewport link (set_map_link); empty when the views aren't linked. Null when map is null.")] IReadOnlyList<string>? LinkedMaps = null);

/// <summary>
/// Mutates the live viewer's navigator to a specific WGS-84 viewport
/// so that scripted / agent-driven measurement runs can drive pan,
/// zoom, and viewport-change scenarios from outside the GUI.
/// Distinguished from the read-only <c>render_to_image</c> tool, which
/// clones the Map: this tool intentionally
/// mutates the live <see cref="IMapViewportController"/>.
/// </summary>
/// <remarks>
/// <para>
/// Closes part of the tooling gap identified in the perf-report: MCP
/// could not previously drive viewport changes from outside, so warm
/// "pan/zoom" measurements were impossible without the GUI in the
/// loop.
/// </para>
/// <para>
/// Validation:
/// <list type="bullet">
/// <item><description>Latitudes must be in [-90, 90]; longitudes in [-540, 540], a continuous frame one world copy either side of the standard one.</description></item>
/// <item><description>Bbox: <c>south &lt; north</c>; <c>west &gt; east</c> crosses the antimeridian (east is taken one world east), and the box is at most one world wide.</description></item>
/// <item><description>Zoom: in [0, 24] and finite.</description></item>
/// <item><description>Scale denominator: positive and finite.</description></item>
/// <item><description>Exactly one of {bbox, centre+zoom, centre+scale} must be fully supplied; partial / mixed forms are rejected.</description></item>
/// </list>
/// </para>
/// </remarks>
internal sealed class SetViewportTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "set_viewport";

    internal const double MinLat = -90.0;
    internal const double MaxLat = 90.0;
    // The viewer draws the basemap and chart data one world copy either side
    // of the standard world (issue #773), so a longitude may name a place on
    // any of the three (issue #759).
    internal const double MinLon = -540.0;
    internal const double MaxLon = 540.0;
    internal const double MinZoom = 0.0;
    internal const double MaxZoom = 24.0;
    internal const double FullCircleDegrees = 360.0;
    internal const long MaxDurationMs = 10_000;

    // Standard web-mercator resolution (metres / pixel) at zoom 0 with a
    // 256-pixel tile, used to convert a zoom level to the resolution the
    // Mapsui Navigator wants. 156543.0339... = 2 * pi * 6378137 / 256.
    internal const double ResolutionAtZoomZero = 156543.03392804097;

    private readonly ICapabilityAccessor<IMapViewportController> _accessor;
    private readonly Action? _onApplied;
    private readonly ICapabilityAccessor<MapSplitController>? _split;

    /// <summary>Creates a new <see cref="SetViewportTool"/>.</summary>
    /// <param name="accessor">Reaches the map's viewport.</param>
    /// <param name="onApplied">
    /// Called after a viewport is applied; the viewer marks the settle
    /// trigger with it (<c>await_settled</c>).
    /// </param>
    /// <param name="split">
    /// The window's split, which says which map moved and which moved with it
    /// through the viewport link (#1762); null leaves <see cref="SetViewportResult.Map"/>
    /// and <see cref="SetViewportResult.LinkedMaps"/> unset.
    /// </param>
    public SetViewportTool(
        ICapabilityAccessor<IMapViewportController> accessor,
        Action? onApplied,
        ICapabilityAccessor<MapSplitController>? split = null)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        _accessor = accessor;
        _onApplied = onApplied;
        _split = split;
    }

    /// <summary>Executes the tool.</summary>
    public Task<ToolResult<SetViewportResult>> InvokeAsync(
        SetViewportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var hasBboxAny = request.South.HasValue || request.West.HasValue
            || request.North.HasValue || request.East.HasValue;
        var hasCenterAny = request.CenterLat.HasValue || request.CenterLon.HasValue
            || request.Zoom.HasValue || request.ScaleDenominator.HasValue;

        if (hasBboxAny && hasCenterAny)
        {
            return Err(new InvalidArgument(
                "request",
                "supply EITHER a bbox (south/west/north/east) OR a centre form (centerLatitude/centerLongitude with zoom or scaleDenominator), not both"));
        }
        if (!hasBboxAny && !hasCenterAny)
        {
            return Err(new InvalidArgument(
                "request",
                "must supply a bbox (south/west/north/east), centre+zoom (centerLatitude/centerLongitude/zoom), or centre+scale (centerLatitude/centerLongitude/scaleDenominator)"));
        }
        if (request.Zoom.HasValue && request.ScaleDenominator.HasValue)
        {
            return Err(new InvalidArgument(
                "request",
                "supply EITHER zoom OR scaleDenominator with centerLatitude/centerLongitude, not both"));
        }

        if (MapTargets.TryResolve(_accessor, request.Map, out var host) is { } mapError)
        {
            return Err(mapError);
        }
        if (host is null)
        {
            return Err(new MapNotReady("the viewer's map control has not been initialised yet"));
        }

        // Rotation is an optional modifier on whichever frame form is supplied;
        // normalise any finite value into [0, 360). It must accompany a frame so
        // the echoed bbox stays meaningful — to rotate in place, re-issue the
        // same centre+zoom (cheap; duration 0) with the new rotation.
        if (request.Rotation is { } rot
            && (double.IsNaN(rot) || double.IsInfinity(rot)))
        {
            return Err(new InvalidArgument("rotation", $"value {rot} is not a finite number"));
        }
        double rotation = request.Rotation is { } r
            ? ((r % FullCircleDegrees) + FullCircleDegrees) % FullCircleDegrees
            : 0.0;

        if (request.DurationMs is { } duration && (duration < 0 || duration > MaxDurationMs))
        {
            return Err(new InvalidArgument("durationMs", $"value {duration} is outside the supported range [0, {MaxDurationMs}]"));
        }
        if (hasBboxAny && request.DurationMs is > 0)
        {
            return Err(new InvalidArgument("durationMs", "an animation needs a centre form (centerLatitude/centerLongitude with zoom or scaleDenominator)"));
        }

        var result = hasBboxAny
            ? ApplyBbox(request, host, rotation)
            : ApplyCenter(request, host, rotation);
        if (result.IsCompletedSuccessfully && result.Result.TryGetValue(out var applied))
        {
            _onApplied?.Invoke();
            if (_split?.Current?.MoveTargets(request.Map) is { } moved)
            {
                return Ok(applied with { Map = moved.Map, LinkedMaps = moved.Linked });
            }
        }

        return result;
    }

    private static Task<ToolResult<SetViewportResult>> ApplyBbox(
        SetViewportRequest request,
        IMapViewportController host,
        double rotation)
    {
        if (request.South is not { } south
            || request.West is not { } west
            || request.North is not { } north
            || request.East is not { } east)
        {
            return Err(new InvalidArgument(
                "request",
                "bbox form requires all four of south, west, north, east"));
        }

        if (Validate(south, "south", MinLat, MaxLat) is { } e1) return Err(e1);
        if (Validate(west, "west", MinLon, MaxLon) is { } e2) return Err(e2);
        if (Validate(north, "north", MinLat, MaxLat) is { } e3) return Err(e3);
        if (Validate(east, "east", MinLon, MaxLon) is { } e4) return Err(e4);

        if (south >= north)
        {
            return Err(new GeometryInvalid(
                "request",
                $"south ({south}) must be less than north ({north})"));
        }
        // A box with west > east crosses the antimeridian: its east edge lies
        // one world further east, in the same continuous frame as its west.
        var framedEast = west > east ? east + FullCircleDegrees : east;
        if (framedEast <= west || framedEast - west > FullCircleDegrees || framedEast > MaxLon)
        {
            return Err(new GeometryInvalid(
                "request",
                $"west ({west}) and east ({east}) must span more than 0 and at most {FullCircleDegrees} degrees within [{MinLon}, {MaxLon}]; west > east crosses the antimeridian"));
        }

        var (minX, minY) = SphericalMercator.FromLonLat(west, south);
        var (maxX, maxY) = SphericalMercator.FromLonLat(framedEast, north);
        host.SetViewportToExtent(new MRect(minX, minY, maxX, maxY));
        host.SetRotation(rotation);

        var scale = ReadAppliedScale(host, fallbackLatitude: (south + north) / 2.0, fallbackResolution: null);
        var center = host.TryGetViewportCenterWgs84();
        return Ok(new SetViewportResult(
            "bbox", south, west, north, framedEast, rotation, scale, center?.Latitude, center?.Longitude));
    }

    private static Task<ToolResult<SetViewportResult>> ApplyCenter(
        SetViewportRequest request,
        IMapViewportController host,
        double rotation)
    {
        if (request.CenterLat is not { } lat
            || request.CenterLon is not { } lon
            || (request.Zoom is null && request.ScaleDenominator is null))
        {
            return Err(new InvalidArgument(
                "request",
                request.ScaleDenominator.HasValue
                    ? "centre+scale form requires all three of centerLatitude, centerLongitude, scaleDenominator"
                    : "centre+zoom form requires all three of centerLatitude, centerLongitude, zoom (or use scaleDenominator in place of zoom)"));
        }

        if (Validate(lat, "centerLatitude", MinLat, MaxLat) is { } e1) return Err(e1);
        if (Validate(lon, "centerLongitude", MinLon, MaxLon) is { } e2) return Err(e2);

        double resolution;
        if (request.ScaleDenominator is { } scaleDenominator)
        {
            if (!double.IsFinite(scaleDenominator) || scaleDenominator <= 0)
            {
                return Err(new InvalidArgument(
                    "scaleDenominator",
                    $"value {scaleDenominator} must be a positive, finite number"));
            }

            resolution = MapScaleFormatter.ScaleDenominatorToResolution(scaleDenominator, lat);
        }
        else
        {
            var zoom = request.Zoom!.Value;
            if (double.IsNaN(zoom) || double.IsInfinity(zoom))
            {
                return Err(new InvalidArgument("zoom", $"value {zoom} is not a finite number"));
            }
            if (zoom < MinZoom || zoom > MaxZoom)
            {
                return Err(new InvalidArgument(
                    "zoom",
                    $"value {zoom} is outside the supported range [{MinZoom}, {MaxZoom}]"));
            }

            resolution = ResolutionAtZoomZero / Math.Pow(2, zoom);
        }

        var (cx, cy) = SphericalMercator.FromLonLat(lon, lat);
        if (request.DurationMs is > 0 and var duration)
        {
            // Rotate first: a rotation is applied at once, which would stop
            // the animation.
            host.SetRotation(rotation);
            host.AnimateToCenterAndResolution(new MPoint(cx, cy), resolution, duration);
            var (aSouth, aWest, aNorth, aEast) = ResolveCenterFrame(cx, cy, resolution);
            return Ok(new SetViewportResult(
                "center", aSouth, aWest, aNorth, aEast, rotation,
                MapScaleFormatter.ResolutionToScaleDenominator(resolution, lat), lat, lon));
        }

        host.SetViewportToCenterAndResolution(new MPoint(cx, cy), resolution);
        host.SetRotation(rotation);

        // Echo the WGS-84 frame implied by the centre + resolution so callers
        // can verify what was applied. The half-extent is computed in
        // Mercator and back-projected, which keeps the verification
        // identical to whatever the navigator will surface to the
        // render pass.
        var (south, west, north, east) = ResolveCenterFrame(cx, cy, resolution);
        var scale = ReadAppliedScale(host, fallbackLatitude: lat, fallbackResolution: resolution);
        var center = host.TryGetViewportCenterWgs84();
        return Ok(new SetViewportResult(
            "center", south, west, north, east, rotation, scale, center?.Latitude, center?.Longitude));
    }

    /// <summary>
    /// Reads the scale the live map settled on — after zoom limits and, for a
    /// bbox, the fit to the control — using the status-bar conversion. Falls
    /// back to <paramref name="fallbackResolution"/> at
    /// <paramref name="fallbackLatitude"/> when the map is not laid out yet.
    /// </summary>
    private static double? ReadAppliedScale(
        IMapViewportController host, double fallbackLatitude, double? fallbackResolution)
    {
        if (host.TryGetViewportResolution() is { } liveResolution)
        {
            var latitude = host.TryGetViewportCenterWgs84()?.Latitude ?? fallbackLatitude;
            return MapScaleFormatter.ResolutionToScaleDenominator(liveResolution, latitude);
        }

        return fallbackResolution is { } resolution
            ? MapScaleFormatter.ResolutionToScaleDenominator(resolution, fallbackLatitude)
            : null;
    }

    /// <summary>
    /// Approximates the WGS-84 frame produced by the centre forms
    /// using a default 1024×768 reference viewport so the echoed bbox
    /// is reproducible regardless of the live control's current size.
    /// The reference matches the default render_to_image dimensions so
    /// scripted runs that pair set_viewport + render_to_image see a
    /// coherent frame.
    /// </summary>
    private static (double South, double West, double North, double East) ResolveCenterFrame(
        double centerMx, double centerMy, double resolution)
    {
        const int refWidthPx = 1024;
        const int refHeightPx = 768;
        var halfWMeters = refWidthPx * resolution * 0.5;
        var halfHMeters = refHeightPx * resolution * 0.5;
        var (west, south) = SphericalMercator.ToLonLat(centerMx - halfWMeters, centerMy - halfHMeters);
        var (east, north) = SphericalMercator.ToLonLat(centerMx + halfWMeters, centerMy + halfHMeters);
        // Clamp latitudes in case the centre+zoom strays close to the poles
        // where the Mercator projection diverges. Longitudes stay in the
        // continuous frame of the centre, so a frame on or across the
        // antimeridian reads as framed (e.g. 190…220, not -180…-140).
        return (Math.Clamp(south, MinLat, MaxLat), west, Math.Clamp(north, MinLat, MaxLat), east);
    }

    private static ToolError? Validate(double value, string name, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return new InvalidArgument(name, $"value {value} is not a finite number");
        if (value < min || value > max)
            return new InvalidArgument(name, $"value {value} is outside the supported range [{min}, {max}]");
        return null;
    }

    private static Task<ToolResult<SetViewportResult>> Ok(SetViewportResult value)
        => Task.FromResult(ToolResult<SetViewportResult>.Ok(value));

    private static Task<ToolResult<SetViewportResult>> Err(ToolError error)
        => Task.FromResult(ToolResult<SetViewportResult>.Err(error));
}
