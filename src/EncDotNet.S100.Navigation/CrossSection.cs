using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// A depth cross section along a straight line from <see cref="A"/> to
/// <see cref="B"/>: the charted depth and the covering water-level series at
/// each sample, and the charted dangers near the line
/// (<c>docs/design/cross-section.md</c> §4).
/// </summary>
/// <remarks>
/// <para>
/// The work is in two halves, like the clearance check's. <see cref="Build"/>
/// reads every dataset once per line. <see cref="Evaluate"/> applies a time
/// and a needed depth to the result without reading a dataset again, so a
/// host can call it on every pointer move or at every step of a day
/// (<see cref="EvaluateOver"/>).
/// </para>
/// <para>
/// The rules are the route check's, so the section, the clearance check, the
/// pick report and the MCP <c>sample</c> tool give one depth and one water
/// level for a point and time: charted depth from
/// <see cref="IChartedDepthSource.Sample(GeoPosition)"/> (S-102 first, then
/// S-101), water level by <see cref="WaterLevelSnapshot.Resolve(IReadOnlyList{IWaterLevelSeries}, DateTime, int?)"/>
/// with its datum rule (<see cref="VerticalDatumCheck"/>), and dangers as
/// <see cref="ChartCheck"/> judges them, from the finest cell only.
/// </para>
/// <para>
/// The section is immutable and safe to evaluate from several threads at once.
/// </para>
/// </remarks>
public sealed class CrossSection
{
    /// <summary>The most samples a line gets; a longer line is sampled more coarsely (§4).</summary>
    public const int MaxSamples = 2000;

    /// <summary>
    /// How far from the line a charted danger counts (D10, §8 Q1): 50 m.
    /// </summary>
    public static Length DangerReach { get; } = Length.FromMetres(50);

    /// <summary>The sample spacing where no S-102 surface overlaps the line: 5 m (§4).</summary>
    public static Length DefaultSampleSpacing { get; } = Length.FromMetres(5);

    private readonly int[] _seriesGroup;
    private readonly IReadOnlyList<SeriesGroup> _groups;

