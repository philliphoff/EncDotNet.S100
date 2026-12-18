using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A charted area an <see cref="AnchorWatch"/> asks about: an anchorage, a
/// fairway or a part of a traffic separation scheme.
/// </summary>
public sealed class AnchorGround
{
    private readonly BoundingBox _bounds;

    /// <summary>A charted area.</summary>
    /// <param name="name">Its name, or <see langword="null"/> when the chart gives none.</param>
    /// <param name="surfaces">Its surfaces, each with its holes; at least one.</param>
    /// <exception cref="ArgumentException">There is no surface, or one has fewer than three vertices.</exception>
    public AnchorGround(string? name, IReadOnlyList<SurfacePart> surfaces)
    {
        Name = string.IsNullOrWhiteSpace(name) ? null : name;
        Surfaces = WatchShape.Check(surfaces, nameof(surfaces));
        _bounds = WatchShape.Bounds(Surfaces);
    }

    /// <summary>The area's name, or <see langword="null"/> when the chart gives none.</summary>
    public string? Name { get; }

    /// <summary>The area's surfaces, each with its holes.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; }

    /// <summary>Whether a position is inside one of the surfaces and outside its holes.</summary>
    /// <param name="position">The position.</param>
    /// <returns><see langword="true"/> when the area contains it.</returns>
    public bool Contains(GeoPosition position) =>
        WatchShape.InBounds(_bounds, position) && GeoGeometry.Contains(Surfaces, position);

    // Whether a corner of either is inside the other.
    internal bool Reaches(WatchArea area) =>
        Surfaces.Any(s => s.ExteriorRing.Any(area.Contains)) || area.Surfaces.Any(s => s.ExteriorRing.Any(Contains));
}
