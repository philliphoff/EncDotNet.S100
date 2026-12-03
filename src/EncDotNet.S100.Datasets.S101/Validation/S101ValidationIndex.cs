using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Operation.Union;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The geometric primitive of an S-101 spatial record, by its record name
/// (RCNM, S-100 Part 10a §10a-5).
/// </summary>
internal enum S101Primitive
{
    /// <summary>No spatial record, or one the index doesn't know.</summary>
    None,

    /// <summary>A point (RCNM 110).</summary>
    Point,

    /// <summary>A multi-point (RCNM 115).</summary>
    MultiPoint,

    /// <summary>A curve or composite curve (RCNM 120, 125).</summary>
    Curve,

    /// <summary>A surface (RCNM 130).</summary>
    Surface,
}

/// <summary>
/// An index of one S-101 dataset's geometry and associations, built once per
/// <see cref="S101DatasetView"/> and shared by the S-158:101 checks in
/// <see cref="S101DatasetRules"/>.
/// </summary>
/// <remarks>
/// <para>
/// Geometry is built with NetTopologySuite in the dataset's integer
/// coordinate units (longitude × CMFX, latitude × CMFY), so it is planar in
/// longitude and latitude and one unit is the 1/CMF spatial tolerance
/// S-158:101 Ed 1.1.0 §8 sets. The S-58 pack's <c>S58Cell</c> takes the
/// same approach for S-57.
/// </para>
/// <para>
/// Topology checks (shared curves) work on curve segment records
/// (RCNM 120): composite curves are expanded to their segments, with each
/// segment's orientation combined along the way.
/// </para>
/// </remarks>
internal sealed class S101ValidationIndex
{
    private const byte RcnmPoint = 110;
    private const byte RcnmMultiPoint = 115;
    private const byte RcnmCurve = 120;
    private const byte RcnmCompositeCurve = 125;
    private const byte RcnmSurface = 130;
    private const int MaxCompositeDepth = 32;

    private static readonly ConditionalWeakTable<S101DatasetView, S101ValidationIndex> Cache = new();

    private readonly Dictionary<uint, Geometry?> _featureGeometry = new();
    private readonly Dictionary<uint, Geometry?> _surfaces = new();
    private readonly Dictionary<string, object> _memo = new(StringComparer.Ordinal);

    private S101ValidationIndex(S101DatasetView view)
    {
        View = view;
        foreach (var f in view.Features)
            FeaturesByRecordId.TryAdd(f.Raw.RecordId, f);
    }

    /// <summary>The geometry factory; coordinates are integer dataset units.</summary>
    public static GeometryFactory Factory { get; } = new();

    /// <summary>The dataset the index is over.</summary>
    public S101DatasetView View { get; }

    /// <summary>The underlying document.</summary>
    public S101Document Document => View.Raw;

    /// <summary>Features by record id (RCID); the first wins when an id repeats.</summary>
    public Dictionary<uint, S101FeatureView> FeaturesByRecordId { get; } = new();

    /// <summary>Returns the index for <paramref name="view"/>, building it once.</summary>
    public static S101ValidationIndex For(S101DatasetView view) => Cache.GetValue(view, v => new S101ValidationIndex(v));

    /// <summary>Caches a value derived from the dataset under <paramref name="key"/>.</summary>
    public T Memo<T>(string key, Func<T> build)
        where T : notnull
    {
        if (_memo.TryGetValue(key, out var cached)) return (T)cached;
        var value = build();
        _memo[key] = value;
        return value;
    }

    // ── Primitives ──────────────────────────────────────────────────────

    /// <summary>The primitive of a spatial record name (RCNM).</summary>
    public static S101Primitive PrimitiveOf(byte recordName) => recordName switch
    {
        RcnmPoint => S101Primitive.Point,
        RcnmMultiPoint => S101Primitive.MultiPoint,
        RcnmCurve or RcnmCompositeCurve => S101Primitive.Curve,
        RcnmSurface => S101Primitive.Surface,
        _ => S101Primitive.None,
    };

    /// <summary>
    /// The primitive of a feature: that of its first spatial association, or
    /// <see cref="S101Primitive.None"/> when it has none.
    /// </summary>
    public static S101Primitive PrimitiveOf(S101FeatureView feature)
        => feature.SpatialAssociations.Count == 0 ? S101Primitive.None : PrimitiveOf(feature.SpatialAssociations[0].RecordName);

    // ── Geometry ────────────────────────────────────────────────────────

