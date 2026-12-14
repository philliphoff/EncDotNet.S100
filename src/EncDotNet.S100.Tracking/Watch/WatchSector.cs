using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A part of a <see cref="WatchArea"/> that one operator can cover: a
/// polygon drawn inside it, or another area grouped under it.
/// </summary>
/// <remarks>
/// <para>
/// S-127 Edition 2.0.0 doesn't model sectors, so the operator defines them
/// (design note <c>vts-watch-ux.md</c>, P1). A sector's surfaces should lie
/// inside its area; only the part inside the area counts
/// (<see cref="WatchArea.SectorAt"/> tests the area first).
/// </para>
/// <para>
/// Containment follows <see cref="GeoGeometry.RingContains"/>: a position on
/// an edge two sectors share is in exactly one of them, so sectors that tile
/// an area never both claim a vessel nor both miss it.
/// </para>
/// </remarks>
public sealed class WatchSector
{
    /// <summary>A sector of one or more surfaces.</summary>
    /// <param name="id">The sector's id, unique within its area.</param>
    /// <param name="name">The name the operator sees, such as "Inner harbour".</param>
    /// <param name="surfaces">The sector's surfaces, each with its holes; at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty, or a surface has fewer than three vertices.</exception>
    public WatchSector(string id, string name, IReadOnlyList<SurfacePart> surfaces)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(name);
        Id = id;
        Name = name;
        Surfaces = WatchShape.Check(surfaces, nameof(surfaces));
        Bounds = WatchShape.Bounds(Surfaces);
    }

    /// <summary>A sector of one polygon.</summary>
    /// <param name="id">The sector's id, unique within its area.</param>
    /// <param name="name">The name the operator sees.</param>
    /// <param name="exteriorRing">The polygon's exterior ring; at least three vertices.</param>
    /// <param name="holes">The polygon's holes, or <see langword="null"/> for none.</param>
    public WatchSector(string id, string name, IReadOnlyList<GeoPosition> exteriorRing, IReadOnlyList<IReadOnlyList<GeoPosition>>? holes = null)
        : this(id, name, WatchShape.Polygon(exteriorRing, holes))
    {
    }

    /// <summary>The sector's id, unique within its area.</summary>
    public string Id { get; }

    /// <summary>The name the operator sees.</summary>
    public string Name { get; }

    /// <summary>The sector's surfaces, each with its holes.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; }

    /// <summary>The box round the sector's surfaces, as <see cref="GeoGeometry.Bounds(IReadOnlyList{GeoPosition})"/> gives it.</summary>
    public BoundingBox Bounds { get; }

    /// <summary>Whether a position is inside one of the sector's surfaces and outside its holes.</summary>
    /// <param name="position">The position.</param>
    /// <returns><see langword="true"/> when the sector contains it.</returns>
    public bool Contains(GeoPosition position) =>
        WatchShape.InBounds(Bounds, position) && GeoGeometry.Contains(Surfaces, position);
}
