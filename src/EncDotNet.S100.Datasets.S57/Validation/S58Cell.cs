using System.Runtime.CompilerServices;
using EncDotNet.S57;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// An index of one S-57 cell's records and chain-node topology (S-57 Part 3
/// §5, §7.7), built once per <see cref="S57Document"/> and shared by the S-58
/// §3.1 checks in <see cref="S58Rules"/>. Coordinates stay in the cell's
/// integer units (lon × COMF, lat × COMF), so geometry is planar in lon/lat
/// and one unit is the 1/CMF tolerance S-58 uses.
/// </summary>
internal sealed class S58Cell
{
    private static readonly ConditionalWeakTable<S57Document, S58Cell> Cache = new();

    public const int RcnmFeature = 100;
    public const int RcnmIsolatedNode = 110;
    public const int RcnmConnectedNode = 120;
    public const int RcnmEdge = 130;
    public const int RcnmFace = 140;

    public static readonly GeometryFactory Factory = new();

    private S58Cell(S57Document document)
    {
        Document = document;
        foreach (var vector in document.VectorRecords)
        {
            var key = Key(vector.RecordName);
            if (!Vectors.ContainsKey(key)) Vectors[key] = vector;
        }

        foreach (var vector in document.VectorRecords)
        {
            var code = vector.RecordName.RecordNameCode;
            if (code is RcnmConnectedNode or RcnmIsolatedNode)
            {
                if (vector.Coordinates2D.Count > 0)
                    Nodes[Key(vector.RecordName)] = new Coordinate(vector.Coordinates2D[0].X, vector.Coordinates2D[0].Y);
                else if (vector.Soundings.Count > 0)
                    Nodes[Key(vector.RecordName)] = new Coordinate(vector.Soundings[0].X, vector.Soundings[0].Y);
            }
        }

        foreach (var vector in document.VectorRecords)
        {
            if (vector.RecordName.RecordNameCode != RcnmEdge) continue;
            var begin = IndexOf(vector.VectorPointers, S57TopologyIndicator.Beginning);
            var end = IndexOf(vector.VectorPointers, S57TopologyIndicator.End);
            if (begin < 0 || end < 0) continue;
            var beginKey = Key(vector.VectorPointers[begin].Name);
            var endKey = Key(vector.VectorPointers[end].Name);
            if (!Nodes.TryGetValue(beginKey, out var b) || !Nodes.TryGetValue(endKey, out var e)) continue;

            var coordinates = new List<Coordinate>(vector.Coordinates2D.Count + 2) { b };
            coordinates.AddRange(vector.Coordinates2D.Select(c => new Coordinate(c.X, c.Y)));
            coordinates.Add(e);
            Edges[Key(vector.RecordName)] = new Edge(beginKey, endKey, [.. coordinates]);
        }
    }

    public S57Document Document { get; }

    /// <summary>Vector records by (RCNM, RCID); the first wins when a name repeats.</summary>
    public Dictionary<(int Rcnm, int Rcid), S57VectorRecord> Vectors { get; } = new();

    /// <summary>Node positions by (RCNM, RCID).</summary>
    public Dictionary<(int Rcnm, int Rcid), Coordinate> Nodes { get; } = new();

    /// <summary>Edges whose begin and end nodes resolve, by (RCNM, RCID).</summary>
    public Dictionary<(int Rcnm, int Rcid), Edge> Edges { get; } = new();

    public static S58Cell For(S57Document document) => Cache.GetValue(document, d => new S58Cell(d));

    public static (int Rcnm, int Rcid) Key(S57RecordName name) => (name.RecordNameCode, name.RecordId);

    /// <summary>The index of the first VRPT pointer with topology <paramref name="topology"/>, or −1.</summary>
    public static int IndexOf(IReadOnlyList<S57VectorPointer> pointers, S57TopologyIndicator topology)
    {
        for (int i = 0; i < pointers.Count; i++)
        {
            if (pointers[i].Topology == topology) return i;
        }
        return -1;
    }

    // ── Edges and rings ─────────────────────────────────────────────────

    /// <summary>An edge: begin and end node, and its coordinates from begin to end.</summary>
    public sealed record Edge((int, int) Begin, (int, int) End, Coordinate[] Coordinates);

    /// <summary>An edge as a feature uses it: in its own direction, or reversed.</summary>
    public sealed record DirectedEdge(S57SpatialPointer Pointer, Edge Edge, bool Reversed)
    {
        public (int, int) Start => Reversed ? Edge.End : Edge.Begin;

        public (int, int) Finish => Reversed ? Edge.Begin : Edge.End;

        public IEnumerable<Coordinate> Coordinates => Reversed ? Edge.Coordinates.Reverse() : Edge.Coordinates;

