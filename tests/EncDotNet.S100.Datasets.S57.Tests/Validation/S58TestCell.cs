using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Builds small synthetic S-57 cells for the S-58 rule tests. <see cref="Conformant"/>
/// is a cell that passes every implemented check; a test breaks it in one
/// place by replacing or removing records, then builds the document.
/// </summary>
/// <remarks>
/// The conformant cell is a 100 × 100 unit square of land (LNDARE, Group 1)
/// on four edges between four connected nodes, run clockwise, covered by
/// M_COVR (CATCOV 1), M_NSYS (MARSYS 1) and M_QUAL (CATZOC 2), all Group 2. A
/// COALNE runs along its west edge, a LNDMRK (a tower, conspicuous) stands on
/// an isolated node inside it and a SOUNDG references a sounding node.
/// </remarks>
internal sealed class S58TestCell
{
    public const int Rcnm110 = 110;
    public const int Rcnm120 = 120;
    public const int Rcnm130 = 130;

    // Attribute codes (S-57 Appendix A, Chapter 2).
    public const ushort Catcov = 18;
    public const ushort Catmor = 40;
    public const ushort Drval1 = 87;
    public const ushort Drval2 = 88;
    public const ushort Valdco = 174;

    public List<S57VectorRecord> Vectors { get; } = [];

    public List<S57FeatureRecord> Features { get; } = [];

    /// <summary>DSID DSNM.</summary>
    public string DataSetName { get; set; } = "AA5TEST1.000";

    /// <summary>DSID EXPP: 1 (new) or 2 (revision).</summary>
    public int ExchangePurpose { get; set; } = 1;

    /// <summary>DSID EDTN.</summary>
    public string EditionNumber { get; set; } = "1";

    /// <summary>DSID UADT.</summary>
    public string UpdateApplicationDate { get; set; } = "20261201";

    /// <summary>DSSI DSTR (2, chain-node).</summary>
    public int DataStructure { get; set; } = 2;

    /// <summary>DSSI AALL, the ATTF lexical level (0, ASCII).</summary>
    public int AttfLexicalLevel { get; set; }

    /// <summary>DSSI NALL, the NATF lexical level (0, ASCII).</summary>
    public int NatfLexicalLevel { get; set; }

    /// <summary>DSID COMT.</summary>
    public string Comment { get; set; } = string.Empty;

    private uint _nextFidn = 1;

    /// <summary>A cell that passes every implemented check.</summary>
    public static S58TestCell Conformant()
    {
        var cell = new S58TestCell();
        // Soundings, then isolated nodes, then connected nodes (S-58 555b).
        cell.Vectors.AddRange(
        [
            Sounding(22, 60, 60, 50),
            Node(21, 50, 50, connected: false),
            Node(1, 0, 0),
            Node(2, 0, 100),
            Node(3, 100, 100),
            Node(4, 100, 0),
            Edge(11, 1, 2),
            Edge(12, 2, 3),
            Edge(13, 3, 4),
            Edge(14, 4, 1),
        ]);
        var square = new[] { Ptr(11, usage: 1), Ptr(12, usage: 1), Ptr(13, usage: 1), Ptr(14, usage: 1) };
        // The square is the data limit, so the other areas truncate there (S-58 19).
        var truncated = new[] { Ptr(11, usage: 3), Ptr(12, usage: 3), Ptr(13, usage: 3), Ptr(14, usage: 3) };
        cell.Area(S57ObjectCode.M_COVR, 2, square, (Catcov, "1"));
        cell.Area(S57ObjectCode.M_NSYS, 2, truncated, Attr("MARSYS", "1"));
        cell.Area(S57ObjectCode.M_QUAL, 2, truncated, Attr("CATZOC", "6"));
        cell.Area(S57ObjectCode.LNDARE, 1, truncated);
        cell.Add(S57ObjectCode.COALNE, S57GeometricPrimitive.Line, 2, [Ptr(11)]);
        cell.Add(S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2, [Ptr(21, Rcnm110, orientation: 255)], [Attr("CATLMK", "17"), Attr("CONVIS", "1")]);
        cell.Add(S57ObjectCode.SOUNDG, S57GeometricPrimitive.Point, 2, [Ptr(22, Rcnm110, orientation: 255)]);
        return cell;
    }

