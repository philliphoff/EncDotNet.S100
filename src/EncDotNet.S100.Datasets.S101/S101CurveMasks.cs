using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// The curves a feature masks: its <c>MASK</c> field (S-100 Part 10a §10a-7.3.2.6;
/// S-101 PS §4.8.3), as a lookup by spatial record.
/// </summary>
/// <remarks>
/// <para>
/// Both mask indicators hide the curve's line work: truncated by the dataset
/// limit (<c>MIND</c> 1) and portrayal suppressed (<c>MIND</c> 2). S-100 Part 9a
/// §9a-11.2.1 has the host suppress masked spatial elements whenever it executes
/// a <c>LineInstruction</c>. A mask with any other indicator is ignored, so its
/// curve is drawn.
/// </para>
/// <para>
/// A feature without masks gives the default value, which allocates nothing.
/// A few masks are scanned in place; a long list (a SeabedArea that masks every
/// curve of its boundary, say) is put in a set once.
/// </para>
/// </remarks>
internal readonly struct S101CurveMasks
{
    // Up to this many masks a linear scan beats hashing.
    private const int ScanLimit = 8;

    private readonly IReadOnlyList<S101MaskedSpatialType>? _list;
    private readonly HashSet<(byte RecordName, uint RecordId)>? _set;

    private S101CurveMasks(IReadOnlyList<S101MaskedSpatialType>? list, HashSet<(byte, uint)>? set)
    {
        _list = list;
        _set = set;
    }

    /// <summary>Whether the feature masks no curve.</summary>
    public bool IsEmpty => _list is null && _set is null;

    /// <summary>The masks of <paramref name="feature"/>.</summary>
    public static S101CurveMasks For(S101FeatureRecord feature)
    {
        var masks = feature.Masks;
        if (masks.Count == 0)
            return default;

        if (masks.Count <= ScanLimit)
        {
            foreach (var mask in masks)
            {
                if (Hides(mask))
                    return new S101CurveMasks(masks, null);
            }
            return default;
        }

        HashSet<(byte, uint)>? set = null;
        foreach (var mask in masks)
        {
            if (Hides(mask))
                (set ??= new HashSet<(byte, uint)>(masks.Count)).Add((mask.RecordName, mask.RecordId));
        }
        return set is null ? default : new S101CurveMasks(null, set);
    }

    /// <summary>Whether the feature masks the spatial record <paramref name="recordName"/>:<paramref name="recordId"/>.</summary>
    public bool Masks(byte recordName, uint recordId)
    {
        if (_set is not null)
            return _set.Contains((recordName, recordId));
        if (_list is null)
            return false;

        foreach (var mask in _list)
        {
            if (mask.RecordId == recordId && mask.RecordName == recordName && Hides(mask))
                return true;
        }
        return false;
    }

    private static bool Hides(S101MaskedSpatialType mask) =>
        mask.Indicator is S101MaskIndicator.TruncatedByDatasetLimit or S101MaskIndicator.SuppressPortrayal;
}

/// <summary>
/// Works out the polylines left to stroke along a feature's curves once its
/// masked curves are taken out: each run of unmasked, connected curves becomes
/// one polyline.
/// </summary>
/// <remarks>
/// <para>
/// The runs are views of the coordinates the curves were resolved into (the
/// feature's <see cref="EncDotNet.S100.Pipelines.Vector.Feature.Coordinates"/>, or one resolved curve), not
/// copies: the caller adds the curves in the order they were resolved, and
/// each curve advances a cursor by the number of positions
/// <see cref="S101VectorSource.ResolveCurveCoords"/> gave it.
/// </para>
/// <para>
/// A masked composite curve masks each of its curves; a masked curve inside a
/// composite masks only that curve (S-100 Part 3 §3-5.3.5: masked primitives may
/// be components at any level). The runs of a closed ring that meet across the
/// ring's start are joined, so an outline isn't broken where its ring begins.
/// </para>
/// </remarks>
internal sealed class S101StrokeRuns(S101Document document, S101CurveMasks masks, IReadOnlyList<GeoPosition> coordinates)
{
    private readonly List<IReadOnlyList<GeoPosition>> _runs = [];
    private int _cursor;
    private int _runStart = -1;

    // Within a ring: where it starts, whether a mask or a gap broke it, and the
    // index in _runs of the run that starts at the ring's first position, or -1.
    private bool _inRing;
    private int _ringStart;
    private bool _ringBroken;
    private int _ringFirstRun = -1;

    /// <summary>
    /// Whether a curve didn't fit the coordinates (they weren't resolved from
    /// the curves added), so <see cref="Runs"/> can't be trusted.
    /// </summary>
    public bool Invalid { get; private set; }

    /// <summary>The runs, once every curve has been added.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> Runs
    {
        get
        {
            CloseRun();
            return _runs;
        }
    }