        /// <summary>Whether this edge and <paramref name="other"/> share a node.</summary>
        public bool Touches(DirectedEdge other)
            => Edge.Begin == other.Edge.Begin || Edge.Begin == other.Edge.End
                || Edge.End == other.Edge.Begin || Edge.End == other.Edge.End;
    }

    /// <summary>The edges a feature references that resolve, in FSPT order.</summary>
    public List<DirectedEdge> DirectedEdges(S57FeatureRecord feature)
    {
        var edges = new List<DirectedEdge>(feature.SpatialPointers.Count);
        foreach (var pointer in feature.SpatialPointers)
        {
            if (pointer.Name.RecordNameCode != RcnmEdge) continue;
            if (!Edges.TryGetValue(Key(pointer.Name), out var edge)) continue;
            edges.Add(new DirectedEdge(pointer, edge, pointer.Orientation == S57Orientation.Reverse));
        }
        return edges;
    }

    /// <summary>
    /// One boundary of an area feature: its edges in FSPT order. A ring ends
    /// where its last edge returns to the first edge's start, or where the
    /// usage changes between exterior (USAG 1 or 3) and interior (2).
    /// </summary>
    public sealed class Ring(List<DirectedEdge> edges)
    {
        public List<DirectedEdge> Edges { get; } = edges;

        /// <summary>Whether any edge is marked exterior (USAG 1 or 3).</summary>
        public bool IsExterior => Edges.Any(e => e.Pointer.Usage is S57UsageIndicator.Exterior or S57UsageIndicator.ExteriorTruncated);

        /// <summary>Whether every node the ring's edges reach is reached an even number of times.</summary>
        public bool IsClosed
        {
            get
            {
                var degree = new Dictionary<(int, int), int>();
                foreach (var e in Edges)
                {
                    degree[e.Edge.Begin] = degree.GetValueOrDefault(e.Edge.Begin) + 1;
                    degree[e.Edge.End] = degree.GetValueOrDefault(e.Edge.End) + 1;
                }
                return degree.Count > 0 && degree.Values.All(d => d % 2 == 0);
            }
        }

        /// <summary>Whether each edge starts where the one before it finishes, and the last returns to the first.</summary>
        public bool IsChained
        {
            get
            {
                for (int i = 0; i < Edges.Count; i++)
                {
                    if (Edges[i].Finish != Edges[(i + 1) % Edges.Count].Start) return false;
                }
                return Edges.Count > 0;
            }
        }

        public HashSet<(int, int)> NodeKeys => [.. Edges.SelectMany(e => new[] { e.Edge.Begin, e.Edge.End })];

        /// <summary>The ring's closed coordinate sequence, or <see langword="null"/> when it isn't chained.</summary>
        public Coordinate[]? Coordinates()
        {
            if (!IsChained) return null;
            var coordinates = new List<Coordinate>();
            foreach (var e in Edges)
            {
                foreach (var c in e.Coordinates)
                {
                    if (coordinates.Count == 0 || !coordinates[^1].Equals2D(c)) coordinates.Add(c);
                }
            }
            if (coordinates.Count < 4 || !coordinates[0].Equals2D(coordinates[^1])) return null;
            return [.. coordinates];
        }

        private Polygon? _polygon;
        private bool _polygonBuilt;

        /// <summary>The ring as a polygon, or <see langword="null"/> when it can't be built.</summary>
        public Polygon? Polygon()
        {
            if (!_polygonBuilt)
            {
                _polygon = Coordinates() is { } c ? Factory.CreatePolygon(c) : null;
                _polygonBuilt = true;
            }
            return _polygon;
        }
    }

    public List<Ring> Rings(S57FeatureRecord feature)
    {
        var rings = new List<Ring>();
        List<DirectedEdge>? current = null;
        (int, int) start = default;
        bool? exterior = null;
        foreach (var edge in DirectedEdges(feature))
        {
            var isExterior = edge.Pointer.Usage != S57UsageIndicator.Interior;
            if (current is not null && exterior != isExterior)
            {
                rings.Add(new Ring(current));
                current = null;
            }
            if (current is null)
            {
                current = [];
                start = edge.Start;
                exterior = isExterior;
            }
            current.Add(edge);
            if (edge.Finish == start)
            {
                rings.Add(new Ring(current));
                current = null;
            }
        }
        if (current is not null) rings.Add(new Ring(current));
        return rings;
    }

    // ── Feature geometry ────────────────────────────────────────────────

