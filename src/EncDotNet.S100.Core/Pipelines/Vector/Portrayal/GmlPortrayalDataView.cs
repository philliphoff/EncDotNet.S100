using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// An <see cref="IPortrayalDataView"/> over the features and information types
/// a GML reader parsed (S-100 Part 10b), through the shared GML model:
/// <see cref="IS100Feature.Attributes"/>, <see cref="IS100Feature.References"/>
/// and <see cref="IS100Feature.SpatialAttributes"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Handles and identifiers.</b> Features come first, in the order given,
/// then information types. <see cref="GetExternalId"/> is the <c>gml:id</c>.
/// When two objects share a <c>gml:id</c>, <see cref="TryGetHandle"/> and
/// association targets resolve to the first.
/// </para>
/// <para>
/// <b>Attributes</b> are read from the ordered attribute tree with
/// <see cref="S100AttributeSet.ResolvePath"/> (S-100 Part 13 §13-6.2), so
/// repeated values and nested complex attributes are kept. Codes compare
/// ordinally.
/// </para>
/// <para>
/// <b>Associations.</b> GML encodes an association as a property element named
/// after the role (Part 10b §10b-11.4.1). The association code is the
/// reference's <c>xlink:title</c> when given (Part 10b Table 10b-3), otherwise
/// the code the <see cref="IAssociationBindingResolver"/> (normally the feature
/// catalogue) binds to the role. Each object's associations are resolved once,
/// the first time they are asked for.
/// </para>
/// <para>
/// <b>Spatial objects.</b> Records are keyed by geometry instance, not by
/// feature. A geometry property whose spatial object has a <c>gml:id</c> is
/// one instance however many features use it: <see cref="GmlGeometryStore"/>
/// resolves a property given by reference (Part 10b §10b-10.1.4) to a copy of
/// the referenced geometry with the same <c>gml:id</c>, so both features get
/// the same <see cref="SpatialId"/> and <see cref="GetFeaturesUsingSpatial"/>
/// returns both. A geometry without a <c>gml:id</c> is an instance of its own.
/// Identifiers are assigned when the view is built; records are built from
/// the reader's parsed coordinates when first asked for and kept.
/// </para>
/// <para>
/// GML has no separate records for a curve's end points or a surface's rings.
/// The view gives each curve a start and an end point, and each surface ring a
/// curve (with its own end points), so every view has the record shape of
/// S-100 Part 13 §13-8.2.1. A ring is used by the features that use its
/// surface; a curve's end points are used by no feature, as in ISO 8211 data.
/// </para>
/// <para>
/// The coordinates come from the feature's parsed geometry: the k-th point,
/// curve or surface property of a feature is read from the k-th entry of
/// <see cref="IS100Feature.Points"/>, <see cref="IS100Feature.Curves"/> or
/// <see cref="IS100Feature.Surfaces"/>. A multi-point uses all of
/// <see cref="IS100Feature.Points"/>. A feature whose reader keeps no spatial
/// attributes gets one instance per parsed geometry.
/// </para>
/// <para>
/// Masks (Part 10b §10b-10.1.7) are reported when the <c>maskReference</c>
/// names a geometry instance of the dataset; a mask on a part of a geometry
/// (a member curve of a ring) has no record and is left out.
/// </para>
/// </remarks>
public sealed class GmlPortrayalDataView : IPortrayalDataView
{
    private readonly IReadOnlyList<IS100Feature> _features;
    private readonly IReadOnlyList<IS100InformationType> _informationTypes;
    private readonly IAssociationBindingResolver? _associationBindings;
    private readonly int[] _handles;
    private readonly Dictionary<string, int> _handleById;
    private readonly PortrayalAssociation[]?[] _associations;

    private readonly SpatialEntry[] _spatials;
    private readonly Dictionary<string, int> _spatialByGeometryId;
    private readonly SpatialAssociation[][] _spatialAssociations;
    private readonly int[]?[] _featuresBySpatial;
    private readonly SpatialRecord?[] _records;
    private readonly SpatialMask[]?[] _masks;

