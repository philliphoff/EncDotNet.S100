using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// An <see cref="IPortrayalDataView"/> over the ISO 8211 records of an S-101
/// or S-401 dataset (S-100 Part 10a; S-101 PS Annex B), and of S-57 cells
/// translated to S-101.
/// </summary>
/// <remarks>
/// <para>
/// The view wraps the <see cref="S101Document"/> records and copies none of
/// them. It builds a few indexes once, when first needed: record identifier to
/// handle, attribute code to numeric code, the Feature Catalogue's complex
/// attribute nesting, and the features that use each spatial record.
/// </para>
/// <para>
/// <b>Handles and identifiers.</b> Features come first, in
/// <see cref="S101Document.Features"/> order, then information records.
/// <see cref="GetExternalId"/> is the feature record identifier (<c>RCID</c>)
/// in decimal, which is the identifier drawing instructions, pick and the
/// instruction cache use for S-101 features. Information record identifiers
/// can repeat feature record identifiers, so an information type's external
/// identifier is <c>"150:RCID"</c> (<c>RCNM</c> 150, S-100 Part 10a).
/// </para>
/// <para>
/// <b>Attributes.</b> ISO 8211 stores a feature's attributes as one flat
/// <c>ATTR</c> list in which index 1 starts a complex attribute instance.
/// A Part 13 attribute path (S-100 Part 13 §13-6.2) selects the run of
/// attributes after the n-th instance marker, up to the next marker of a
/// complex attribute that the Feature Catalogue doesn't nest inside it. Codes
/// compare case-insensitively, as the S-101 Lua host functions have always
/// matched them. The lookup allocates nothing but its result.
/// </para>
/// <para>
/// <b>Spatial records</b> are the dataset's point, multi-point, curve,
/// composite curve and surface records, identified by <c>RCNM</c> and
/// <c>RCID</c>, so features that share an edge share its record.
/// Coordinates are scaled to decimal degrees on access with the coordinate
/// multiplication factors of the <c>DSSI</c> field (S-100 Part 10a
/// §10a-6.1.2.2): <c>COMF</c> for X and Y (10<sup>7</sup> when missing) and
/// <c>SOMF</c> for Z (10 when missing).
/// </para>
/// <para>
/// The view reports the data as encoded. Portrayal adjustments, such as the
/// legacy feature-name mapping and water-level shifts, are applied above it.
/// </para>
/// </remarks>
public sealed class S101PortrayalDataView : IPortrayalDataView
{
    /// <summary>The record name (<c>RCNM</c>) of an information record (S-100 Part 10a).</summary>
    public const byte InformationRecordName = 150;

    private const byte OrientationReverse = 2;
    private const byte TopologyBegin = 1;
    private const byte TopologyEnd = 2;
    private const byte RingUsageExterior = 1;

    private static readonly HashSet<ushort> NoComplexCodes = [];

    private readonly S101Document _doc;
    private readonly FeatureCatalogue _fc;
    private readonly S101InformationRecord[] _information;
    private readonly double _cmfx;
    private readonly double _cmfy;
    private readonly double _cmfz;
    private readonly Func<S101SpatialAssociation, SpatialAssociation> _toSpatialAssociation;
    private readonly Func<S101CurveUsage, SpatialAssociation> _toCurveUsage;

    // Indexes built on first use. They are read as "field ?? EnsureInitialized(...)"
    // so a hit allocates no closure.
    private int[]? _handles;
    private Dictionary<uint, int>? _featureHandleByRecordId;
    private Dictionary<uint, int>? _informationHandleByRecordId;
    private Dictionary<string, ushort>? _attributeCodeByName;
    private HashSet<ushort>? _complexAttributeCodes;
    private Dictionary<ushort, HashSet<ushort>>? _nestedComplexCodes;
    private Dictionary<SpatialId, int[]>? _featuresBySpatial;
    private readonly PortrayalAssociation[]?[] _associations;
    private readonly ConcurrentDictionary<string, PathStep[]?> _paths = new(StringComparer.Ordinal);

    /// <summary>
    /// Creates a view over an S-101 dataset.
    /// </summary>
    /// <param name="dataset">The dataset.</param>
    /// <param name="featureCatalogue">
    /// The Feature Catalogue the dataset is portrayed with. Its complex
    /// attributes tell where one complex attribute instance ends in the flat
    /// <c>ATTR</c> list (S-100 Part 5).
    /// </param>
    public S101PortrayalDataView(S101Dataset dataset, FeatureCatalogue featureCatalogue)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(featureCatalogue);

