using System.Collections.Concurrent;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// An <see cref="IPortrayalDataView"/> that presents only some of another
/// view's features, as if the dataset held no others. Both portrayal engines
/// read it the same way: the Part 9 FeatureXML written from it leaves the other
/// features out (S-100 Part 9 §9-7), and the Part 13 host functions over it
/// neither list them nor lead to them (Part 13 §13-8.2.1).
/// </summary>
/// <remarks>
/// <para>
/// This is how a render leaves out data rather than drawing: S-124 parts the
/// user has hidden, and the S-412 warnings not in force at the time step. The
/// filter decides which features exist for portrayal; the catalogue's rules
/// then run as written.
/// </para>
/// <para>
/// Every information type is kept. Handles are renumbered to keep the
/// <see cref="IPortrayalDataView"/> contract (the kept features are
/// <c>0</c> to <c>FeatureHandles.Length - 1</c>, in the inner view's order,
/// and the information types follow). Associations, the features using a
/// spatial object and the information associations of a spatial record are
/// translated to the new handles, and those leading to a left-out feature are
/// dropped. Spatial identifiers are the inner view's.
/// </para>
/// </remarks>
public sealed class FilteredPortrayalDataView : IPortrayalDataView
{
    private readonly IPortrayalDataView _inner;
    private readonly int[] _handles;
    private readonly int[] _innerOf;
    private readonly int[] _outerOf;
    private readonly int _featureCount;
    private readonly PortrayalAssociation[]?[] _associations;
    private readonly ConcurrentDictionary<SpatialId, int[]> _featuresBySpatial = new();
    private readonly ConcurrentDictionary<SpatialId, SpatialRecord> _records = new();

    /// <summary>
    /// Creates a view of the features of <paramref name="inner"/> for which
    /// <paramref name="keep"/> returns <see langword="true"/>, and all its
    /// information types.
    /// </summary>
    /// <param name="inner">The view to filter.</param>
    /// <param name="keep">Called once per feature handle of <paramref name="inner"/>.</param>
    public FilteredPortrayalDataView(IPortrayalDataView inner, Func<int, bool> keep)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(keep);
        _inner = inner;

        var innerFeatures = inner.FeatureHandles;
        var innerInformation = inner.InformationHandles;
        var innerCount = innerFeatures.Length + innerInformation.Length;
        _outerOf = new int[innerCount];
        var kept = new List<int>(innerFeatures.Length);
        foreach (var handle in innerFeatures)
        {
            if (keep(handle))
            {
                _outerOf[handle] = kept.Count;
                kept.Add(handle);
            }
            else
            {
                _outerOf[handle] = -1;
            }
        }

        _featureCount = kept.Count;
        foreach (var handle in innerInformation)
        {
            _outerOf[handle] = kept.Count;
            kept.Add(handle);
        }

        _innerOf = [.. kept];
        _handles = new int[_innerOf.Length];
        for (var handle = 0; handle < _handles.Length; handle++)
            _handles[handle] = handle;
        _associations = new PortrayalAssociation[_handles.Length][];
    }

    /// <summary>
    /// Filters <paramref name="inner"/> to the features whose external
    /// identifier (<see cref="IPortrayalDataView.GetExternalId"/>) is not in
    /// <paramref name="leftOut"/>, or returns <paramref name="inner"/> itself
    /// when <paramref name="leftOut"/> is empty.
    /// </summary>
    /// <param name="inner">The view to filter.</param>
    /// <param name="leftOut">The external identifiers of the features to leave out.</param>
    /// <returns>The filtered view, or <paramref name="inner"/>.</returns>
    public static IPortrayalDataView Without(IPortrayalDataView inner, IReadOnlySet<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(leftOut);
        return leftOut.Count == 0
            ? inner
            : new FilteredPortrayalDataView(inner, handle => !leftOut.Contains(inner.GetExternalId(handle)));
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _handles.AsSpan(0, _featureCount);

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => _handles.AsSpan(_featureCount);

    /// <inheritdoc/>
    public bool IsFeature(int handle) => Inner(handle) >= 0 && handle < _featureCount;

    /// <inheritdoc/>
    public string GetCode(int handle) => _inner.GetCode(Inner(handle));

    /// <inheritdoc/>
    public string GetExternalId(int handle) => _inner.GetExternalId(Inner(handle));

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle)
    {
        handle = -1;
        if (!_inner.TryGetHandle(externalId, out var inner))
            return false;
        handle = Outer(inner);
        return handle >= 0;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode) =>
        _inner.GetSimpleAttribute(Inner(handle), attributePath, attributeCode);

    /// <inheritdoc/>
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode) =>
        _inner.GetComplexAttributeCount(Inner(handle), attributePath, attributeCode);

    /// <inheritdoc/>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor) =>
        _inner.VisitAttributes(Inner(handle), visitor);

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle)
    {
        var inner = Inner(handle);
        var associations = Volatile.Read(ref _associations[handle]);
        if (associations is null)
        {
            associations = Translate(_inner.GetAssociations(inner));
            Volatile.Write(ref _associations[handle], associations);
        }

        return associations;
    }

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) =>
        _inner.GetSpatialAssociations(Inner(featureHandle));

    /// <inheritdoc/>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) =>
        _inner.GetMasks(Inner(featureHandle));

    /// <inheritdoc/>
    public SpatialRecord? GetSpatial(SpatialId id)
    {
        if (_records.TryGetValue(id, out var cached))
            return cached;

        var record = _inner.GetSpatial(id);
        if (record is null || record.InformationAssociations.Count == 0)
            return record;

        var associations = Translate(record.InformationAssociations);
        SpatialRecord translated = record switch
        {
            SpatialPoint point => new SpatialPoint { Id = point.Id, Position = point.Position, Z = point.Z, InformationAssociations = associations },
            SpatialMultiPoint multi => new SpatialMultiPoint { Id = multi.Id, Positions = multi.Positions, Z = multi.Z, InformationAssociations = associations },
            SpatialCurve curve => new SpatialCurve { Id = curve.Id, StartPoint = curve.StartPoint, EndPoint = curve.EndPoint, ControlPoints = curve.ControlPoints, InformationAssociations = associations },
            SpatialCompositeCurve composite => new SpatialCompositeCurve { Id = composite.Id, Components = composite.Components, InformationAssociations = associations },
            SpatialSurface surface => new SpatialSurface { Id = surface.Id, ExteriorRing = surface.ExteriorRing, InteriorRings = surface.InteriorRings, InformationAssociations = associations },
            _ => record,
        };
        return _records.GetOrAdd(id, translated);
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id)
    {
        if (_featuresBySpatial.TryGetValue(id, out var cached))
            return cached;

        var inner = _inner.GetFeaturesUsingSpatial(id);
        var result = new List<int>(inner.Length);
        foreach (var handle in inner)
        {
            var outer = Outer(handle);
            if (outer >= 0)
                result.Add(outer);
        }

        return _featuresBySpatial.GetOrAdd(id, [.. result]);
    }

    private int Inner(int handle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(handle);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(handle, _innerOf.Length);
        return _innerOf[handle];
    }

    private int Outer(int innerHandle) =>
        (uint)innerHandle < (uint)_outerOf.Length ? _outerOf[innerHandle] : -1;

    private PortrayalAssociation[] Translate(IReadOnlyList<PortrayalAssociation> associations)
    {
        if (associations.Count == 0)
            return [];

        var result = new List<PortrayalAssociation>(associations.Count);
        foreach (var association in associations)
        {
            var target = Outer(association.Target);
            if (target >= 0)
                result.Add(association with { Target = target });
        }

        return [.. result];
    }
}
