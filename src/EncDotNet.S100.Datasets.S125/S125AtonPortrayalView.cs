using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S125;

/// <summary>
/// Presents the aids to navigation of an S-125 dataset as S-101 features, so
/// the S-101 Portrayal Catalogue's AtoN rules can portray them: a decorator
/// over the dataset's <see cref="GmlPortrayalDataView"/> (encoding-independent
/// portrayal design note, §6 hook H3).
/// </summary>
/// <remarks>
/// <para>
/// <b>Features.</b> Only the aids <see cref="S125AtonPortrayalProjection"/>
/// projects are exposed, in dataset order, with their S-101 feature type and
/// their attributes in S-101 terms (topmarks lifted onto their structure,
/// renamed attributes). <see cref="GetExternalId"/> is the S-125
/// <c>gml:id</c>. There are no information types: the S-125 information
/// types are portrayed by the S-125 catalogue, not the S-101 rules.
/// </para>
/// <para>
/// <b>Associations.</b> The S-125 <c>StructureEquipment</c> association
/// (roles <c>parent</c> on the equipment and <c>child</c> on the structure;
/// S-125 Edition 1.0.0 §StructureEquipment) becomes the S-101
/// <c>StructureEquipment</c> association with roles <c>theStructure</c> and
/// <c>theEquipment</c>. A feature lists its structures first, then its
/// equipment. Other associations have no S-101 counterpart and are left out.
/// </para>
/// <para>
/// <b>Geometry.</b> Point aids at the same position (to within
/// <see cref="S125AtonPortrayalProjection"/>'s tolerance) share one point
/// record, as structure and equipment share a point in S-101 data: a light's
/// flare direction and the offset of its description depend on the other
/// features at the point (S-101 <c>LightFlareAndDescription</c>,
/// <c>GetColocatedTextCount</c>). Curves and surfaces are the records of the
/// underlying view.
/// </para>
/// </remarks>
public sealed class S125AtonPortrayalView : IPortrayalDataView
{
    private const string StructureEquipment = "StructureEquipment";

    private readonly IPortrayalDataView _inner;
    private readonly S125ProjectedAton[] _aids;
    private readonly S100AttributeSet[] _attributes;
    private readonly int[] _innerHandles;
    private readonly int[] _handles;
    private readonly Dictionary<int, int> _handleByInner;
    private readonly Dictionary<string, int> _handleById;
    private readonly PortrayalAssociation[][] _associations;
    private readonly SpatialAssociation[][] _spatialAssociations;
    private readonly Dictionary<SpatialId, int[]> _featuresBySharedPoint;

    /// <summary>
    /// Creates the view over the portrayable aids of <paramref name="dataset"/>.
    /// </summary>
    /// <param name="dataset">The S-125 dataset.</param>
    /// <param name="s101Catalogue">The S-101 feature catalogue the rules are written against.</param>
    public S125AtonPortrayalView(S125Dataset dataset, FeatureCatalogue s101Catalogue)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(s101Catalogue);

