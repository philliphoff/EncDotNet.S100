using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// An area of water a shore operator watches, without own ship: a polygon
/// (with holes), its sectors, its close-approach limits and, when it came
/// from a chart, the feature it came from.
/// </summary>
/// <remarks>
/// <para>
/// The watch model of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P1). Close approaches between vessels, reporting
/// points and anchor watch apply inside watch areas only, each with the
/// area's own <see cref="Limits"/>. An area is drawn by the operator or made
/// from a charted <c>VesselTrafficServiceArea</c>, ship reporting service or
/// <c>AnchorageArea</c> (S-101 FC 2.0.0/2.1.0, S-127 FC 2.0.0), which
/// <see cref="Source"/> then names.
/// </para>
/// <para>
/// The area is immutable: an edit (a new name, sector or limit) makes a new
/// area with the same <see cref="Id"/>, through the
/// <see cref="WatchArea(WatchArea)"/> copy constructor and the
/// <see langword="init"/> properties.
/// </para>
/// <para>
/// Positions on an edge follow <see cref="GeoGeometry.RingContains"/>: a
/// position on an edge two areas or two sectors share is inside exactly one
/// of them.
/// </para>
/// </remarks>
public sealed class WatchArea
{
    private readonly IReadOnlyList<WatchSector> _sectors = [];
    private readonly WatchLimits _limits = WatchLimits.Standard;
    private readonly IReadOnlyList<ReportingLine> _reportingLines = [];

    /// <summary>An area of one or more surfaces.</summary>
    /// <param name="id">The area's id, unique among the watch's areas.</param>
    /// <param name="name">The name the operator sees, such as the charted feature's name.</param>
    /// <param name="surfaces">The area's surfaces, each with its holes; at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty, or a surface has fewer than three vertices.</exception>
    public WatchArea(string id, string name, IReadOnlyList<SurfacePart> surfaces)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(name);
        Id = id;
        Name = name;
        Surfaces = WatchShape.Check(surfaces, nameof(surfaces));
        Bounds = WatchShape.Bounds(Surfaces);
    }

    /// <summary>An area of one polygon.</summary>
    /// <param name="id">The area's id, unique among the watch's areas.</param>
    /// <param name="name">The name the operator sees.</param>
    /// <param name="exteriorRing">The polygon's exterior ring; at least three vertices.</param>
    /// <param name="holes">The polygon's holes, or <see langword="null"/> for none.</param>
    public WatchArea(string id, string name, IReadOnlyList<GeoPosition> exteriorRing, IReadOnlyList<IReadOnlyList<GeoPosition>>? holes = null)
        : this(id, name, WatchShape.Polygon(exteriorRing, holes))
    {
    }

    /// <summary>A copy of an area, to change with the <see langword="init"/> properties.</summary>
    /// <param name="other">The area to copy.</param>
    public WatchArea(WatchArea other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Id = other.Id;
        Name = other.Name;
        Surfaces = other.Surfaces;
        Bounds = other.Bounds;
        _sectors = other._sectors;
        _limits = other._limits;
        _reportingLines = other._reportingLines;
        Source = other.Source;
    }

    /// <summary>The area's id, unique among the watch's areas.</summary>
    public string Id { get; }

    /// <summary>The name the operator sees.</summary>
    public string Name { get; init; }

    /// <summary>The area's surfaces, each with its holes.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; }

    /// <summary>
    /// The box round the area's surfaces, as
    /// <see cref="GeoGeometry.Bounds(IReadOnlyList{GeoPosition})"/> gives it:
    /// what a host asks its AIS inputs for, whatever the view shows.
    /// </summary>
    public BoundingBox Bounds { get; }

    /// <summary>
    /// The area's sectors, in the operator's order; empty when the area
    /// isn't split. Sector ids are unique within the area.
    /// </summary>
    /// <exception cref="ArgumentException">Two sectors share an id.</exception>
    public IReadOnlyList<WatchSector> Sectors
    {
        get => _sectors;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sector in value)
            {
                ArgumentNullException.ThrowIfNull(sector, nameof(value));
                if (!ids.Add(sector.Id))
                {
                    throw new ArgumentException($"Two sectors share the id '{sector.Id}'.", nameof(value));
                }
            }

            _sectors = value.ToArray();
        }
    }

    /// <summary>The area's close-approach limits. Defaults to <see cref="WatchLimits.Standard"/>.</summary>
    public WatchLimits Limits
    {
        get => _limits;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _limits = value;
        }
    }

    /// <summary>
    /// The area's reporting lines (design note P4): the charted calling-in
    /// points inside it and the lines the operator drew, in the operator's
    /// order; empty when it has none. Line ids are unique within the area.
    /// </summary>
    /// <exception cref="ArgumentException">Two lines share an id.</exception>
    public IReadOnlyList<ReportingLine> ReportingLines
    {
        get => _reportingLines;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in value)
            {
                ArgumentNullException.ThrowIfNull(line, nameof(value));
                if (!ids.Add(line.Id))
                {
                    throw new ArgumentException($"Two reporting lines share the id '{line.Id}'.", nameof(value));
                }
            }

            _reportingLines = value.ToArray();
        }
    }

    /// <summary>The chart feature the area was made from, or <see langword="null"/> for a drawn area.</summary>
    public WatchFeatureLink? Source { get; init; }

    /// <summary>Whether a position is inside one of the area's surfaces and outside its holes.</summary>
    /// <param name="position">The position.</param>
    /// <returns><see langword="true"/> when the area contains it.</returns>
    public bool Contains(GeoPosition position) =>
        WatchShape.InBounds(Bounds, position) && GeoGeometry.Contains(Surfaces, position);

    /// <summary>The sector with an id, or <see langword="null"/> when the area has none by that id.</summary>
    /// <param name="sectorId">The sector id.</param>
    /// <returns>The sector, or <see langword="null"/>.</returns>
    public WatchSector? FindSector(string sectorId)
    {
        ArgumentNullException.ThrowIfNull(sectorId);
        foreach (var sector in _sectors)
        {
            if (string.Equals(sector.Id, sectorId, StringComparison.Ordinal))
            {
                return sector;
            }
        }

        return null;
    }

    /// <summary>
    /// The sector a position is in: the first of <see cref="Sectors"/> that
    /// contains it, when the area does.
    /// </summary>
    /// <param name="position">The position.</param>
    /// <returns>
    /// The sector, or <see langword="null"/> when the position is outside the
    /// area, or inside it but in no sector.
    /// </returns>
    public WatchSector? SectorAt(GeoPosition position) =>
        _sectors.Count == 0 ? null : Locate(position)?.Sector;

    /// <summary>Where a position is in this area.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The area and its sector at the position, or <see langword="null"/> when the area doesn't contain it.</returns>
    public WatchLocation? Locate(GeoPosition position)
    {
        if (!Contains(position))
        {
            return null;
        }

        foreach (var sector in _sectors)
        {
            if (sector.Contains(position))
            {
                return new WatchLocation(this, sector);
            }
        }

        return new WatchLocation(this, null);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";
}