    /// <summary>
    /// The geometry of a feature: the union of every spatial record it
    /// references, made valid; <see langword="null"/> when none resolves.
    /// </summary>
    public Geometry? Geometry(S101FeatureView feature)
    {
        if (_featureGeometry.TryGetValue(feature.Raw.RecordId, out var cached)) return cached;
        var parts = new List<Geometry>();
        foreach (var sa in feature.SpatialAssociations)
        {
            if (SpatialGeometry(sa.RecordName, sa.RecordId) is { IsEmpty: false } g) parts.Add(g);
        }
        Geometry? geometry = parts.Count switch
        {
            0 => null,
            1 => parts[0],
            _ => Factory.BuildGeometry(parts),
        };
        _featureGeometry[feature.Raw.RecordId] = geometry;
        return geometry;
    }

    /// <summary>The geometry of one spatial record, or <see langword="null"/> when it doesn't resolve.</summary>
    public Geometry? SpatialGeometry(byte recordName, uint recordId)
    {
        switch (recordName)
        {
            case RcnmPoint:
                return Document.Points.TryGetValue(recordId, out var p) ? Factory.CreatePoint(new Coordinate(p.X, p.Y)) : null;
            case RcnmMultiPoint:
                return Document.MultiPoints.TryGetValue(recordId, out var mp) && mp.Points.Count > 0
                    ? Factory.CreateMultiPoint([.. mp.Points.Select(c => Factory.CreatePoint(new Coordinate(c.X, c.Y)))])
                    : null;
            case RcnmCurve:
            case RcnmCompositeCurve:
                var path = new List<(int Y, int X)>();
                if (!S101SpatialGeometry.AppendCurvePath(Document, recordName, recordId, reverse: false, path) || path.Count < 2)
                    return null;
                return Factory.CreateLineString(Coordinates(path));
            case RcnmSurface:
                return Surface(recordId);
            default:
                return null;
        }
    }

    /// <summary>
    /// The area of a surface record, made valid (a polygon, or several when
    /// fixing a self-touching ring splits it), or <see langword="null"/>.
    /// </summary>
    public Geometry? Surface(uint recordId)
    {
        if (_surfaces.TryGetValue(recordId, out var cached)) return cached;
        Geometry? area = null;
        if (Document.Surfaces.TryGetValue(recordId, out var surface))
        {
            LinearRing? shell = null;
            var holes = new List<LinearRing>();
            foreach (var (points, usage) in S101SpatialGeometry.ResolveRings(Document, surface))
            {
                if (points is null || points.Count < 4 || points[0] != points[^1]) continue;
                var ring = Factory.CreateLinearRing(Coordinates(points));
                if (usage == 2) holes.Add(ring);
                else shell ??= ring;
            }
            if (shell is not null)
            {
                Geometry g = Factory.CreatePolygon(shell, [.. holes]);
                area = g.IsValid ? g : GeometryFixer.Fix(g);
            }
        }
        _surfaces[recordId] = area;
        return area;
    }

    /// <summary>
    /// The union of the surfaces of every feature of <paramref name="types"/>
    /// whose primitive is a surface and that <paramref name="where"/> accepts,
    /// or an empty geometry.
    /// </summary>
    public Geometry SurfaceUnion(IEnumerable<string> types, Func<S101FeatureView, bool>? where = null)
    {
        var polygons = new List<Geometry>();
        foreach (var type in types)
        {
            foreach (var f in View.OfType(type))
            {
                if (where is not null && !where(f)) continue;
                foreach (var sa in f.SpatialAssociations)
                {
                    if (sa.RecordName != RcnmSurface) continue;
                    if (Surface(sa.RecordId) is { IsEmpty: false } area) polygons.Add(area);
                }
            }
        }
        if (polygons.Count == 0) return Factory.CreatePolygon();
        var union = UnaryUnionOp.Union(polygons) ?? Factory.CreatePolygon();
        return union.IsValid ? union : GeometryFixer.Fix(union);
    }

    /// <summary>
    /// The surface union of <paramref name="types"/>, cached under a key made
    /// from the type names.
    /// </summary>
    public Geometry SurfaceUnion(params string[] types)
        => Memo("union:" + string.Join(',', types), () => SurfaceUnion(types, null));

    /// <summary>
    /// A prepared copy of <paramref name="area"/> grown by the 1/CMF tolerance,
    /// for "is covered by" tests that accept a geometry on the area's boundary.
    /// </summary>
    public static IPreparedGeometry Tolerant(Geometry area)
        => PreparedGeometryFactory.Prepare(area.IsEmpty ? area : area.Buffer(Tolerance));

    /// <summary>
    /// A prepared copy of <paramref name="area"/> shrunk by the 1/CMF tolerance,
    /// for "overlaps the interior" tests that ignore a geometry on its boundary.
    /// </summary>
    public static IPreparedGeometry Interior(Geometry area)
        => PreparedGeometryFactory.Prepare(area.IsEmpty ? area : area.Buffer(-Tolerance));