        _doc = dataset.Document;
        _fc = featureCatalogue;
        _information = [.. _doc.InformationTypes.Values];
        _associations = new PortrayalAssociation[_doc.Features.Count + _information.Length][];

        // Defensive divide-by-zero guards only: valid datasets populate the DSSI
        // factors (S-100 Part 10a §10a-6.1.2.2), typically COMF = 10^7 and SOMF = 100.
        _cmfx = _doc.StructureInfo.CoordinateMultiplicationFactorX is > 0 and var x ? x : 10_000_000;
        _cmfy = _doc.StructureInfo.CoordinateMultiplicationFactorY is > 0 and var y ? y : 10_000_000;
        _cmfz = _doc.StructureInfo.CoordinateMultiplicationFactorZ is > 0 and var z ? z : 10;

        _toSpatialAssociation = static spa => new SpatialAssociation(
            new SpatialId((SpatialType)spa.RecordName, spa.RecordId),
            Orientation(spa.Orientation),
            spa.ScaleMinimum is { } min ? (int)Math.Min(min, int.MaxValue) : null,
            spa.ScaleMaximum is { } max ? (int)Math.Min(max, int.MaxValue) : null);
        _toCurveUsage = static usage => new SpatialAssociation(
            new SpatialId((SpatialType)usage.RecordName, usage.RecordId),
            Orientation(usage.Orientation));
    }

    /// <summary>The ISO 8211 document the view reads.</summary>
    public S101Document Document => _doc;

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => Handles().AsSpan(0, _doc.Features.Count);

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => Handles().AsSpan(_doc.Features.Count);

    /// <inheritdoc/>
    public bool IsFeature(int handle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(handle);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(handle, _associations.Length);
        return handle < _doc.Features.Count;
    }

    /// <summary>
    /// Finds the handle of the feature record with identifier
    /// <paramref name="recordId"/> (<c>RCID</c>).
    /// </summary>
    /// <param name="recordId">The feature record identifier.</param>
    /// <param name="handle">The handle, when found.</param>
    public bool TryGetFeatureHandle(uint recordId, out int handle) =>
        FeatureHandleByRecordId().TryGetValue(recordId, out handle);

    /// <summary>
    /// Finds the handle of the information record with identifier
    /// <paramref name="recordId"/> (<c>RCID</c>).
    /// </summary>
    /// <param name="recordId">The information record identifier.</param>
    /// <param name="handle">The handle, when found.</param>
    public bool TryGetInformationHandle(uint recordId, out int handle) =>
        InformationHandleByRecordId().TryGetValue(recordId, out handle);

    /// <summary>The record identifier (<c>RCID</c>) of a feature or information record.</summary>
    /// <param name="handle">A feature or information type handle.</param>
    public uint GetRecordId(int handle) =>
        IsFeature(handle) ? _doc.Features[handle].RecordId : _information[handle - _doc.Features.Count].RecordId;

    /// <inheritdoc/>
    public string GetCode(int handle)
    {
        if (IsFeature(handle))
        {
            var code = _doc.Features[handle].FeatureTypeCode;
            return _doc.FeatureTypeCatalogue.TryGetValue(code, out var name) ? name : code.ToString(CultureInfo.InvariantCulture);
        }

        var infoCode = _information[handle - _doc.Features.Count].InformationTypeCode;
        return _doc.InformationTypeCatalogue.TryGetValue(infoCode, out var infoName) ? infoName : infoCode.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public string GetExternalId(int handle) =>
        IsFeature(handle)
            ? _doc.Features[handle].RecordId.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{InformationRecordName}:{_information[handle - _doc.Features.Count].RecordId}");

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle)
    {
        ArgumentNullException.ThrowIfNull(externalId);
        if (uint.TryParse(externalId, NumberStyles.None, CultureInfo.InvariantCulture, out var rcid))
            return TryGetFeatureHandle(rcid, out handle);

        if (SpatialId.TryParse(externalId, out var id) && (byte)id.Type == InformationRecordName)
            return TryGetInformationHandle(id.Id, out handle);

        handle = -1;
        return false;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        ArgumentNullException.ThrowIfNull(attributeCode);
        var attributes = Attributes(handle);
        if (!TryResolveScope(attributes, attributePath, out var start, out var end)
            || !AttributeCodeByName().TryGetValue(attributeCode, out var code))
        {
            return [];
        }

        List<string>? values = null;
        for (var i = start; i < end; i++)
        {
            var attribute = attributes[i];
            if (attribute.NumericCode == code && attribute.Value.Length > 0)
                (values ??= []).Add(attribute.Value);
        }

        return (IReadOnlyList<string>?)values ?? [];
    }

    /// <summary>
    /// Adds the values <see cref="GetSimpleAttribute"/> returns to
    /// <paramref name="destination"/>, for a Lua host function that hands Lua
    /// a list of objects.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void AddSimpleAttribute(int handle, string? attributePath, string attributeCode, List<object> destination)
    {
        var attributes = Attributes(handle);
        if (!TryResolveScope(attributes, attributePath, out var start, out var end)
            || !AttributeCodeByName().TryGetValue(attributeCode, out var code))
        {
            return;
        }

        for (var i = start; i < end; i++)
        {
            var attribute = attributes[i];
            if (attribute.NumericCode == code && attribute.Value.Length > 0)
                destination.Add(attribute.Value);
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode)
    {
        ArgumentNullException.ThrowIfNull(attributeCode);
        var attributes = Attributes(handle);
        if (!TryResolveScope(attributes, attributePath, out var start, out var end)
            || !AttributeCodeByName().TryGetValue(attributeCode, out var code))
        {
            return 0;
        }

        var count = 0;
        for (var i = start; i < end; i++)
        {
            if (attributes[i].NumericCode == code && attributes[i].Index == 1)
                count++;
        }

        return count;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The tree is the one the <c>ATTR</c> field encodes: an attribute's
    /// parent is the instance its <c>PAIX</c> names (S-100 Part 10a, 1-based
    /// position in the field, 0 for the top level). An attribute is visited as
    /// complex when the Feature Catalogue says it is complex or when another
    /// attribute names it as parent. Codes are the names of the dataset's
    /// attribute type catalogue (<c>ATCS</c>), or the numeric code when it
    /// names none.
    /// </remarks>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        var attributes = Attributes(handle);
        if (attributes.Count > 0)
            VisitChildren(attributes, 0, ComplexAttributeCodes(), visitor);
    }

    private void VisitChildren(IReadOnlyList<S101Attribute> attributes, int parent, HashSet<ushort> complexCodes, IPortrayalAttributeVisitor visitor)
    {
        for (var i = 0; i < attributes.Count; i++)
        {
            var attribute = attributes[i];
            if (attribute.ParentIndex != parent)
                continue;

            var code = _doc.AttributeTypeCatalogue.TryGetValue(attribute.NumericCode, out var name)
                ? name
                : attribute.NumericCode.ToString(CultureInfo.InvariantCulture);
            if (complexCodes.Contains(attribute.NumericCode) || HasChildren(attributes, i + 1))
            {
                visitor.BeginComplexAttribute(code);
                VisitChildren(attributes, i + 1, complexCodes, visitor);
                visitor.EndComplexAttribute();
            }
            else if (!string.IsNullOrEmpty(attribute.Value))
            {
                visitor.SimpleAttribute(code, attribute.Value);
            }
        }
    }

    private static bool HasChildren(IReadOnlyList<S101Attribute> attributes, int position)
    {
        for (var i = position; i < attributes.Count; i++)
        {
            if (attributes[i].ParentIndex == position)
                return true;
        }

        return false;
    }

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle)
    {
        if (!IsFeature(handle))
            return [];
        return _associations[handle] ??= ResolveAssociations(_doc.Features[handle]);
    }

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle)
    {
        if (!IsFeature(featureHandle))
            return [];
        var associations = _doc.Features[featureHandle].SpatialAssociations;
        return associations.Count == 0 ? [] : new MappedReadOnlyList<S101SpatialAssociation, SpatialAssociation>(associations, _toSpatialAssociation);
    }

    /// <inheritdoc/>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle)
    {
        if (!IsFeature(featureHandle))
            return [];
        var masks = _doc.Features[featureHandle].Masks;
        return masks.Count == 0
            ? []
            : new MappedReadOnlyList<S101MaskedSpatialType, SpatialMask>(masks, static mask => new SpatialMask(
                new SpatialId((SpatialType)mask.RecordName, mask.RecordId),
                (SpatialMaskKind)mask.Indicator));
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public SpatialRecord? GetSpatial(SpatialId id)
    {
        switch (id.Type)
        {
            case SpatialType.Point when _doc.Points.TryGetValue(id.Id, out var point):
                return new SpatialPoint
                {
                    Id = id,
                    Position = new GeoPosition(point.Y / _cmfy, point.X / _cmfx),
                    Z = point.Z is { } z ? z / _cmfz : null,
                    InformationAssociations = InformationAssociations(point.InformationAssociations),
                };

            case SpatialType.MultiPoint when _doc.MultiPoints.TryGetValue(id.Id, out var multiPoint):
                return new SpatialMultiPoint
                {
                    Id = id,
                    Positions = new S101ScaledCoordinates.Positions3(multiPoint.Points, _cmfy, _cmfx),
                    Z = new S101ScaledCoordinates.Depths(multiPoint.Points, _cmfz),
                    InformationAssociations = InformationAssociations(multiPoint.InformationAssociations),
                };

            case SpatialType.Curve when _doc.CurveSegments.TryGetValue(id.Id, out var curve):
                SpatialId? start = null, end = null;
                foreach (var association in curve.PointAssociations)
                {
                    if (association.Topology == TopologyBegin)
                        start = new SpatialId((SpatialType)association.RecordName, association.RecordId);
                    else if (association.Topology == TopologyEnd)
                        end = new SpatialId((SpatialType)association.RecordName, association.RecordId);
                }

                return new SpatialCurve
                {
                    Id = id,
                    StartPoint = start,
                    EndPoint = end,
                    ControlPoints = curve.IntermediateCoordinates.Count == 0
                        ? []
                        : new S101ScaledCoordinates.Positions(curve.IntermediateCoordinates, _cmfy, _cmfx),
                    InformationAssociations = InformationAssociations(curve.InformationAssociations),
                };

            case SpatialType.CompositeCurve when _doc.CompositeCurves.TryGetValue(id.Id, out var composite):
                return new SpatialCompositeCurve
                {
                    Id = id,
                    Components = new MappedReadOnlyList<S101CurveUsage, SpatialAssociation>(composite.CurveComponents, _toCurveUsage),
                    InformationAssociations = InformationAssociations(composite.InformationAssociations),
                };

            case SpatialType.Surface when _doc.Surfaces.TryGetValue(id.Id, out var surface):
                SpatialAssociation? exterior = null;
                List<SpatialAssociation>? interior = null;
                foreach (var ring in surface.RingAssociations)
                {
                    var association = new SpatialAssociation(
                        new SpatialId((SpatialType)ring.RecordName, ring.RecordId),
                        Orientation(ring.Orientation));
                    if (ring.Usage == RingUsageExterior)
                        exterior = association;
                    else
                        (interior ??= []).Add(association);
                }

                return new SpatialSurface
                {
                    Id = id,
                    ExteriorRing = exterior,
                    InteriorRings = (IReadOnlyList<SpatialAssociation>?)interior ?? [],
                    InformationAssociations = InformationAssociations(surface.InformationAssociations),
                };

            default:
                return null;
        }
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) =>
        FeaturesBySpatial().TryGetValue(id, out var handles) ? handles : [];

    private static SpatialOrientation Orientation(byte orientation) =>
        orientation == OrientationReverse ? SpatialOrientation.Reverse : SpatialOrientation.Forward;

    private IReadOnlyList<S101Attribute> Attributes(int handle) =>
        IsFeature(handle) ? _doc.Features[handle].Attributes : _information[handle - _doc.Features.Count].Attributes;

    private int[] Handles() =>
        _handles ?? LazyInitializer.EnsureInitialized(ref _handles, () => [.. Enumerable.Range(0, _associations.Length)]);

    private Dictionary<uint, int> FeatureHandleByRecordId() =>
        _featureHandleByRecordId ?? LazyInitializer.EnsureInitialized(ref _featureHandleByRecordId, () =>
        {
            var map = new Dictionary<uint, int>(_doc.Features.Count);
            for (var i = 0; i < _doc.Features.Count; i++)
                map.TryAdd(_doc.Features[i].RecordId, i);
            return map;
        });

    private Dictionary<uint, int> InformationHandleByRecordId() =>
        _informationHandleByRecordId ?? LazyInitializer.EnsureInitialized(ref _informationHandleByRecordId, () =>
        {
            var map = new Dictionary<uint, int>(_information.Length);
            for (var i = 0; i < _information.Length; i++)
                map.TryAdd(_information[i].RecordId, _doc.Features.Count + i);
            return map;
        });

    private PortrayalAssociation[] ResolveAssociations(S101FeatureRecord feature)
    {
        if (feature.FeatureAssociations.Count == 0 && feature.InformationAssociations.Count == 0)
            return [];

        var result = new List<PortrayalAssociation>();
        foreach (var association in feature.FeatureAssociations)
        {
            if (TryGetFeatureHandle(association.RecordId, out var target))
            {
                result.Add(new PortrayalAssociation(
                    PortrayalAssociationKind.Feature,
                    _doc.FeatureAssociationCatalogue.GetValueOrDefault(association.NumericCode),
                    _doc.RoleCatalogue.GetValueOrDefault(association.RoleCode),
                    target));
            }
        }

        result.AddRange(InformationAssociations(feature.InformationAssociations));
        return [.. result];
    }

    private IReadOnlyList<PortrayalAssociation> InformationAssociations(IReadOnlyList<S101InformationAssociation> associations)
    {
        if (associations.Count == 0)
            return [];

        List<PortrayalAssociation>? result = null;
        foreach (var association in associations)
        {
            if (TryGetInformationHandle(association.RecordId, out var target))
            {
                (result ??= []).Add(new PortrayalAssociation(
                    PortrayalAssociationKind.Information,
                    _doc.InformationAssociationCatalogue.GetValueOrDefault(association.NumericCode),
                    _doc.RoleCatalogue.GetValueOrDefault(association.RoleCode),
                    target));
            }
        }

        return (IReadOnlyList<PortrayalAssociation>?)result ?? [];
    }

    // ── Attribute paths (S-100 Part 13 §13-6.2) ─────────────────────────

    // The attribute lookups are hot during a cell's first (cold) portrayal, so
    // they are compiled optimized at once rather than tiering up from tier 0,
    // and each distinct path is parsed once.

    // Narrows [start, end) of the flat ATTR list to the run an attribute path
    // addresses. A path step "code:n" selects the attributes after the n-th
    // instance marker (index 1) of "code", up to the next marker of the same
    // code or of a complex attribute the FC doesn't nest inside "code".
    // Returns false when the path is malformed, names an unknown code, or
    // addresses no instance.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool TryResolveScope(IReadOnlyList<S101Attribute> attributes, string? attributePath, out int start, out int end)
    {
        start = 0;
        end = attributes.Count;
        if (string.IsNullOrEmpty(attributePath))
            return true;

        if (!_paths.TryGetValue(attributePath, out var steps))
            steps = _paths.GetOrAdd(attributePath, ParsePath(attributePath));
        if (steps is null)
            return false;

        var complexCodes = ComplexAttributeCodes();
        foreach (var step in steps)
        {
            int found = 0, runStart = -1, runEnd = end;
            for (var i = start; i < end; i++)
            {
                var attribute = attributes[i];
                if (attribute.NumericCode == step.Code && attribute.Index == 1)
                {
                    found++;
                    if (found == step.Instance)
                    {
                        runStart = i + 1;
                        continue;
                    }

                    if (runStart >= 0)
                    {
                        runEnd = i;
                        break;
                    }
                }
                else if (runStart >= 0
                    && attribute.Index == 1
                    && complexCodes.Contains(attribute.NumericCode)
                    && !step.Nested.Contains(attribute.NumericCode))
                {
                    // A sibling complex attribute starts: the instance ends here.
                    runEnd = i;
                    break;
                }
            }

            if (runStart < 0)
                return false;

            start = runStart;
            end = runEnd;
        }

        return true;
    }

    // Parses a Part 13 attribute path into its steps once; null when a step is
    // malformed (no colon, empty code or index, non-numeric index, or an empty
    // step such as a trailing ';') or names a code the dataset doesn't use.
    private PathStep[]? ParsePath(string attributePath)
    {
        var segments = attributePath.Split(';');
        var steps = new PathStep[segments.Length];
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var colon = segment.IndexOf(':');
            if (colon <= 0
                || colon >= segment.Length - 1
                || !int.TryParse(segment.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var instance)
                || !AttributeCodeByName().TryGetValue(segment[..colon], out var code))
            {
                return null;
            }

            steps[i] = new PathStep(code, instance, NestedComplexCodes(code));
        }

        return steps;
    }

    // One "code:index" step of an attribute path, with the complex attributes
    // the FC nests inside "code".
    private readonly record struct PathStep(ushort Code, int Instance, HashSet<ushort> Nested);

    // Attribute name → numeric code; the first catalogue entry wins.
    private Dictionary<string, ushort> AttributeCodeByName() =>
        _attributeCodeByName ?? LazyInitializer.EnsureInitialized(ref _attributeCodeByName, () =>
        {
            var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name) in _doc.AttributeTypeCatalogue)
                map.TryAdd(name, code);
            return map;
        });

    // Numeric codes the dataset uses for attributes the FC defines as complex.
    private HashSet<ushort> ComplexAttributeCodes() =>
        _complexAttributeCodes ?? LazyInitializer.EnsureInitialized(ref _complexAttributeCodes, () =>
        {
            var complex = new HashSet<string>(_fc.ComplexAttributes.Select(a => a.Code), StringComparer.OrdinalIgnoreCase);
            var set = new HashSet<ushort>();
            foreach (var (code, name) in _doc.AttributeTypeCatalogue)
            {
                if (complex.Contains(name))
                    set.Add(code);
            }

            return set;
        });

    // The complex attributes the FC nests, at any depth, inside a complex attribute.
    private HashSet<ushort> NestedComplexCodes(ushort parent) =>
        (_nestedComplexCodes ?? LazyInitializer.EnsureInitialized(ref _nestedComplexCodes, BuildNestedComplexCodes))
            .TryGetValue(parent, out var set) ? set : NoComplexCodes;

    private Dictionary<ushort, HashSet<ushort>> BuildNestedComplexCodes()
    {
        var complexByCode = new Dictionary<string, ComplexAttribute>(StringComparer.OrdinalIgnoreCase);
        foreach (var attribute in _fc.ComplexAttributes)
            complexByCode.TryAdd(attribute.Code, attribute);
        var complexCodes = ComplexAttributeCodes();
        var codeByName = AttributeCodeByName();

        var direct = new Dictionary<ushort, HashSet<ushort>>();
        foreach (var (code, name) in _doc.AttributeTypeCatalogue)
        {
            if (!complexByCode.TryGetValue(name, out var complex))
                continue;

            var children = new HashSet<ushort>();
            foreach (var binding in complex.SubAttributeBindings)
            {
                if (codeByName.TryGetValue(binding.AttributeRef, out var child) && complexCodes.Contains(child))
                    children.Add(child);
            }

            if (children.Count > 0)
                direct[code] = children;
        }

        // Transitive closure, guarding against cycles in a malformed FC.
        var map = new Dictionary<ushort, HashSet<ushort>>();
        foreach (var parent in direct.Keys)
        {
            var closure = new HashSet<ushort>();
            var stack = new Stack<ushort>(direct[parent]);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!closure.Add(current))
                    continue;
                if (direct.TryGetValue(current, out var grandchildren))
                {
                    foreach (var grandchild in grandchildren)
                        stack.Push(grandchild);
                }
            }

            map[parent] = closure;
        }

        return map;
    }

    // ── Features using a spatial record ─────────────────────────────────

    // Each spatial record → the features that use it directly or through a
    // composite curve or surface ring, each once, in dataset order.
    private Dictionary<SpatialId, int[]> FeaturesBySpatial() =>
        _featuresBySpatial ?? LazyInitializer.EnsureInitialized(ref _featuresBySpatial, () =>
        {
            var index = new Dictionary<SpatialId, List<int>>();
            var used = new HashSet<SpatialId>();
            for (var handle = 0; handle < _doc.Features.Count; handle++)
            {
                used.Clear();
                foreach (var association in _doc.Features[handle].SpatialAssociations)
                    AddUse(new SpatialId((SpatialType)association.RecordName, association.RecordId), used);

                foreach (var id in used)
                {
                    if (!index.TryGetValue(id, out var handles))
                        index[id] = handles = [];
                    handles.Add(handle);
                }
            }

            return index.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
        });

    private void AddUse(SpatialId id, HashSet<SpatialId> used)
    {
        if (!used.Add(id))
            return;

        if (id.Type == SpatialType.CompositeCurve && _doc.CompositeCurves.TryGetValue(id.Id, out var composite))
        {
            foreach (var component in composite.CurveComponents)
                AddUse(new SpatialId((SpatialType)component.RecordName, component.RecordId), used);
        }
        else if (id.Type == SpatialType.Surface && _doc.Surfaces.TryGetValue(id.Id, out var surface))
        {
            foreach (var ring in surface.RingAssociations)
                AddUse(new SpatialId((SpatialType)ring.RecordName, ring.RecordId), used);
        }
    }
}