    /// <summary>
    /// Creates a view over parsed GML features and information types.
    /// </summary>
    /// <param name="features">The dataset's features, in dataset order.</param>
    /// <param name="informationTypes">The dataset's information types, in dataset order.</param>
    /// <param name="associationBindings">
    /// Resolves the association code of a role (normally the product's
    /// <c>FeatureCatalogue</c>), or <c>null</c> to report only the codes given
    /// by <c>xlink:title</c>.
    /// </param>
    public GmlPortrayalDataView(
        IReadOnlyList<IS100Feature> features,
        IReadOnlyList<IS100InformationType> informationTypes,
        IAssociationBindingResolver? associationBindings = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(informationTypes);

        _features = features;
        _informationTypes = informationTypes;
        _associationBindings = associationBindings;

        var count = features.Count + informationTypes.Count;
        _handles = new int[count];
        _handleById = new Dictionary<string, int>(count, StringComparer.Ordinal);
        for (var handle = 0; handle < count; handle++)
        {
            _handles[handle] = handle;
            var id = handle < features.Count ? features[handle].Id : informationTypes[handle - features.Count].Id;
            if (!string.IsNullOrEmpty(id))
                _handleById.TryAdd(id, handle);
        }

        _associations = new PortrayalAssociation[count][];

        var builder = new SpatialTableBuilder(features);
        _spatialAssociations = builder.Build(out _spatials, out _spatialByGeometryId, out _featuresBySpatial);
        _records = new SpatialRecord[_spatials.Length];
        _masks = new SpatialMask[features.Count][];
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _handles.AsSpan(0, _features.Count);

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => _handles.AsSpan(_features.Count);

    /// <inheritdoc/>
    public bool IsFeature(int handle)
    {
        CheckHandle(handle);
        return handle < _features.Count;
    }

    /// <inheritdoc/>
    public string GetCode(int handle) =>
        IsFeature(handle) ? _features[handle].FeatureType : _informationTypes[handle - _features.Count].TypeCode;

    /// <inheritdoc/>
    public string GetExternalId(int handle) =>
        IsFeature(handle) ? _features[handle].Id : _informationTypes[handle - _features.Count].Id;

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle)
    {
        ArgumentNullException.ThrowIfNull(externalId);
        return _handleById.TryGetValue(externalId, out handle);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        ArgumentNullException.ThrowIfNull(attributeCode);
        return GetAttributes(handle).ResolvePath(attributePath)?.GetValues(attributeCode) ?? [];
    }