    /// <summary>The spatial tolerance, one dataset unit (1/CMF, S-158:101 Ed 1.1.0 §8).</summary>
    public const double Tolerance = 1.0;

    /// <summary>
    /// Whether <paramref name="a"/> and <paramref name="b"/> differ by more
    /// than the tolerance: some part of their symmetric difference is wider
    /// than one unit.
    /// </summary>
    public static bool DifferBeyondTolerance(Geometry a, Geometry b)
    {
        if (a.IsEmpty && b.IsEmpty) return false;
        var difference = a.SymmetricDifference(b);
        return !difference.IsEmpty && !difference.Buffer(-Tolerance).IsEmpty;
    }

    /// <summary>
    /// Whether two areas share interior wider than the tolerance: their
    /// intersection, shrunk by one unit, isn't empty.
    /// </summary>
    public static bool OverlapBeyondTolerance(Geometry a, Geometry b)
    {
        if (!a.EnvelopeInternal.Intersects(b.EnvelopeInternal)) return false;
        var intersection = a.Intersection(b);
        return intersection.Dimension == Dimension.Surface && !intersection.Buffer(-Tolerance).IsEmpty;
    }

    /// <summary>
    /// The location of a finding about <paramref name="geometry"/>: its WGS-84
    /// envelope, or its position when it is a single point.
    /// </summary>
    public S101FindingLocation Locate(Geometry geometry)
    {
        if (geometry.IsEmpty) return default;
        var (cmfX, cmfY) = S101SpatialGeometry.EffectiveCmf(Document.StructureInfo);
        var e = geometry.EnvelopeInternal;
        if (e.Width == 0 && e.Height == 0)
            return new S101FindingLocation(new GeoPosition(e.MinY / cmfY, e.MinX / cmfX), null);
        return new S101FindingLocation(null, new BoundingBox(e.MinY / cmfY, e.MinX / cmfX, e.MaxY / cmfY, e.MaxX / cmfX));
    }

    /// <summary>Converts encoded (Y, X) vertices to NTS coordinates (X, Y).</summary>
    public static Coordinate[] Coordinates(IReadOnlyList<(int Y, int X)> path)
    {
        var coordinates = new Coordinate[path.Count];
        for (int i = 0; i < path.Count; i++) coordinates[i] = new Coordinate(path[i].X, path[i].Y);
        return coordinates;
    }

    // ── Curve topology ──────────────────────────────────────────────────

    /// <summary>
    /// The curve segments (RCNM 120) a spatial record is built from, with
    /// whether each is traversed in reverse: a curve, every component of a
    /// composite curve, or every curve of every ring of a surface.
    /// </summary>
    public IEnumerable<(uint Curve, bool Reversed)> Segments(byte recordName, uint recordId, bool reverse)
    {
        var sink = new List<(uint, bool)>();
        AppendSegments(recordName, recordId, reverse, sink, 0);
        return sink;
    }

    /// <summary>The curve segments of every spatial record a feature references.</summary>
    public List<(uint Curve, bool Reversed)> Segments(S101FeatureView feature)
    {
        var sink = new List<(uint, bool)>();
        foreach (var sa in feature.SpatialAssociations)
            AppendSegments(sa.RecordName, sa.RecordId, sa.Orientation == 2, sink, 0);
        return sink;
    }

    private void AppendSegments(byte recordName, uint recordId, bool reverse, List<(uint, bool)> sink, int depth)
    {
        switch (recordName)
        {
            case RcnmCurve:
                if (Document.CurveSegments.ContainsKey(recordId)) sink.Add((recordId, reverse));
                break;
            case RcnmCompositeCurve when depth < MaxCompositeDepth:
                if (!Document.CompositeCurves.TryGetValue(recordId, out var composite)) break;
                foreach (var c in composite.CurveComponents)
                    AppendSegments(c.RecordName, c.RecordId, (c.Orientation == 2) != reverse, sink, depth + 1);
                break;
            case RcnmSurface:
                if (!Document.Surfaces.TryGetValue(recordId, out var surface)) break;
                foreach (var r in surface.RingAssociations)
                    AppendSegments(r.RecordName, r.RecordId, (r.Orientation == 2) != reverse, sink, depth + 1);
                break;
        }
    }

    /// <summary>The line of a curve segment record, or <see langword="null"/>.</summary>
    public LineString? CurveLine(uint curveId)
    {
        var path = new List<(int Y, int X)>();
        return S101SpatialGeometry.AppendCurvePath(Document, RcnmCurve, curveId, reverse: false, path) && path.Count >= 2
            ? Factory.CreateLineString(Coordinates(path))
            : null;
    }