    /// <summary>Starts a closed ring: the curves added until <see cref="EndRing"/> close on themselves.</summary>
    public void BeginRing()
    {
        CloseRun();
        _inRing = true;
        _ringStart = _cursor;
        _ringBroken = false;
        _ringFirstRun = -1;
    }

    /// <summary>Ends the ring, joining its last run to its first where they meet.</summary>
    public void EndRing()
    {
        if (!Invalid && _ringBroken && _ringFirstRun >= 0 && _runStart >= 0 && _runStart != _ringStart
            && _cursor - _runStart >= 1 && coordinates[_cursor - 1] == coordinates[_ringStart]
            && _runs[_ringFirstRun] is CoordinateRun first)
        {
            // The last run carries on into the first, without repeating the
            // ring's closing position.
            _runs[_ringFirstRun] = new CoordinateRun(coordinates, _runStart, _cursor - _runStart, first.Start + 1, first.Length - 1);
            _runStart = -1;
        }

        CloseRun();
        _inRing = false;
    }

    /// <summary>Adds the curve <paramref name="recordName"/>:<paramref name="recordId"/> in the given orientation.</summary>
    public void Add(byte recordName, uint recordId, byte orientation)
    {
        if (Invalid)
            return;

        if (masks.Masks(recordName, recordId))
        {
            CloseRun();
            _cursor += PositionCount(recordName, recordId);
            _ringBroken = true;
            Invalid |= _cursor > coordinates.Count;
            return;
        }

        if (recordName == S101VectorSource.RcnmCompositeCurve
            && document.CompositeCurves.TryGetValue(recordId, out var composite))
        {
            // The components in the order ResolveCurveCoords resolves them.
            var reversed = orientation == S101VectorSource.OrientationReverse;
            var components = composite.CurveComponents;
            for (int i = 0; i < components.Count; i++)
            {
                var component = components[reversed ? components.Count - 1 - i : i];
                var componentOrientation = reversed
                    ? (component.Orientation == S101VectorSource.OrientationReverse ? (byte)1 : S101VectorSource.OrientationReverse)
                    : component.Orientation;
                Add(component.RecordName, component.RecordId, componentOrientation);
            }
            return;
        }

        var count = PositionCount(recordName, recordId);
        if (count == 0)
            return;
        if (_cursor + count > coordinates.Count)
        {
            Invalid = true;
            return;
        }

        if (_runStart >= 0 && coordinates[_cursor - 1] != coordinates[_cursor])
        {
            // Not connected to the curve before: a new part.
            CloseRun();
            _ringBroken = true;
        }
        if (_runStart < 0)
        {
            _runStart = _cursor;
            if (_inRing && _cursor == _ringStart)
                _ringFirstRun = _runs.Count;
        }
        _cursor += count;
    }

    private void CloseRun()
    {
        if (_runStart < 0)
            return;
        if (_cursor - _runStart >= 2)
            _runs.Add(new CoordinateRun(coordinates, _runStart, _cursor - _runStart));
        else if (_ringFirstRun == _runs.Count)
            _ringFirstRun = -1;
        _runStart = -1;
    }

    // The number of positions S101VectorSource.ResolveCurveCoords gives a curve.
    private int PositionCount(byte recordName, uint recordId)
    {
        if (recordName == S101VectorSource.RcnmCurveSegment && document.CurveSegments.TryGetValue(recordId, out var segment))
        {
            var count = segment.IntermediateCoordinates.Count;
            foreach (var pta in segment.PointAssociations)
            {
                if (pta.Topology is 1 or 2 && document.Points.ContainsKey(pta.RecordId))
                    count++;
            }
            return count;
        }

        if (recordName == S101VectorSource.RcnmCompositeCurve && document.CompositeCurves.TryGetValue(recordId, out var composite))
        {
            var count = 0;
            foreach (var component in composite.CurveComponents)
                count += PositionCount(component.RecordName, component.RecordId);
            return count;
        }

        return 0;
    }
}

/// <summary>
/// A run of positions in another list, optionally carried on by a second run of
/// the same list (a ring's last run joined to its first): a view, not a copy.
/// </summary>
internal sealed class CoordinateRun(
    IReadOnlyList<GeoPosition> source, int start, int length, int wrapStart = 0, int wrapLength = 0)
    : IReadOnlyList<GeoPosition>
{
    /// <summary>Where the run starts in the source list.</summary>
    public int Start => start;

    /// <summary>The number of positions before any carried-on part.</summary>
    public int Length => length;

    /// <inheritdoc />
    public int Count => length + wrapLength;

    /// <inheritdoc />
    public GeoPosition this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return index < length ? source[start + index] : source[wrapStart + index - length];
        }
    }

    /// <inheritdoc />
    public IEnumerator<GeoPosition> GetEnumerator()
    {
        for (int i = 0; i < length; i++)
            yield return source[start + i];
        for (int i = 0; i < wrapLength; i++)
            yield return source[wrapStart + i];
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