    /// <summary>An attribute by its acronym, for the builder's attribute lists.</summary>
    public static (ushort Attl, string Value) Attr(string acronym, string value)
        => ((ushort)S57ObjectCatalogue.Iho.GetAttribute(acronym)!.Code, value);

    public S57Document Build() => new()
    {
        DataSetIdentification = new S57DataSetIdentification
        {
            RecordName = new S57RecordName { RecordNameCode = 10, RecordId = 1 },
            DataSetName = DataSetName,
            ExchangePurpose = ExchangePurpose,
            EditionNumber = EditionNumber,
            UpdateNumber = "0",
            IssueDate = "20261201",
            S57EditionNumber = "03.1",
            UpdateApplicationDate = UpdateApplicationDate,
            ApplicationProfile = 1,
            DataStructure = DataStructure,
            AttfLexicalLevel = AttfLexicalLevel,
            NatfLexicalLevel = NatfLexicalLevel,
            Comment = Comment,
        },
        DataSetParameters = new S57DataSetParameters
        {
            RecordName = new S57RecordName { RecordNameCode = 20, RecordId = 1 },
            HorizontalDatum = 2,
            VerticalDatum = 3,
            SoundingDatum = 23,
            CompilationScale = 50_000,
            DepthUnits = 1,
            HeightUnits = 1,
            PositionalUnits = 1,
            CoordinateUnits = 1,
            CoordinateMultiplicationFactor = 10_000_000,
            SoundingMultiplicationFactor = 10,
        },
        VectorRecords = [.. Vectors],
        FeatureRecords = [.. Features],
    };

    // ── Vector records ──────────────────────────────────────────────────

    public static S57VectorRecord Node(int id, int x, int y, bool connected = true) => new()
    {
        RecordName = new S57RecordName { RecordNameCode = connected ? Rcnm120 : Rcnm110, RecordId = id },
        VectorPointers = [],
        Coordinates2D = [new S57Coordinate2D { X = x, Y = y }],
        Soundings = [],
        Attributes = [],
    };

    public static S57VectorRecord Sounding(int id, int x, int y, int depth) => new()
    {
        RecordName = new S57RecordName { RecordNameCode = Rcnm110, RecordId = id },
        VectorPointers = [],
        Coordinates2D = [],
        Soundings = [new S57Sounding { X = x, Y = y, Depth = depth }],
        Attributes = [],
    };

    /// <summary>An edge from <paramref name="begin"/> to <paramref name="end"/> with optional interior vertices.</summary>
    public static S57VectorRecord Edge(int id, int begin, int end, params (int X, int Y)[] vertices)
        => EdgeWith(id, [Vp(begin, S57TopologyIndicator.Beginning), Vp(end, S57TopologyIndicator.End)], vertices);

    public static S57VectorRecord EdgeWith(int id, IReadOnlyList<S57VectorPointer> pointers, params (int X, int Y)[] vertices) => new()
    {
        RecordName = new S57RecordName { RecordNameCode = Rcnm130, RecordId = id },
        VectorPointers = [.. pointers],
        Coordinates2D = [.. vertices.Select(v => new S57Coordinate2D { X = v.X, Y = v.Y })],
        Soundings = [],
        Attributes = [],
    };

    public static S57VectorPointer Vp(int node, S57TopologyIndicator topology, int rcnm = Rcnm120) => new()
    {
        Name = new S57RecordName { RecordNameCode = rcnm, RecordId = node },
        Orientation = S57Orientation.NotApplicable,
        Usage = S57UsageIndicator.NotApplicable,
        Topology = topology,
        Mask = S57MaskingIndicator.NotApplicable,
    };

    // ── Features ────────────────────────────────────────────────────────