    private readonly Dictionary<S57FeatureRecord, Geometry?> _geometries = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The feature's geometry: a point, the lines of its edges, or its area
    /// (first exterior ring with its interior rings). <see langword="null"/>
    /// when it can't be built.
    /// </summary>
    public Geometry? Geometry(S57FeatureRecord feature)
    {
        if (_geometries.TryGetValue(feature, out var cached)) return cached;
        var geometry = feature.Primitive switch
        {
            S57GeometricPrimitive.Point => PointGeometry(feature),
            S57GeometricPrimitive.Line => LineGeometry(feature),
            S57GeometricPrimitive.Area => AreaGeometry(feature),
            _ => null,
        };
        _geometries[feature] = geometry;
        return geometry;
    }

    private readonly Dictionary<S57FeatureRecord, Geometry?> _validGeometries = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// <see cref="Geometry(S57FeatureRecord)"/> when it is valid, else
    /// <see langword="null"/>. Overlay and relate operations use this: they are
    /// slow or fail on an invalid polygon, which the §3.1 checks report.
    /// </summary>
    public Geometry? ValidGeometry(S57FeatureRecord feature)
    {
        if (_validGeometries.TryGetValue(feature, out var cached)) return cached;
        var geometry = Geometry(feature);
        var valid = geometry is null || geometry is Point || geometry.IsValid ? geometry : null;
        _validGeometries[feature] = valid;
        return valid;
    }

    private Geometry? PointGeometry(S57FeatureRecord feature)
    {
        var points = feature.SpatialPointers
            .Select(p => Nodes.TryGetValue(Key(p.Name), out var c) ? Factory.CreatePoint(c) : null)
            .OfType<Point>()
            .ToArray();
        return points.Length switch { 0 => null, 1 => points[0], _ => Factory.CreateMultiPoint(points) };
    }

    private Geometry? LineGeometry(S57FeatureRecord feature)
    {
        var lines = DirectedEdges(feature).Select(e => Factory.CreateLineString(e.Edge.Coordinates)).ToArray();
        return lines.Length switch { 0 => null, 1 => lines[0], _ => Factory.CreateMultiLineString(lines) };
    }

    private Geometry? AreaGeometry(S57FeatureRecord feature)
    {
        var rings = Rings(feature);
        var shell = rings.FirstOrDefault(r => r.IsExterior)?.Coordinates();
        if (shell is null) return null;
        var holes = rings.Where(r => !r.IsExterior)
            .Select(r => r.Coordinates())
            .OfType<Coordinate[]>()
            .Select(c => Factory.CreateLinearRing(c))
            .ToArray();
        return Factory.CreatePolygon(Factory.CreateLinearRing(shell), holes);
    }

    private readonly Dictionary<string, object?> _memo = new(StringComparer.Ordinal);

    /// <summary>A value built once per cell and kept under <paramref name="key"/>.</summary>
    public T Memo<T>(string key, Func<T> build)
    {
        if (_memo.TryGetValue(key, out var cached)) return (T)cached!;
        var value = build();
        _memo[key] = value;
        return value;
    }