        _inner = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes);
        _aids = [.. S125AtonPortrayalProjection.Project(dataset, s101Catalogue)];
        _attributes = new S100AttributeSet[_aids.Length];
        _innerHandles = new int[_aids.Length];
        _handles = new int[_aids.Length];
        _handleByInner = new Dictionary<int, int>(_aids.Length);
        _handleById = new Dictionary<string, int>(_aids.Length, StringComparer.Ordinal);
        for (var handle = 0; handle < _aids.Length; handle++)
        {
            var aid = _aids[handle];
            _handles[handle] = handle;
            _attributes[handle] = new S100AttributeSet(aid.Attributes);
            _innerHandles[handle] = _inner.TryGetHandle(aid.Source.Id, out var inner) ? inner : -1;
            if (_innerHandles[handle] >= 0)
                _handleByInner.TryAdd(_innerHandles[handle], handle);
            _handleById.TryAdd(aid.Source.Id, handle);
        }

        _associations = BuildStructureEquipment();
        _spatialAssociations = BuildSpatialAssociations(out _featuresBySharedPoint);
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _handles;

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => [];

    /// <summary>The S-125 feature each handle presents, with its projection.</summary>
    public IReadOnlyList<S125ProjectedAton> Aids => _aids;

    /// <inheritdoc/>
    public bool IsFeature(int handle)
    {
        CheckHandle(handle);
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>The S-101 feature type the aid is portrayed as.</remarks>
    public string GetCode(int handle)
    {
        CheckHandle(handle);
        return _aids[handle].S101FeatureType;
    }

    /// <inheritdoc/>
    public string GetExternalId(int handle)
    {
        CheckHandle(handle);
        return _aids[handle].Source.Id;
    }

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
        CheckHandle(handle);
        return _attributes[handle].ResolvePath(attributePath)?.GetValues(attributeCode) ?? [];
    }

    /// <inheritdoc/>
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode)
    {
        ArgumentNullException.ThrowIfNull(attributeCode);
        CheckHandle(handle);
        return _attributes[handle].ResolvePath(attributePath)?.GetComplex(attributeCode).Count ?? 0;
    }

    /// <inheritdoc/>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        CheckHandle(handle);
        _attributes[handle].Accept(visitor);
    }

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle)
    {
        CheckHandle(handle);
        return _associations[handle];
    }

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle)
    {
        CheckHandle(featureHandle);
        return _spatialAssociations[featureHandle];
    }

    /// <inheritdoc/>
    /// <remarks>S-125 aids carry no masks the S-101 rules read; always empty.</remarks>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle)
    {
        CheckHandle(featureHandle);
        return [];
    }

    /// <inheritdoc/>
    public SpatialRecord? GetSpatial(SpatialId id) => _inner.GetSpatial(id);

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id)
    {
        if (_featuresBySharedPoint.TryGetValue(id, out var shared))
            return shared;

        var inner = _inner.GetFeaturesUsingSpatial(id);
        if (inner.IsEmpty)
            return [];

        var result = new List<int>(inner.Length);
        foreach (var handle in inner)
        {
            if (_handleByInner.TryGetValue(handle, out var own))
                result.Add(own);
        }

        return result.ToArray();
    }

    private void CheckHandle(int handle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(handle);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(handle, _aids.Length);
    }

    // S-125 StructureEquipment (parent / child) → S-101 StructureEquipment
    // (theStructure / theEquipment), in the order the references are met.
    private PortrayalAssociation[][] BuildStructureEquipment()
    {
        var structures = new List<int>?[_aids.Length];
        var equipment = new List<int>?[_aids.Length];

        void Link(int structure, int item)
        {
            var e = equipment[structure] ??= [];
            if (!e.Contains(item))
                e.Add(item);
            var s = structures[item] ??= [];
            if (!s.Contains(structure))
                s.Add(structure);
        }

        for (var handle = 0; handle < _aids.Length; handle++)
        {
            if (_innerHandles[handle] < 0)
                continue;
            foreach (var association in _inner.GetAssociations(_innerHandles[handle]))
            {
                if (association.Kind != PortrayalAssociationKind.Feature
                    || !_handleByInner.TryGetValue(association.Target, out var other))
                {
                    continue;
                }

                if (association.RoleCode == "parent")
                    Link(other, handle);
                else if (association.RoleCode == "child")
                    Link(handle, other);
            }
        }

        var result = new PortrayalAssociation[_aids.Length][];
        for (var handle = 0; handle < _aids.Length; handle++)
        {
            var list = new List<PortrayalAssociation>();
            foreach (var structure in structures[handle] ?? [])
                list.Add(new PortrayalAssociation(PortrayalAssociationKind.Feature, StructureEquipment, "theStructure", structure));
            foreach (var item in equipment[handle] ?? [])
                list.Add(new PortrayalAssociation(PortrayalAssociationKind.Feature, StructureEquipment, "theEquipment", item));
            result[handle] = [.. list];
        }

        return result;
    }

    // The inner view's spatial associations, with every point replaced by
    // the first point of an aid at the same position.
    private SpatialAssociation[][] BuildSpatialAssociations(out Dictionary<SpatialId, int[]> featuresBySharedPoint)
    {
        var shared = new List<(GeoPosition Position, SpatialId Id, List<int> Users)>();
        var result = new SpatialAssociation[_aids.Length][];
        for (var handle = 0; handle < _aids.Length; handle++)
        {
            var inner = _innerHandles[handle] >= 0 ? _inner.GetSpatialAssociations(_innerHandles[handle]) : [];
            var associations = new SpatialAssociation[inner.Count];
            for (var i = 0; i < inner.Count; i++)
            {
                var association = inner[i];
                if (association.Spatial.Type == SpatialType.Point
                    && _inner.GetSpatial(association.Spatial) is SpatialPoint point)
                {
                    var index = shared.FindIndex(p => S125AtonPortrayalProjection.SamePosition(p.Position, point.Position));
                    if (index < 0)
                    {
                        index = shared.Count;
                        shared.Add((point.Position, association.Spatial, []));
                    }

                    if (shared[index].Users is { } users && (users.Count == 0 || users[^1] != handle))
                        users.Add(handle);
                    association = association with { Spatial = shared[index].Id };
                }

                associations[i] = association;
            }

            result[handle] = associations;
        }

        featuresBySharedPoint = shared.ToDictionary(p => p.Id, p => p.Users.ToArray());
        return result;
    }
}