    /// <inheritdoc/>
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode)
    {
        ArgumentNullException.ThrowIfNull(attributeCode);
        return GetAttributes(handle).ResolvePath(attributePath)?.GetComplex(attributeCode).Count ?? 0;
    }

    /// <inheritdoc/>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor) =>
        GetAttributes(handle).Accept(visitor);

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle)
    {
        CheckHandle(handle);
        return _associations[handle] ??= ResolveAssociations(handle);
    }

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) =>
        IsFeature(featureHandle) ? _spatialAssociations[featureHandle] : [];

    /// <inheritdoc/>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) =>
        IsFeature(featureHandle) ? _masks[featureHandle] ??= ResolveMasks(featureHandle) : [];

    /// <inheritdoc/>
    public SpatialRecord? GetSpatial(SpatialId id)
    {
        if (!TryGetEntry(id, out var index))
            return null;

        var record = Volatile.Read(ref _records[index]);
        if (record is null)
        {
            record = BuildRecord(index);
            if (record is not null)
                Volatile.Write(ref _records[index], record);
        }

        return record;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id)
    {
        if (!TryGetEntry(id, out var index))
            return [];

        var entry = _spatials[index];
        var owner = entry.Kind switch
        {
            SpatialEntryKind.Instance => index,
            SpatialEntryKind.Ring => entry.Parent,
            _ => -1,
        };
        return owner >= 0 ? _featuresBySpatial[owner] : [];
    }

    private void CheckHandle(int handle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(handle);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(handle, _handles.Length);
    }

    private S100AttributeSet GetAttributes(int handle) =>
        IsFeature(handle) ? _features[handle].Attributes : _informationTypes[handle - _features.Count].Attributes;

    private PortrayalAssociation[] ResolveAssociations(int handle)
    {
        var references = handle < _features.Count
            ? _features[handle].References
            : _informationTypes[handle - _features.Count].References;
        return ResolveReferences(GetCode(handle), references);
    }

    private PortrayalAssociation[] ResolveReferences(string? ownerCode, IReadOnlyList<GmlReference> references)
    {
        if (references.Count == 0)
            return [];

        var result = new List<PortrayalAssociation>(references.Count);
        foreach (var reference in references)
        {
            if (!_handleById.TryGetValue(reference.TargetId, out var target))
                continue;

            var association = string.IsNullOrEmpty(reference.Title)
                ? _associationBindings?.ResolveAssociationCode(ownerCode, reference.Role, GetCode(target))
                : reference.Title;
            var kind = target < _features.Count ? PortrayalAssociationKind.Feature : PortrayalAssociationKind.Information;
            result.Add(new PortrayalAssociation(kind, association, reference.Role, target));
        }

        return [.. result];
    }

    private SpatialMask[] ResolveMasks(int featureHandle)
    {
        List<SpatialMask>? masks = null;
        foreach (var attribute in _features[featureHandle].SpatialAttributes)
        {
            foreach (var mask in attribute.Masks)
            {
                if (!_spatialByGeometryId.TryGetValue(mask.TargetId, out var index))
                    continue;
                var kind = mask.MaskType switch
                {
                    "truncated" => SpatialMaskKind.TruncatedByDatasetLimit,
                    "suppressed" => SpatialMaskKind.SuppressPortrayal,
                    _ => SpatialMaskKind.None,
                };
                (masks ??= []).Add(new SpatialMask(new SpatialId(_spatials[index].Type, (uint)index), kind));
            }
        }

        return masks is null ? [] : [.. masks];
    }

    private bool TryGetEntry(SpatialId id, out int index)
    {
        index = (int)Math.Min(id.Id, int.MaxValue);
        return id.Id < (uint)_spatials.Length && _spatials[index].Type == id.Type;
    }

    private SpatialRecord? BuildRecord(int index)
    {
        var entry = _spatials[index];
        var id = new SpatialId(entry.Type, (uint)index);
        switch (entry.Kind)
        {
            case SpatialEntryKind.Instance when entry.Type == SpatialType.Point:
                var points = _features[entry.Feature].Points;
                return entry.Ordinal < points.Count
                    ? new SpatialPoint { Id = id, Position = points[entry.Ordinal], InformationAssociations = InformationAssociations(entry) }
                    : null;

            case SpatialEntryKind.Instance when entry.Type == SpatialType.MultiPoint:
                var positions = _features[entry.Feature].Points;
                return positions.Count > 0
                    ? new SpatialMultiPoint { Id = id, Positions = positions, InformationAssociations = InformationAssociations(entry) }
                    : null;

            case SpatialEntryKind.Instance when entry.Type == SpatialType.Surface:
                if (entry.Part == 0)
                    return null;
                var interior = new SpatialAssociation[entry.Part - 1];
                for (var ring = 1; ring < entry.Part; ring++)
                    interior[ring - 1] = new SpatialAssociation(new SpatialId(SpatialType.Curve, (uint)RingIndex(index, ring)), SpatialOrientation.Forward);
                return new SpatialSurface
                {
                    Id = id,
                    ExteriorRing = new SpatialAssociation(new SpatialId(SpatialType.Curve, (uint)RingIndex(index, 0)), SpatialOrientation.Forward),
                    InteriorRings = interior,
                    InformationAssociations = InformationAssociations(entry),
                };

            case SpatialEntryKind.Instance or SpatialEntryKind.Ring:
                if (CurvePositions(entry) is not { Count: > 0 } curve)
                    return null;
                return new SpatialCurve
                {
                    Id = id,
                    StartPoint = new SpatialId(SpatialType.Point, (uint)index + 1),
                    EndPoint = new SpatialId(SpatialType.Point, (uint)index + 2),
                    ControlPoints = curve.Count > 2 ? new ReadOnlyListSlice<GeoPosition>(curve, 1, curve.Count - 2) : [],
                    InformationAssociations = InformationAssociations(entry),
                };

            case SpatialEntryKind.StartPoint or SpatialEntryKind.EndPoint:
                if (CurvePositions(_spatials[entry.Parent]) is not { Count: > 0 } ends)
                    return null;
                return new SpatialPoint
                {
                    Id = id,
                    Position = entry.Kind == SpatialEntryKind.StartPoint ? ends[0] : ends[^1],
                };

            default:
                return null;
        }
    }

    // The ring entries of a surface follow it, each followed by its two end points.
    private static int RingIndex(int surfaceIndex, int ring) => surfaceIndex + 1 + (3 * ring);

    private IReadOnlyList<GeoPosition>? CurvePositions(SpatialEntry entry)
    {
        if (entry.Kind == SpatialEntryKind.Instance)
        {
            var curves = _features[entry.Feature].Curves;
            return entry.Ordinal < curves.Count ? curves[entry.Ordinal] : null;
        }

        var surface = _spatials[entry.Parent];
        var surfaces = _features[surface.Feature].Surfaces;
        if (surface.Ordinal >= surfaces.Count)
            return null;
        var part = surfaces[surface.Ordinal];
        return entry.Part == 0
            ? part.ExteriorRing
            : entry.Part - 1 < part.InteriorRings.Count ? part.InteriorRings[entry.Part - 1] : null;
    }

    private PortrayalAssociation[] InformationAssociations(SpatialEntry entry) =>
        entry.Attribute is { InformationAssociations.Count: > 0 } attribute
            ? ResolveReferences(null, attribute.InformationAssociations)
            : [];

    private enum SpatialEntryKind : byte
    {
        Instance,
        Ring,
        StartPoint,
        EndPoint,
    }

    /// <summary>
    /// One row of the spatial table. <c>Feature</c> and <c>Ordinal</c> say
    /// where the coordinates are; <c>Parent</c> is the surface of a ring or the
    /// curve of an end point; <c>Part</c> is a ring's index (0 for the
    /// exterior) or a surface's ring count.
    /// </summary>
    private readonly record struct SpatialEntry(
        SpatialType Type,
        SpatialEntryKind Kind,
        int Feature,
        int Ordinal,
        int Parent,
        int Part,
        GmlSpatialAttribute? Attribute);

    private sealed class SpatialTableBuilder(IReadOnlyList<IS100Feature> features)
    {
        private readonly List<SpatialEntry> _entries = [];
        private readonly List<List<int>?> _users = [];
        private readonly Dictionary<string, int> _byGeometryId = new(StringComparer.Ordinal);

        public SpatialAssociation[][] Build(
            out SpatialEntry[] entries,
            out Dictionary<string, int> byGeometryId,
            out int[]?[] featuresBySpatial)
        {
            var associations = new SpatialAssociation[features.Count][];
            var list = new List<SpatialAssociation>();
            for (var handle = 0; handle < features.Count; handle++)
            {
                list.Clear();
                AddFeature(handle, features[handle], list);
                associations[handle] = list.Count == 0 ? [] : [.. list];
            }

            entries = [.. _entries];
            byGeometryId = _byGeometryId;
            featuresBySpatial = new int[_users.Count][];
            for (var i = 0; i < _users.Count; i++)
                featuresBySpatial[i] = _users[i] is { } users ? [.. users] : null;
            return associations;
        }

        private void AddFeature(int handle, IS100Feature feature, List<SpatialAssociation> associations)
        {
            int points = 0, curves = 0, surfaces = 0;
            IReadOnlyList<SurfacePart>? surfaceParts = null;

            foreach (var attribute in feature.SpatialAttributes)
            {
                var type = Classify(attribute.GeometryType);
                if (type == SpatialType.None)
                    continue;

                var ordinal = type switch
                {
                    SpatialType.Point => points++,
                    SpatialType.Curve => curves++,
                    SpatialType.Surface => surfaces++,
                    _ => 0,
                };

                if (attribute.GeometryId is not { Length: > 0 } geometryId
                    || !_byGeometryId.TryGetValue(geometryId, out var index)
                    || _entries[index].Type != type)
                {
                    index = AddInstance(type, handle, ordinal, attribute, feature, ref surfaceParts);
                    if (attribute.GeometryId is { Length: > 0 } id)
                        _byGeometryId.TryAdd(id, index);
                }

                Use(index, handle, attribute, associations);
            }

            if (feature.SpatialAttributes.Count > 0 || feature.GeometryType == S100GeometryType.None)
                return;

            // A reader that keeps no spatial attributes: one instance per parsed geometry.
            switch (feature.GeometryType)
            {
                case S100GeometryType.Point:
                    var type = feature.Points.Count > 1 ? SpatialType.MultiPoint : SpatialType.Point;
                    if (feature.Points.Count > 0)
                        Use(AddInstance(type, handle, 0, null, feature, ref surfaceParts), handle, null, associations);
                    break;
                case S100GeometryType.Curve:
                    for (var k = 0; k < feature.Curves.Count; k++)
                        Use(AddInstance(SpatialType.Curve, handle, k, null, feature, ref surfaceParts), handle, null, associations);
                    break;
                case S100GeometryType.Surface:
                    var surfaceCount = (surfaceParts ??= feature.Surfaces).Count;
                    for (var k = 0; k < surfaceCount; k++)
                        Use(AddInstance(SpatialType.Surface, handle, k, null, feature, ref surfaceParts), handle, null, associations);
                    break;
            }
        }

        private void Use(int index, int handle, GmlSpatialAttribute? attribute, List<SpatialAssociation> associations)
        {
            var users = _users[index] ??= [];
            if (users.Count == 0 || users[^1] != handle)
                users.Add(handle);
            associations.Add(new SpatialAssociation(
                new SpatialId(_entries[index].Type, (uint)index),
                SpatialOrientation.Forward,
                attribute?.ScaleMinimum,
                attribute?.ScaleMaximum));
        }

        private int AddInstance(
            SpatialType type,
            int handle,
            int ordinal,
            GmlSpatialAttribute? attribute,
            IS100Feature feature,
            ref IReadOnlyList<SurfacePart>? surfaceParts)
        {
            var index = _entries.Count;
            var rings = 0;
            if (type == SpatialType.Surface)
            {
                surfaceParts ??= feature.Surfaces;
                rings = ordinal < surfaceParts.Count ? 1 + surfaceParts[ordinal].InteriorRings.Count : 0;
            }

            Add(new SpatialEntry(type, SpatialEntryKind.Instance, handle, ordinal, -1, rings, attribute));
            if (type == SpatialType.Curve)
                AddEndPoints(index, handle);

            for (var ring = 0; ring < rings; ring++)
            {
                var ringIndex = _entries.Count;
                Add(new SpatialEntry(SpatialType.Curve, SpatialEntryKind.Ring, handle, ordinal, index, ring, null));
                AddEndPoints(ringIndex, handle);
            }

            return index;
        }

        private void AddEndPoints(int curveIndex, int handle)
        {
            Add(new SpatialEntry(SpatialType.Point, SpatialEntryKind.StartPoint, handle, 0, curveIndex, 0, null));
            Add(new SpatialEntry(SpatialType.Point, SpatialEntryKind.EndPoint, handle, 0, curveIndex, 0, null));
        }

        private void Add(SpatialEntry entry)
        {
            _entries.Add(entry);
            _users.Add(null);
        }

        // GML 3.2 and S-100 GML spatial object element names (S-100 Part 10b §10b-10.1).
        private static SpatialType Classify(string? geometryType) => geometryType switch
        {
            "Point" => SpatialType.Point,
            "MultiPoint" => SpatialType.MultiPoint,
            "Curve" or "LineString" or "CompositeCurve" or "OrientableCurve" or "MultiCurve" => SpatialType.Curve,
            "Surface" or "Polygon" or "CompositeSurface" or "OrientableSurface" or "MultiSurface" => SpatialType.Surface,
            _ => SpatialType.None,
        };
    }
}