    /// <summary>The value of attribute <paramref name="acronym"/> on the feature, trimmed, or <see langword="null"/>.</summary>
    public static string? Attribute(S57FeatureRecord feature, string acronym)
    {
        if (S57ObjectCatalogue.Iho.GetAttribute(acronym) is not { } definition) return null;
        foreach (var attribute in feature.Attributes)
        {
            if (attribute.AttributeCode != definition.Code) continue;
            var value = attribute.Value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return null;
    }

    /// <summary>The numeric value of attribute <paramref name="acronym"/>, or <see langword="null"/>.</summary>
    public static double? Number(S57FeatureRecord feature, string acronym)
        => double.TryParse(Attribute(feature, acronym), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : null;

    // ── Crossings ───────────────────────────────────────────────────────

    /// <summary>
    /// The first point where a segment of one line crosses a segment of
    /// another (or of the same line, when the segments don't share an
    /// endpoint) inside both segments: a proper intersection, not a shared
    /// vertex or node. <paramref name="compare"/> says which pairs of lines
    /// to compare (by line index).
    /// </summary>
    public static Coordinate? ProperCrossing(IReadOnlyList<Coordinate[]> lines, Func<int, int, bool> compare)
        => Crossings(lines, compare, atVertices: false).Select(c => c.Point).FirstOrDefault();

    /// <summary>
    /// The places where two lines cross: inside a segment of each (a proper
    /// intersection) and, with <paramref name="atVertices"/>, at a shared
    /// vertex where one line passes from one side of the other to the other
    /// side. Lines that only touch, or that end at the meeting point, don't
    /// cross. Each pair of lines is reported once per crossing point.
    /// </summary>
    public static IEnumerable<(int A, int B, Coordinate Point)> Crossings(
        IReadOnlyList<Coordinate[]> lines, Func<int, int, bool> compare, bool atVertices)
    {
        var index = new STRtree<(int Line, int Segment)>();
        for (int l = 0; l < lines.Count; l++)
        {
            for (int s = 0; s + 1 < lines[l].Length; s++)
                index.Insert(new Envelope(lines[l][s], lines[l][s + 1]), (l, s));
        }

        var seen = new HashSet<(int, int, double, double)>();
        var intersector = new RobustLineIntersector();
        for (int l = 0; l < lines.Count; l++)
        {
            for (int s = 0; s + 1 < lines[l].Length; s++)
            {
                var a0 = lines[l][s];
                var a1 = lines[l][s + 1];
                foreach (var (ol, os) in index.Query(new Envelope(a0, a1)))
                {
                    if (ol < l || (ol == l && os <= s)) continue;
                    if (!compare(l, ol)) continue;
                    intersector.ComputeIntersection(a0, a1, lines[ol][os], lines[ol][os + 1]);
                    if (!intersector.HasIntersection || intersector.IntersectionNum != 1) continue;
                    var point = intersector.GetIntersection(0);
                    if (!intersector.IsProper)
                    {
                        if (!atVertices || ol == l) continue;
                        if (!CrossesAtVertex(lines[l], s, lines[ol], os, point)) continue;
                    }
                    if (seen.Add((l, ol, point.X, point.Y)))
                        yield return (l, ol, point);
                }
            }
        }
    }

    // Whether line A passes from one side of line B to the other at point p,
    // which lies on segment sa of A and segment sb of B: the directions to
    // B's neighbours of p split the directions to A's neighbours of p.
    private static bool CrossesAtVertex(Coordinate[] a, int sa, Coordinate[] b, int sb, Coordinate p)
    {
        if (Around(a, sa, p) is not var (a1, a2) || Around(b, sb, p) is not var (b1, b2)) return false;
        var ta1 = Angle(p, a1);
        var ta2 = Angle(p, a2);
        var tb1 = Angle(p, b1);
        var tb2 = Angle(p, b2);
        if (new[] { tb1, tb2 }.Any(t => t == ta1 || t == ta2)) return false;
        return Between(ta1, ta2, tb1) != Between(ta1, ta2, tb2);

        static double Angle(Coordinate from, Coordinate to) => Math.Atan2(to.Y - from.Y, to.X - from.X);

        // Whether t lies on the counter-clockwise sweep from start to end.
        static bool Between(double start, double end, double t)
        {
            var sweep = (end - start + 2 * Math.PI) % (2 * Math.PI);
            var offset = (t - start + 2 * Math.PI) % (2 * Math.PI);
            return offset < sweep;
        }
    }

    // The neighbours of p on a line, where p lies on segment s; null when p
    // is an end of the line.
    private static (Coordinate Before, Coordinate After)? Around(Coordinate[] line, int s, Coordinate p)
    {
        if (p.Equals2D(line[s]))
            return s == 0 ? null : (line[s - 1], line[s + 1]);
        if (p.Equals2D(line[s + 1]))
            return s + 2 >= line.Length ? null : (line[s], line[s + 2]);
        return (line[s], line[s + 1]);
    }

    /// <summary>
    /// A line feature's coordinates as one sequence when its edges chain, or
    /// one sequence per edge when they don't.
    /// </summary>
    public List<Coordinate[]> LineSequences(S57FeatureRecord feature)
    {
        var edges = DirectedEdges(feature);
        var chained = edges.Count > 0 && edges.Zip(edges.Skip(1)).All(p => p.First.Finish == p.Second.Start);
        if (!chained) return edges.Select(e => e.Coordinates.ToArray()).ToList();
        var coordinates = new List<Coordinate>();
        foreach (var e in edges)
        {
            foreach (var c in e.Coordinates)
            {
                if (coordinates.Count == 0 || !coordinates[^1].Equals2D(c)) coordinates.Add(c);
            }
        }
        return [[.. coordinates]];
    }

    /// <summary>Whether the edges, ignoring direction and order, form one connected chain.</summary>
    public static bool Connected(IReadOnlyList<DirectedEdge> edges)
    {
        if (edges.Count == 0) return true;
        var parent = new Dictionary<(int, int), (int, int)>();
        (int, int) Find((int, int) x)
        {
            while (parent.TryGetValue(x, out var p) && p != x) x = p;
            return x;
        }
        foreach (var e in edges)
        {
            parent.TryAdd(e.Edge.Begin, e.Edge.Begin);
            parent.TryAdd(e.Edge.End, e.Edge.End);
            parent[Find(e.Edge.Begin)] = Find(e.Edge.End);
        }
        return parent.Keys.Select(Find).Distinct().Count() == 1;
    }
}
