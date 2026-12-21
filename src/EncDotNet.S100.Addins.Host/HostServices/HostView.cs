using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// What a host's maps show, read by <see cref="IHostViewSource"/> for
/// <see cref="Protocol.AddinHostServices.ViewV1"/>.
/// </summary>
/// <param name="Maps">Each map, in its order on screen.</param>
/// <param name="Palette">The palette the maps are drawn in, or <see langword="null"/> when the host has none.</param>
public sealed record HostView(IReadOnlyList<HostMapView> Maps, PaletteType? Palette)
{
    /// <summary>A view with no maps.</summary>
    public static HostView None { get; } = new([], null);
}

/// <summary>One map of a <see cref="HostView"/>.</summary>
/// <param name="MapId">The map's id, stable while the map is open.</param>
public sealed record HostMapView(string MapId)
{
    /// <summary>Whether it's the map the user is working in.</summary>
    public bool IsActive { get; init; }

    /// <summary>
    /// The area it shows, in WGS 84, or <see langword="null"/> before it's
    /// laid out. The east edge is less than the west edge when the area
    /// crosses the antimeridian.
    /// </summary>
    public BoundingBox? Extent { get; init; }

    /// <summary>Its scale denominator at the centre, or <see langword="null"/> when unknown.</summary>
    public double? ScaleDenominator { get; init; }

    /// <summary>
    /// The time it draws time-dependent data at, when it doesn't follow the
    /// clock; <see langword="null"/> when it follows the clock or has no such data.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// Whether its time follows the host's clock, plus
    /// <see cref="ClockOffset"/>.
    /// </summary>
    public bool FollowsClock { get; init; }

    /// <summary>How far its time is ahead of the clock, when it follows the clock.</summary>
    public TimeSpan ClockOffset { get; init; }
}

/// <summary>What a host's maps show, for <see cref="Protocol.AddinHostServices.ViewV1"/>.</summary>
/// <remarks>Implementations must be safe to call from several threads at once.</remarks>
public interface IHostViewSource
{
    /// <summary>Reads the view now.</summary>
    /// <returns>The view.</returns>
    HostView Read();

    /// <summary>Raised when the view may have changed, on any thread.</summary>
    event EventHandler? Changed;
}