    private CrossSection(
        GeoPosition a,
        GeoPosition b,
        double lengthMeters,
        double bearingDegrees,
        double spacingMeters,
        bool spacingLimited,
        IReadOnlyList<CrossSectionSample> samples,
        int[] seriesGroup,
        IReadOnlyList<SeriesGroup> groups,
        IReadOnlyList<CrossSectionDanger> dangers)
    {
        A = a;
        B = b;
        Length = Length.FromMetres(lengthMeters);
        Bearing = Angle.FromDegrees(bearingDegrees);
        SampleSpacing = Length.FromMetres(spacingMeters);
        IsSpacingLimited = spacingLimited;
        Samples = samples;
        _seriesGroup = seriesGroup;
        _groups = groups;
        Dangers = dangers;
        DepthDatasets = samples
            .Select(s => s.Depth?.DatasetId)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The start of the line: the left end of the section.</summary>
    public GeoPosition A { get; }

    /// <summary>The end of the line: the right end of the section.</summary>
    public GeoPosition B { get; }

    /// <summary>The line's length along the WGS-84 geodesic.</summary>
    public Length Length { get; }

    /// <summary>The initial true bearing from <see cref="A"/> to <see cref="B"/>.</summary>
    public Angle Bearing { get; }

    /// <summary>
    /// The distance between samples: the finest S-102 cell size that overlaps
    /// the line, otherwise <see cref="DefaultSampleSpacing"/>, shortened so the
    /// samples fall evenly from A to B, and lengthened only to keep within
    /// <see cref="MaxSamples"/> (<see cref="IsSpacingLimited"/>).
    /// </summary>
    public Length SampleSpacing { get; }

    /// <summary>
    /// <c>true</c> when <see cref="MaxSamples"/> made the spacing coarser than
    /// the data, which a host should state (§4).
    /// </summary>
    public bool IsSpacingLimited { get; }

    /// <summary>The samples, from A to B; the first is at A and the last at B.</summary>
    public IReadOnlyList<CrossSectionSample> Samples { get; }

    /// <summary>
    /// The charted dangers within <see cref="DangerReach"/> of the line, from
    /// the finest cell that covers each, ordered by distance from A (D10).
    /// </summary>
    public IReadOnlyList<CrossSectionDanger> Dangers { get; }

    /// <summary>The ids of the datasets that supplied a charted depth, in order of first use.</summary>
    public IReadOnlyList<string> DepthDatasets { get; }

    /// <summary>
    /// Builds the section: samples the line, reads each sample's charted depth
    /// and water-level series, and finds the dangers near it. Synchronous and
    /// CPU-bound; the token allows cooperative cancellation.
    /// </summary>
    /// <param name="a">The start of the line, in WGS-84.</param>
    /// <param name="b">The end of the line, in WGS-84.</param>
    /// <param name="sources">
    /// The route check's sources. <see cref="RouteCheckSources.Depth"/>,
    /// <see cref="RouteCheckSources.WaterLevel"/> and
    /// <see cref="RouteCheckSources.Charts"/> are read; a missing one leaves
    /// the section without depths, water level or dangers.
    /// </param>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <returns>The section.</returns>
    /// <exception cref="ArgumentException"><paramref name="a"/> and <paramref name="b"/> are the same point.</exception>
    public static CrossSection Build(GeoPosition a, GeoPosition b, RouteCheckSources sources, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var length = Wgs84Geodesy.GeodesicDistanceMetres(a, b);
        if (!(length > 0))
        {
            throw new ArgumentException("The line's ends must differ.", nameof(b));
        }

        var bearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(a, b);
        var extent = Extent([a, b]);

        var wanted = sources.Depth?.FinestGridSpacingMeters(extent) is { } grid && grid > 0
            ? grid
            : DefaultSampleSpacing.TotalMetres;
        var intervals = (int)Math.Ceiling(length / wanted);
        var limited = false;
        if (intervals + 1 > MaxSamples)
        {
            intervals = MaxSamples - 1;
            limited = true;
        }

        intervals = Math.Max(1, intervals);
        var spacing = length / intervals;

        var samples = new CrossSectionSample[intervals + 1];
        var seriesGroup = new int[intervals + 1];
        var groups = new List<SeriesGroup>();
        var groupIndex = new Dictionary<SeriesKey, int>();
        for (var i = 0; i <= intervals; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var position = i == 0 ? a : i == intervals ? b : Wgs84Geodesy.GeodesicInterpolate(a, b, i / (double)intervals);
            var depth = sources.Depth?.Sample(position);
            IReadOnlyList<IWaterLevelSeries> series = sources.WaterLevel?.Locate(position) ?? [];
            samples[i] = new CrossSectionSample(i, position, Length.FromMetres(i * spacing), depth, series);

            // Points that share their series (a station, or one grid cell)
            // and their depth datum share one read per evaluation.
            var key = new SeriesKey(series, depth?.VerticalDatum);
            if (!groupIndex.TryGetValue(key, out var g))
            {
                g = groups.Count;
                groupIndex[key] = g;
                groups.Add(new SeriesGroup(series, depth?.VerticalDatum));
            }

            seriesGroup[i] = g;
        }

        var dangers = sources.Charts is { } charts
            ? ReadCharts(charts, a, b, length, samples, spacing, cancellationToken)
            : [];

        return new CrossSection(a, b, length, bearing, spacing, limited, samples, seriesGroup, groups, dangers);
    }

    /// <summary>
    /// The time range of the water-level series that cover any sample, from
    /// the earliest first step to the latest last step (UTC), or <c>null</c>
    /// when none does. Harmonic predictions have no start or end, so they're
    /// left out. A host offers the nearest time inside it when the view time
    /// is outside the data (D19).
    /// </summary>
    /// <returns>The range, or <c>null</c>.</returns>
    public (DateTime Start, DateTime End)? WaterLevelTimeRange()
    {
        DateTime? start = null;
        DateTime? end = null;
        foreach (var group in _groups)
        {
            foreach (var series in group.Series)
            {
                if (series.Source.IsPredicted)
                {
                    continue;
                }

                if (start is null || series.Start < start)
                {
                    start = series.Start;
                }

                if (end is null || series.End > end)
                {
                    end = series.End;
                }
            }
        }

        return start is { } s && end is { } e ? (s, e) : null;
    }

    /// <summary>
    /// Evaluates the section at a time for a needed depth: the water level at
    /// each sample, the stretches deep enough and the reason for each gap.
    /// Reads no dataset.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <param name="neededDepth">
    /// The depth the vessel needs (draft, squat and required UKC, or the
    /// mariner's safety depth). It's never changed by a missing or refused
    /// water level (D8).
    /// </param>
    /// <returns>The evaluation.</returns>
    public CrossSectionEvaluation Evaluate(DateTimeOffset time, Depth neededDepth)
    {
        var utc = time.UtcDateTime;
        var needed = neededDepth.TotalMetres;

        var reads = new WaterLevelAtPoint[_groups.Count];
        for (var g = 0; g < _groups.Count; g++)
        {
            reads[g] = WaterLevelSnapshot.Resolve(_groups[g].Series, utc, _groups[g].DepthDatum);
        }

        var points = new CrossSectionPoint[Samples.Count];
        var anyApplied = false;
        var anyOutside = false;
        for (var i = 0; i < Samples.Count; i++)
        {
            var water = reads[_seriesGroup[i]];
            anyApplied |= water.Status == WaterLevelStatus.Applied;
            anyOutside |= water.Status is WaterLevelStatus.BeforeStart or WaterLevelStatus.AfterEnd;
            points[i] = Point(Samples[i], water, needed, subtractUncertainty: false);
        }

        // D19: a time outside the water-level data draws the seabed with no
        // surface and no width.
        var outside = anyOutside && !anyApplied;

        var dangers = new CrossSectionDangerState[Dangers.Count];
        for (var d = 0; d < Dangers.Count; d++)
        {
            dangers[d] = DangerState(Dangers[d], points[Dangers[d].NearestSample].WaterLevel, needed);
        }

        Block(points, dangers);

        IReadOnlyList<CrossSectionStretch> stretches = [];
        Length? width = null;
        Length? widthLessUncertainty = null;
        if (!outside)
        {
            stretches = Stretches(points);
            width = Longest(stretches);

            var less = new CrossSectionPoint[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                less[i] = Point(Samples[i], points[i].WaterLevel, needed, subtractUncertainty: true);
            }

            Block(less, dangers);
            widthLessUncertainty = Longest(Stretches(less));
        }

        return new CrossSectionEvaluation(
            time,
            neededDepth,
            points,
            stretches,
            Gaps(points),
            dangers,
            width,
            widthLessUncertainty,
            outside);
    }

    /// <summary>
    /// Evaluates the section at each step of a period, such as a day for the
    /// width-over-time plot (D13). Synchronous and CPU-bound; the token allows
    /// cooperative cancellation.
    /// </summary>
    /// <param name="start">The first time.</param>
    /// <param name="end">The last time, at or after <paramref name="start"/>.</param>
    /// <param name="step">The step, greater than zero.</param>
    /// <param name="neededDepth">The depth the vessel needs.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <returns>One evaluation per step, from <paramref name="start"/> to <paramref name="end"/> inclusive.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> isn't positive, or <paramref name="end"/> is before <paramref name="start"/>.</exception>
    public IReadOnlyList<CrossSectionEvaluation> EvaluateOver(
        DateTimeOffset start,
        DateTimeOffset end,
        TimeSpan step,
        Depth neededDepth,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(step, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        var result = new List<CrossSectionEvaluation>();
        for (var t = start; t <= end; t += step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(Evaluate(t, neededDepth));
        }

        return result;
    }

    private static CrossSectionPoint Point(CrossSectionSample sample, WaterLevelAtPoint water, double needed, bool subtractUncertainty)
    {
        var applied = water.Status == WaterLevelStatus.Applied && water.Sample is { } s ? s.HeightMeters : (double?)null;
        var height = applied is { } h ? Length.FromMetres(h) : (Length?)null;
        if (water.Status is WaterLevelStatus.BeforeStart or WaterLevelStatus.AfterEnd)
        {
            return new CrossSectionPoint(sample.Index, water, height, null, CrossSectionPointState.Gap, CrossSectionGapReason.OutsideWaterLevelTime);
        }

        if (sample.Depth is not { } depth)
        {
            return new CrossSectionPoint(sample.Index, water, height, null, CrossSectionPointState.Gap, CrossSectionGapReason.NoChartedDepth);
        }

        // D17: one sounding up to 250 m away doesn't describe the seabed here.
        if (depth.Kind == ChartedDepthKind.Sounding)
        {
            return new CrossSectionPoint(sample.Index, water, height, null, CrossSectionPointState.Gap, CrossSectionGapReason.SoundingOnly);
        }

        // D18: without an applied water level the depth is at chart datum,
        // for the same needed depth.
        var charted = depth.DepthMeters - (subtractUncertainty ? depth.UncertaintyMeters ?? 0 : 0);
        var available = charted + (applied ?? 0);
        var state = available >= needed ? CrossSectionPointState.Navigable : CrossSectionPointState.TooShallow;
        return new CrossSectionPoint(sample.Index, water, height, Depth.FromMetres(available), state);
    }

    private static CrossSectionDangerState DangerState(CrossSectionDanger danger, WaterLevelAtPoint water, double needed)
    {
        if (danger.ChartedDepth is not { } charted)
        {
            return new CrossSectionDangerState(CrossSectionDangerJudgement.UnknownDepth, null);
        }

        var level = water.Status == WaterLevelStatus.Applied && water.Sample is { } s ? s.HeightMeters : 0;
        var depth = charted.TotalMetres + level;
        return new CrossSectionDangerState(
            depth >= needed ? CrossSectionDangerJudgement.DeepEnough : CrossSectionDangerJudgement.TooShallow,
            Depth.FromMetres(depth));
    }

    // D10: a danger too shallow, or of unknown depth, ends the stretch it
    // stands in: every sample whose interval meets the danger is a gap.
    private void Block(CrossSectionPoint[] points, IReadOnlyList<CrossSectionDangerState> dangers)
    {
        var half = SampleSpacing.TotalMetres / 2;
        for (var d = 0; d < Dangers.Count; d++)
        {
            if (dangers[d].Judgement == CrossSectionDangerJudgement.DeepEnough)
            {
                continue;
            }

            var danger = Dangers[d];
            var from = danger.StartDistance.TotalMetres;
            var to = danger.EndDistance.TotalMetres;
            for (var i = 0; i < points.Length; i++)
            {
                var at = Samples[i].Distance.TotalMetres;
                if (at + half < from || at - half > to || points[i].State == CrossSectionPointState.Gap)
                {
                    continue;
                }

                points[i] = points[i] with
                {
                    State = CrossSectionPointState.Gap,
                    Gap = CrossSectionGapReason.Danger,
                    DangerIndex = d,
                };
            }
        }
    }

    // A stretch runs from its first deep-enough sample to its last; the width
    // is rounded down to a whole metre and never extended towards a sample
    // that isn't deep enough (§4).
    private IReadOnlyList<CrossSectionStretch> Stretches(CrossSectionPoint[] points)
    {
        var stretches = new List<CrossSectionStretch>();
        var i = 0;
        while (i < points.Length)
        {
            if (points[i].State != CrossSectionPointState.Navigable)
            {
                i++;
                continue;
            }

            var first = i;
            var lowConfidence = false;
            var shallowest = double.MaxValue;
            while (i < points.Length && points[i].State == CrossSectionPointState.Navigable)
            {
                lowConfidence |= Samples[i].Depth?.IsLowConfidence == true;
                if (points[i].Depth is { } available)
                {
                    shallowest = Math.Min(shallowest, available.TotalMetres);
                }

                i++;
            }

            var last = i - 1;
            var start = Samples[first].Distance;
            var end = Samples[last].Distance;
            stretches.Add(new CrossSectionStretch(
                first,
                last,
                start,
                end,
                Length.FromMetres(Math.Floor((end - start).TotalMetres + 1e-9)),
                Limit(points, first - 1),
                Limit(points, last + 1),
                lowConfidence,
                Depth.FromMetres(shallowest)));
        }

        return stretches;
    }

    private static CrossSectionLimit Limit(CrossSectionPoint[] points, int index) =>
        index < 0 || index >= points.Length
            ? CrossSectionLimit.LineEnd
            : points[index] switch
            {
                { State: CrossSectionPointState.TooShallow } => CrossSectionLimit.TooShallow,
                { Gap: CrossSectionGapReason.Danger } => CrossSectionLimit.Danger,
                _ => CrossSectionLimit.Gap,
            };

    private static Length Longest(IReadOnlyList<CrossSectionStretch> stretches)
    {
        var best = Length.Zero;
        foreach (var s in stretches)
        {
            if (s.Width > best)
            {
                best = s.Width;
            }
        }

        return best;
    }

    private IReadOnlyList<CrossSectionGap> Gaps(CrossSectionPoint[] points)
    {
        var gaps = new List<CrossSectionGap>();
        var i = 0;
        while (i < points.Length)
        {
            if (points[i].Gap is not { } reason)
            {
                i++;
                continue;
            }

            var first = i;
            var danger = points[i].DangerIndex;
            while (i < points.Length && points[i].Gap == reason && points[i].DangerIndex == danger)
            {
                i++;
            }

            var last = i - 1;
            gaps.Add(new CrossSectionGap(reason, first, last, Samples[first].Distance, Samples[last].Distance, danger));
        }

        return gaps;
    }

    // Finds the dangers near the line, and marks the samples without a depth
    // that stand on charted land.
    private static List<CrossSectionDanger> ReadCharts(
        IRouteChartSource charts,
        GeoPosition a,
        GeoPosition b,
        double length,
        IReadOnlyList<CrossSectionSample> samples,
        double spacing,
        CancellationToken cancellationToken)
    {
        var reach = DangerReach.TotalMetres;
        var bearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(a, b);
        var backBearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(b, a);

        // The line widened by the reach each side and beyond each end.
        var forwardAtB = backBearing + 180;
        var behindA = Wgs84Geodesy.GeodesicDestination(a, bearing + 180, reach);
        var pastB = Wgs84Geodesy.GeodesicDestination(b, forwardAtB, reach);
        GeoPosition Side(GeoPosition p, double heading) => Wgs84Geodesy.GeodesicDestination(p, heading, reach);
        IReadOnlyList<GeoPosition> ring =
        [
            Side(behindA, bearing - 90),
            Side(pastB, forwardAtB - 90),
            Side(pastB, forwardAtB + 90),
            Side(behindA, bearing + 90),
            Side(behindA, bearing - 90),
        ];
        var extent = Extent(ring);

        var features = charts.FeaturesInCorridor(ring, extent, RouteChartQuery.Default);
        var cells = new List<RouteChartCell>(charts.CellsNear(extent));
        var known = new HashSet<RouteChartCell>(cells, ReferenceEqualityComparer.Instance);
        foreach (var feature in features)
        {
            if (known.Add(feature.Cell))
            {
                cells.Add(feature.Cell);
            }
        }

        MarkLand(features, cells, samples, cancellationToken);

        var line = new LineFrame(a, b, length);
        var found = new List<CrossSectionDanger>();
        var seen = new HashSet<(string, string)>();
        foreach (var feature in features)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (feature.Kind != RouteChartFeatureKind.Danger || !seen.Add((feature.Cell.DatasetId, feature.FeatureId)))
            {
                continue;
            }

            if (Locate(feature, line, samples, reach) is not { } place)
            {
                continue;
            }

            // The finest-cell rule (ChartCheck rule 3, #947): the danger
            // counts when its cell is in the finest band covering it.
            if (!InFinestBand(feature.Cell, cells, place.Position))
            {
                continue;
            }

            var nearest = (int)Math.Clamp(Math.Round(place.Distance / spacing), 0, samples.Count - 1);
            found.Add(new CrossSectionDanger(
                feature,
                place.Position,
                Length.FromMetres(place.Distance),
                Length.FromMetres(place.Offset),
                Length.FromMetres(place.Start),
                Length.FromMetres(place.End),
                feature.DepthMeters is { } depth ? Depth.FromMetres(depth) : null,
                nearest));
        }

        found.Sort((x, y) => x.Distance.CompareTo(y.Distance));
        return found;
    }

    // D17: land with no height isn't the same gap as water with no depth. Land
    // counts from the finest cell covering the point, as a danger does.
    private static void MarkLand(
        IReadOnlyList<RouteChartFeature> features,
        IReadOnlyList<RouteChartCell> cells,
        IReadOnlyList<CrossSectionSample> samples,
        CancellationToken cancellationToken)
    {
        var land = features.Where(f => f.Kind == RouteChartFeatureKind.Land && f.Surfaces.Count > 0).ToList();
        if (land.Count == 0)
        {
            return;
        }

        foreach (var sample in samples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sample.Depth is null or { Kind: ChartedDepthKind.Sounding })
            {
                sample.IsLand = land.Any(f =>
                    GeoGeometry.Contains(f.Surfaces, sample.Position) && InFinestBand(f.Cell, cells, sample.Position));
            }
        }
    }