    /// <summary>
    /// For every curve segment used by the surfaces of features of
    /// <paramref name="types"/>, the distinct features that use it. Only
    /// features whose primitive is a surface count: a LandArea curve, for
    /// example, isn't part of the skin of the earth.
    /// </summary>
    public Dictionary<uint, List<S101FeatureView>> CurveUsers(IEnumerable<string> types)
    {
        var users = new Dictionary<uint, List<S101FeatureView>>();
        foreach (var type in types)
        {
            foreach (var f in View.OfType(type))
            {
                if (PrimitiveOf(f) != S101Primitive.Surface) continue;
                foreach (var (curve, _) in Segments(f).DistinctBy(s => s.Curve))
                {
                    if (!users.TryGetValue(curve, out var list)) users[curve] = list = new List<S101FeatureView>();
                    list.Add(f);
                }
            }
        }
        return users;
    }

    // ── Associations ────────────────────────────────────────────────────

    /// <summary>
    /// The feature pairs linked by the feature association
    /// <paramref name="association"/>, as (feature in role
    /// <paramref name="firstRole"/>, other feature). An association recorded on
    /// either feature counts once; the role code names the role of the feature
    /// the association points at (S-100 Part 10a §10a-5.8.6).
    /// </summary>
    public List<(S101FeatureView First, S101FeatureView Second)> Associated(string association, string firstRole)
    {
        return Memo($"assoc:{association}:{firstRole}", () =>
        {
            var pairs = new List<(S101FeatureView, S101FeatureView)>();
            var seen = new HashSet<(uint, uint)>();
            foreach (var f in View.Features)
            {
                foreach (var a in f.FeatureAssociations)
                {
                    if (!Document.FeatureAssociationCatalogue.TryGetValue(a.NumericCode, out var code)
                        || !string.Equals(code, association, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!FeaturesByRecordId.TryGetValue(a.RecordId, out var target)) continue;
                    Document.RoleCatalogue.TryGetValue(a.RoleCode, out var role);
                    var targetIsFirst = string.Equals(role, firstRole, StringComparison.OrdinalIgnoreCase);
                    var (first, second) = targetIsFirst ? (target, f) : (f, target);
                    if (seen.Add((first.Raw.RecordId, second.Raw.RecordId))) pairs.Add((first, second));
                }
            }
            return pairs;
        });
    }

    // ── Attributes ──────────────────────────────────────────────────────

    /// <summary>
    /// The top-level simple attribute <paramref name="acronym"/> of a feature:
    /// whether it is present, and its value, or <see langword="null"/> when it
    /// is present with no value (unknown, S-101 DCEG §2.4.3).
    /// </summary>
    public static (bool Present, string? Value) Attribute(S101FeatureView feature, string acronym)
    {
        foreach (var a in feature.Attributes)
        {
            if (a.ParentIndex != 0 || !string.Equals(a.Acronym, acronym, StringComparison.OrdinalIgnoreCase)) continue;
            return (true, string.IsNullOrEmpty(a.Value) ? null : a.Value);
        }
        return (false, null);
    }

    /// <summary>The numeric value of a top-level simple attribute, or <see langword="null"/>.</summary>
    public static double? Number(S101FeatureView feature, string acronym)
        => Attribute(feature, acronym).Value is { } text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>
    /// The instances of complex attribute <paramref name="complex"/> on a
    /// feature, each as its sub-attribute rows (those whose <c>PAIX</c> points
    /// at the instance, S-100 Part 10a §10a-5.8.3).
    /// </summary>
    public static List<List<S101AttributeView>> Instances(S101FeatureView feature, string complex)
    {
        var instances = new List<List<S101AttributeView>>();
        var rows = feature.Attributes;
        for (int i = 0; i < rows.Count; i++)
        {
            if (!string.Equals(rows[i].Acronym, complex, StringComparison.OrdinalIgnoreCase)) continue;
            var position = (ushort)(i + 1);
            instances.Add([.. rows.Where(r => r.ParentIndex == position)]);
        }
        return instances;
    }

    /// <summary>
    /// Sub-attribute <paramref name="sub"/> of the first instance of
    /// <paramref name="complex"/>: whether it is present, and its value, or
    /// <see langword="null"/> when it is unknown.
    /// </summary>
    public static (bool Present, string? Value) SubAttribute(S101FeatureView feature, string complex, string sub)
    {
        foreach (var instance in Instances(feature, complex))
        {
            foreach (var a in instance)
            {
                if (string.Equals(a.Acronym, sub, StringComparison.OrdinalIgnoreCase))
                    return (true, string.IsNullOrEmpty(a.Value) ? null : a.Value);
            }
        }
        return (false, null);
    }

    /// <summary>The numeric value of a sub-attribute of the first instance of a complex attribute, or <see langword="null"/>.</summary>
    public static double? SubNumber(S101FeatureView feature, string complex, string sub)
        => SubAttribute(feature, complex, sub).Value is { } text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