    public static S57SpatialPointer Ptr(int rcid, int rcnm = Rcnm130, int orientation = 1, int usage = 255, int mask = 255) => new()
    {
        Name = new S57RecordName { RecordNameCode = rcnm, RecordId = rcid },
        Orientation = (S57Orientation)orientation,
        Usage = (S57UsageIndicator)usage,
        Mask = (S57MaskingIndicator)mask,
    };

    public S57FeatureRecord Area(S57ObjectCode code, int group, IEnumerable<S57SpatialPointer> pointers, params (ushort Attl, string Value)[] attributes)
        => Add(code, S57GeometricPrimitive.Area, group, pointers, attributes);

    public S57FeatureRecord Add(
        S57ObjectCode code,
        S57GeometricPrimitive primitive,
        int group,
        IEnumerable<S57SpatialPointer> pointers,
        IEnumerable<(ushort Attl, string Value)>? attributes = null,
        IEnumerable<S57FeaturePointer>? featurePointers = null,
        IEnumerable<(ushort Attl, string Value)>? nationalAttributes = null)
    {
        var feature = Feature(Features.Count + 1, _nextFidn++, code, primitive, group, pointers, attributes, featurePointers, nationalAttributes: nationalAttributes);
        Features.Add(feature);
        return feature;
    }

    public static S57FeatureRecord Feature(
        int rcid,
        uint fidn,
        S57ObjectCode code,
        S57GeometricPrimitive primitive,
        int group,
        IEnumerable<S57SpatialPointer> pointers,
        IEnumerable<(ushort Attl, string Value)>? attributes = null,
        IEnumerable<S57FeaturePointer>? featurePointers = null,
        int agency = 550,
        int fids = 1,
        IEnumerable<(ushort Attl, string Value)>? nationalAttributes = null) => new()
        {
            RecordName = new S57RecordName
            {
                RecordNameCode = 100,
                RecordId = rcid,
                AgencyCode = agency,
                FeatureId = unchecked((int)fidn),
                FeatureSubdivision = fids,
            },
            Primitive = primitive,
            Group = (byte)group,
            ObjectCode = code,
            RecordVersion = 1,
            Attributes = [.. (attributes ?? []).Select(a => new S57AttributeValue { AttributeCode = a.Attl, Value = a.Value })],
            NationalAttributes = [.. (nationalAttributes ?? []).Select(a => new S57AttributeValue { AttributeCode = a.Attl, Value = a.Value })],
            SpatialPointers = [.. pointers],
            FeaturePointers = [.. featurePointers ?? []],
        };

    /// <summary>The feature with object class <paramref name="code"/>.</summary>
    public S57FeatureRecord Of(S57ObjectCode code) => Features.Single(f => f.ObjectCode == code);

    /// <summary>Replaces the feature with object class <paramref name="code"/>, keeping its record name.</summary>
    public void Replace(
        S57ObjectCode code,
        IEnumerable<S57SpatialPointer>? pointers = null,
        S57GeometricPrimitive? primitive = null,
        IEnumerable<(ushort Attl, string Value)>? attributes = null,
        int? group = null)
    {
        var index = Features.FindIndex(f => f.ObjectCode == code);
        var old = Features[index];
        Features[index] = Feature(
            old.RecordName.RecordId,
            unchecked((uint)old.RecordName.FeatureId),
            code,
            primitive ?? old.Primitive,
            group ?? old.Group,
            pointers ?? old.SpatialPointers,
            attributes ?? old.Attributes.Select(a => ((ushort)a.AttributeCode, a.Value ?? string.Empty)),
            old.FeaturePointers);
    }

    /// <summary>Replaces the vector record with the same record name as <paramref name="vector"/>, or adds it.</summary>
    public void Set(S57VectorRecord vector)
    {
        var index = Vectors.FindIndex(v => v.RecordName.RecordNameCode == vector.RecordName.RecordNameCode && v.RecordName.RecordId == vector.RecordName.RecordId);
        if (index < 0) Vectors.Add(vector);
        else Vectors[index] = vector;
    }

    public void RemoveVector(int rcnm, int rcid)
        => Vectors.RemoveAll(v => v.RecordName.RecordNameCode == rcnm && v.RecordName.RecordId == rcid);
}