    private static bool InFinestBand(RouteChartCell cell, IReadOnlyList<RouteChartCell> cells, GeoPosition position)
    {
        var covering = cells.Where(c => c.Covers(position)).ToList();
        if (covering.Count == 0)
        {
            return false;
        }

        return CellScaleRanking.FinestBand(covering, c => c.Rank).Contains(cell, ReferenceEqualityComparer.Instance);
    }

    private readonly record struct Place(GeoPosition Position, double Distance, double Offset, double Start, double End);

    // Where a danger is along the line: its point nearest the line (distance
    // from A and offset), and the part of the line it stands beside, within
    // the reach. Null when no part of it is within the reach.
    private static Place? Locate(RouteChartFeature danger, LineFrame line, IReadOnlyList<CrossSectionSample> samples, double reach)
    {
        Place? best = null;
        double from = double.MaxValue, to = double.MinValue;

        void Offer(GeoPosition p, double distance, double offset)
        {
            if (offset > reach)
            {
                return;
            }

            from = Math.Min(from, distance);
            to = Math.Max(to, distance);
            if (best is null || offset < best.Value.Offset)
            {
                best = new Place(p, distance, offset, 0, 0);
            }
        }

        foreach (var p in danger.Points)
        {
            var (distance, offset) = line.Project(p);
            Offer(p, distance, offset);
        }

        foreach (var sample in samples)
        {
            if (danger.Surfaces.Count > 0 && GeoGeometry.Contains(danger.Surfaces, sample.Position))
            {
                Offer(sample.Position, sample.Distance.TotalMetres, 0);
            }
        }

        var outlines = new List<IReadOnlyList<GeoPosition>>(danger.Curves);
        foreach (var surface in danger.Surfaces)
        {
            outlines.Add(surface.ExteriorRing);
        }

        foreach (var outline in outlines)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var (distance, offset) = line.Project(outline[i]);
                Offer(outline[i], distance, offset);
                if (i + 1 < outline.Count && GeoGeometry.Crossing(line.A, line.B, outline[i], outline[i + 1])?.Fraction is { } u)
                {
                    var fraction = Math.Clamp(u, 0, 1);
                    Offer(Wgs84Geodesy.GeodesicInterpolate(line.A, line.B, fraction), fraction * line.Length, 0);
                }
            }
        }

        return best is { } b ? b with { Start = from, End = to } : null;
    }

    private static BoundingBox Extent(IReadOnlyList<GeoPosition> points)
    {
        double south = double.MaxValue, west = double.MaxValue, north = double.MinValue, east = double.MinValue;
        foreach (var p in points)
        {
            south = Math.Min(south, p.Latitude);
            north = Math.Max(north, p.Latitude);
            west = Math.Min(west, p.Longitude);
            east = Math.Max(east, p.Longitude);
        }

        return new BoundingBox(south, west, north, east);
    }

    // The line in local metres around a point, as ChartCheck projects onto a
    // track: the foot's distance from A (clamped to the line) and the true
    // offset from the line.
    private sealed class LineFrame(GeoPosition a, GeoPosition b, double length)
    {
        public GeoPosition A => a;

        public GeoPosition B => b;

        public double Length => length;

        public (double Distance, double Offset) Project(GeoPosition point)
        {
            var scale = Wgs84Geodesy.MetresPerDegree(point.Latitude);
            var ax = Wrap(a.Longitude - point.Longitude) * scale.East;
            var ay = (a.Latitude - point.Latitude) * scale.North;
            var bx = Wrap(b.Longitude - point.Longitude) * scale.East;
            var by = (b.Latitude - point.Latitude) * scale.North;
            var dx = bx - ax;
            var dy = by - ay;
            var lengthSquared = (dx * dx) + (dy * dy);
            var u = lengthSquared > 0 ? Math.Clamp(-((ax * dx) + (ay * dy)) / lengthSquared, 0, 1) : 0;
            var fx = ax + (dx * u);
            var fy = ay + (dy * u);
            return (u * length, Math.Sqrt((fx * fx) + (fy * fy)));
        }

        private static double Wrap(double degrees) =>
            degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;
    }

    private sealed record SeriesGroup(IReadOnlyList<IWaterLevelSeries> Series, int? DepthDatum);

    // Series lists compared element by element by reference, with the depth datum.
    private readonly struct SeriesKey(IReadOnlyList<IWaterLevelSeries> series, int? datum) : IEquatable<SeriesKey>
    {
        private readonly IReadOnlyList<IWaterLevelSeries> _series = series;
        private readonly int? _datum = datum;

        public bool Equals(SeriesKey other)
        {
            if (_datum != other._datum || _series.Count != other._series.Count)
            {
                return false;
            }

            for (var i = 0; i < _series.Count; i++)
            {
                if (!ReferenceEquals(_series[i], other._series[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is SeriesKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_datum);
            foreach (var s in _series)
            {
                hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s));
            }

            return hash.ToHashCode();
        }
    }
}
