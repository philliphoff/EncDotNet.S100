using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Rendering.Scene;

/// <summary>
/// A resolved point-symbol asset: the processed (class-resolved) SVG content
/// plus the S-100 Part 9 §11.5 pivot offset expressed as a fraction of symbol
/// size in screen-space orientation (+Y = down).
/// </summary>
/// <param name="ProcessedSvg">Processed SVG content (no <c>svg-content://</c> prefix).</param>
/// <param name="PivotRelativeX">Pivot-to-centre offset as a fraction of width (+X = pivot left of centre).</param>
/// <param name="PivotRelativeY">Pivot-to-centre offset as a fraction of height (+Y = pivot above centre, screen +Y down).</param>
public readonly record struct SymbolAsset(
    string ProcessedSvg,
    double PivotRelativeX,
    double PivotRelativeY);

/// <summary>
/// Lowers a backend-agnostic S-100 Part 9 display list (a list of
/// <see cref="DrawingInstruction"/>s plus an <see cref="IFeatureGeometryProvider"/>)
/// into a resolved <see cref="VectorScene"/>: instructions are sorted into
/// Part 9 draw order, colours/symbols/line-styles are resolved, sizes are
/// converted from millimetres to display pixels by the <see cref="SizeProfile"/>
/// (by default <c>1 px = 0.32 mm</c>), and
/// geometry is projected to EPSG:3857. The result is consumed by both the
/// headless <c>SkiaDisplayListRenderer</c> and the Mapsui renderer so
/// the S-100 portrayal-correctness logic lives in exactly one place.
/// </summary>
/// <remarks>
/// <b>Scope.</b> Both solid-colour and tiled-symbol pattern area fills are
/// lowered into the IR. Pattern fills are emitted as
/// <see cref="PatternAreaPaintOp"/> only when a <see cref="PatternResolver"/>
/// is supplied (the headless Skia path and the Mapsui TiledScene subsystem);
/// the Mapsui feature path leaves the resolver unset and continues to drive its
/// own pattern collection / insert phase, so its output is unchanged. When
/// pattern ops are emitted they are priority-clipped via the shared
/// <see cref="PatternPriorityClipper"/> — the same algorithm the Mapsui feature
/// path uses — so all three paths clip identically. The (palette-independent)
/// clip result can be memoized via <see cref="PatternClipCache"/> so re-builds
/// that only change the palette skip the expensive overlay.
/// </remarks>
public sealed class VectorSceneBuilder
{
    /// <summary>
    /// Size, in millimetres, of one S-100 portrayal pixel on the nominal display
    /// surface (S-100 Part 9 §3.10.4 — 1 px = 0.32 mm). Used to convert
    /// spec-defined millimetre sizes to display pixels.
    /// </summary>
    public const double S100PixelSizeMm = 0.32;

    /// <summary>Resolves an S-100 colour token to an <see cref="RgbaColor"/>. Required.</summary>
    public required Func<string?, RgbaColor> ResolveColor { get; init; }

    /// <summary>
    /// Resolves a symbol name to a processed-SVG asset, or null when the symbol
    /// cannot be resolved (the op then carries a fallback dot). Optional.
    /// </summary>
    public Func<string, SymbolAsset?>? SymbolResolver { get; init; }

    /// <summary>Resolves a line-style name to its catalogue definition. Optional.</summary>
    public Func<string, LineStyle?>? LineStyleProvider { get; init; }

    /// <summary>
    /// Resolves an area-fill name to a pre-rasterised tiled pattern (PNG
    /// bytes). When set, <c>AreaInstruction</c>s with an
    /// <c>AreaFillReference</c> are lowered to a
    /// <see cref="PatternAreaPaintOp"/>; when unset (the Mapsui default),
    /// pattern instructions are skipped so the Mapsui renderer's existing
    /// pattern phase remains authoritative. Returning <see langword="null"/>
    /// for a given name silently drops just that instruction.
    /// </summary>
    public Func<string, byte[]?>? PatternResolver { get; init; }

    /// <summary>
    /// Optional memoizer for the pattern priority-clip result. When set, the
    /// builder routes the shared <see cref="PatternPriorityClipper.Clip"/> call
    /// through this delegate, so a re-build whose clip inputs are unchanged — most
    /// importantly a Day/Dusk/Night palette switch — reuses the previously
    /// computed (palette-independent) clip geometry instead of repeating the
    /// expensive NetTopologySuite overlay. The Mapsui renderer wires this to its
    /// pattern-clip cache for the default TiledScene render subsystem, matching
    /// the caching the Mapsui feature path already enjoys; the headless Skia path
    /// leaves it unset (a headless render clips once). Only consulted when a
    /// <see cref="PatternResolver"/> is also set (otherwise no pattern ops are
    /// emitted and there is nothing to clip).
    /// </summary>
    public PatternClipMemoizer? PatternClipCache { get; init; }

    /// <summary>Global scale factor applied to all point symbols (default 1.0).</summary>
    public double SymbolScale { get; init; } = 1.0;

    /// <summary>
    /// The factors that turn S-100 Part 9 millimetres and points into display
    /// pixels. Defaults to <see cref="SymbolSizeProfile.Screen"/>, the viewer's
    /// sizes; use <see cref="SymbolSizeProfile.Part9Millimetres"/> for physical
    /// sizes in print.
    /// </summary>
    public SymbolSizeProfile SizeProfile { get; init; } = SymbolSizeProfile.Screen;

    /// <summary>Global scale factor applied to all text labels (default 1.0).</summary>
    public double TextScale { get; init; } = 1.0;

    /// <summary>
    /// Optional dataset-wide out-of-scale-band cap, expressed as an S-100
    /// Part 9 §11.1 scale denominator (the cell's most-permissive
    /// <c>DataCoverage.minimumDisplayScale</c>; S-101 FC §3.1.1). When set,
    /// every op's effective <see cref="PaintOp.ScaleMinimum"/> is clamped to
    /// this denominator, so features lacking their own SCAMIN — and those
    /// whose SCAMIN is more permissive than the cell's — are hidden once the
    /// display is zoomed out past the cell's compilation scale. This mirrors
    /// the cap the Mapsui feature path applies via per-feature
    /// <c>MaxVisible</c> (<c>MapsuiDatasetRenderer.ApplyOutOfScaleBandCap</c>),
    /// keeping the <see cref="VectorScene"/> IR consumed by the TiledScene
    /// render subsystem in agreement with the Mapsui subsystem.
    /// </summary>
    public double? OutOfBandMinDisplayScale { get; init; }

    /// <summary>The <see cref="VectorScene.PreferLiveDrawing"/> hint to stamp on the built scene.</summary>
    public bool PreferLiveDrawing { get; init; }

    /// <summary>
    /// Clamps a per-op <c>ScaleMinimum</c> (largest allowed denominator) to the
    /// dataset-wide <see cref="OutOfBandMinDisplayScale"/> cap when one is set.
    /// An op with no SCAMIN inherits the cap; an op with a more-permissive
    /// SCAMIN is tightened to it. Returns the value unchanged when no cap is set.
    /// </summary>
    private double? CapScaleMinimum(double? scaleMinimum)
    {
        if (OutOfBandMinDisplayScale is not double cap)
            return scaleMinimum;
        return scaleMinimum.HasValue ? Math.Min(scaleMinimum.Value, cap) : cap;
    }

    /// <summary>
    /// Convenience helper that produces a <see cref="SymbolAsset"/> from raw SVG
    /// content by recovering the pivot (<see cref="SvgPivotMetrics.TryParse"/>)
    /// and processing CSS classes (<see cref="SvgProcessor.Process"/>). Returns
    /// null when the content is null/empty or processing fails.
    /// </summary>
    public static SymbolAsset? ResolveSymbolAsset(string? svgContent, ColorPalette? palette)
    {
        if (string.IsNullOrEmpty(svgContent))
            return null;
        try
        {
            var pivot = SvgPivotMetrics.TryParse(svgContent);
            var processed = SvgProcessor.Process(svgContent, palette);
            return new SymbolAsset(
                processed,
                pivot?.RelativeOffset.X ?? 0.0,
                pivot?.RelativeOffset.Y ?? 0.0);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Builds a resolved scene from the supplied display list and geometry.</summary>
    public VectorScene Build(
        IReadOnlyList<DrawingInstruction> instructions,
        IFeatureGeometryProvider geometryProvider) =>
        Build(instructions, geometryProvider, patternRegions: null);

    /// <summary>
    /// Builds a resolved scene and, when <paramref name="patternRegions"/> is
    /// supplied, adds to it the priority-clipped pattern regions the scene's
    /// <see cref="PatternAreaPaintOp"/>s are rebuilt from.
    /// </summary>
    internal VectorScene Build(
        IReadOnlyList<DrawingInstruction> instructions,
        IFeatureGeometryProvider geometryProvider,
        List<PatternRegion>? patternRegions)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(geometryProvider);

        var sorted = DrawOrder(instructions);

        // Where lines of different features share an edge, the one drawn last
        // hides the others there (S-100 Part 9 line suppression).
        var suppressed = LineSuppression.Apply(sorted, line => LinePolylines(line, geometryProvider));

        // Where each surface's point symbols and text go, worked out once per
        // feature (S-100 Part 9 AreaPlacement).
        var placements = new Dictionary<FeatureGeometry, SurfacePlacement?>(ReferenceEqualityComparer.Instance);
        SurfacePlacement? PlacementOf(FeatureGeometry geometry)
        {
            if (!placements.TryGetValue(geometry, out var placement))
                placements[geometry] = placement = PlaceOnSurface(geometry);
            return placement;
        }

        var ops = new List<PaintOp>(sorted.Count);
        var patternPriorities = new List<(PatternAreaPaintOp Op, AreaInstruction Instruction)>();
        HashSet<string>? featuresWithPatterns = null;

        foreach (var instruction in sorted)
        {
            // Track every feature carrying a pattern fill (even when its geometry
            // is missing or its tile does not resolve), mirroring the Mapsui
            // feature path: such a feature's own solid colour fill is not used as
            // a pattern exclusion area.
            if (instruction is AreaInstruction { AreaFillReference: not null })
                (featuresWithPatterns ??= new(StringComparer.Ordinal)).Add(instruction.FeatureReference);

            if (instruction is LineInstruction keptLine && suppressed.TryGetValue(keptLine, out var keptPolylines))
            {
                AddLines(ops, keptLine, keptPolylines);
                continue;
            }

            var geom = geometryProvider.GetGeometry(instruction.FeatureReference);

            bool hasAugmentedLine = instruction is LineInstruction { CoordinatesOverride: not null };
            if (!hasAugmentedLine && (geom is null || geom.Coordinates.Count == 0))
                continue;

            // A geometry with masked curves strokes only the curves left
            // (S-100 Part 9a §9a-11.2.1); its fill and symbols are unchanged.
            if (!hasAugmentedLine && instruction is LineInstruction maskedLine && geom?.StrokeParts is { } strokeParts)
            {
                AddLines(ops, maskedLine, strokeParts);
                continue;
            }

            // A curve or surface with several parts fills, outlines and draws
            // each part on its own, so no segment is drawn across the gaps
            // between them (issue #643).
            if (geom is { Parts.Count: > 1 }
                && instruction is AreaInstruction or LineInstruction { CoordinatesOverride: null })
            {
                foreach (var part in PartGeometries(geom))
                    AddOp(instruction, part);
                continue;
            }

            AddOp(instruction, geom);
        }

        void AddOp(DrawingInstruction instruction, FeatureGeometry? geom)
        {
            IEnumerable<PaintOp> built = instruction switch
            {
                // Pattern fills are lowered only when a resolver is supplied (the
                // headless path); otherwise they are deferred to the Mapsui
                // pattern phase, which collects/clips them outside this IR.
                AreaInstruction { AreaFillReference: { } patternRef } areaPattern when geom is not null
                    => BuildPatternArea(areaPattern, patternRef, geom),
                AreaInstruction area when geom is not null => BuildArea(area, geom),
                LineInstruction line => BuildLine(line, geom),
                PointInstruction point when geom is not null => [BuildPoint(point, geom, PlacementOf)],
                TextInstruction text when geom is not null => BuildText(text, geom, PlacementOf) is { } textOp ? [textOp] : [],
                _ => [],
            };

            foreach (var op in built)
            {
                op.Instruction = instruction;
                ops.Add(op);
                if (op is PatternAreaPaintOp patternOp && instruction is AreaInstruction patternInstruction)
                    patternPriorities.Add((patternOp, patternInstruction));
            }
        }


        // Priority-clip pattern ops in the IR (shared with the Mapsui feature
        // path via PatternPriorityClipper) so the headless Skia backend and the
        // Mapsui TiledScene subsystem clip identically to the Mapsui feature arm.
        if (patternPriorities.Count > 0)
            ClipPatternAreas(ops, patternPriorities, featuresWithPatterns, patternRegions);

        return new VectorScene(ops) { ScaleMinimumCap = OutOfBandMinDisplayScale, PreferLiveDrawing = PreferLiveDrawing };
    }

    // Strokes each polyline with the line instruction.
    private void AddLines(List<PaintOp> ops, LineInstruction line, IReadOnlyList<IReadOnlyList<GeoPosition>> polylines)
    {
        foreach (var polyline in polylines)
        {
            foreach (var op in BuildLine(line, polyline))
            {
                op.Instruction = line;
                ops.Add(op);
            }
        }
    }

    /// <summary>
    /// Sorts a display list into S-100 Part 9 draw order: display plane, then
    /// drawing priority, then the geometry rule within a priority (areas,
    /// pattern fills, lines, points, text). A higher-priority area therefore
    /// covers a lower-priority line (#1126). The sort is stable, so ties keep
    /// display-list order.
    /// </summary>
    internal static List<DrawingInstruction> DrawOrder(IReadOnlyList<DrawingInstruction> instructions) =>
        instructions
            .OrderBy(i => i.Plane == EncDotNet.S100.Pipelines.Vector.DisplayPlane.OverRadar ? 1 : 0)
            .ThenBy(i => i.DrawingPriority)
            .ThenBy(i => i switch
            {
                AreaInstruction { AreaFillReference: not null } => 1,
                AreaInstruction => 0,
                LineInstruction => 2,
                PointInstruction => 3,
                TextInstruction => 4,
                _ => 5,
            })
            .ToList();

    /// <summary>
    /// The polylines a line instruction draws: its coordinates override, else
    /// its feature's stroke parts when some of its curves are masked
    /// (<see cref="FeatureGeometry.StrokeParts"/>), else each part of its
    /// feature's geometry, or <see langword="null"/> when it has none.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<GeoPosition>>? LinePolylines(
        LineInstruction line,
        IFeatureGeometryProvider geometryProvider)
    {
        if (line.CoordinatesOverride is { } coordinates)
            return [coordinates];
        if (geometryProvider.GetGeometry(line.FeatureReference) is not { Coordinates.Count: > 0 } lineGeometry)
            return null;
        if (lineGeometry.StrokeParts is { } strokeParts)
            return strokeParts;
        return lineGeometry.Parts.Count > 1 ? lineGeometry.Parts : [lineGeometry.Coordinates];
    }

    private static readonly GeometryFactory ClipGeometryFactory = new();

    /// <summary>
    /// Applies S-100 Part 9 §11.3 pattern priority-clipping to the pattern ops in
    /// <paramref name="ops"/> using the shared <see cref="PatternPriorityClipper"/>,
    /// then puts each priority's clipped result back in that priority's place. Pattern
    /// ops are grouped by (pattern reference, drawing priority) — matching the
    /// Mapsui feature path — so both render arms produce identical clip topology.
    /// </summary>
    /// <remarks>
    /// A clipped group can become a <see cref="MultiPolygon"/>, so one input op may
    /// expand into several output ops (one per polygon). Because clipping merges the
    /// ops of a group into a single geometry, the resulting op(s) carry the group's
    /// <em>union</em> scale-visibility band (the widest visible range across the
    /// merged ops); this is a superset, so a merged region is never over-culled. In
    /// practice ops sharing a pattern reference and priority also share their scale
    /// rules, so the band is unchanged in the common case.
    /// </remarks>
    private void ClipPatternAreas(
        List<PaintOp> ops,
        List<(PatternAreaPaintOp Op, AreaInstruction Instruction)> patternPriorities,
        HashSet<string>? featuresWithPatterns,
        List<PatternRegion>? patternRegions)
    {
        // Fully-opaque non-patterned solid colour fills (e.g. land) occlude
        // patterns. Translucent fills (alpha < 255 — an AreaInstruction's
        // Transparency is folded into the fill alpha) do not fully hide what lies
        // under them, and PatternPriorityClipper treats every supplied polygon as
        // a full occluder, so they must not clip patterns. A feature that itself
        // carries a pattern does not contribute its solid fill as an exclusion
        // area (mirrors the Mapsui feature path).
        var excludes = new List<Polygon>();
        foreach (var op in ops)
        {
            if (op is AreaPaintOp area
                && area.Fill.A == 255
                && (featuresWithPatterns is null || !featuresWithPatterns.Contains(area.FeatureReference)))
            {
                var polygon = CreatePolygon(area.WorldShell, area.WorldHoles);
                if (polygon is not null)
                    excludes.Add(polygon);
            }
        }

        // Group pattern ops by (pattern reference, priority), building NTS polygons
        // and a merged template (tile + union scale band) per group. Pattern
        // references are compared case-insensitively (OrdinalIgnoreCase) to match
        // the Mapsui feature path's tile-resolution comparer, so mixed-case
        // references group identically across both render arms.
        var groupOrder = new List<(string PatternRef, int Priority)>();
        var groupPolygons = new Dictionary<(string, int), List<Polygon>>(PatternGroupKeyComparer);
        var groupTemplates = new Dictionary<(string, int), PatternGroupTemplate>(PatternGroupKeyComparer);
        var unclippable = new List<PatternAreaPaintOp>();
        var priorityOf = new Dictionary<PatternAreaPaintOp, int>(ReferenceEqualityComparer.Instance);
        var groupInstructions = patternRegions is null
            ? null
            : new Dictionary<(string, int), List<AreaInstruction>>(PatternGroupKeyComparer);

        foreach (var (op, instruction) in patternPriorities)
        {
            int priority = instruction.DrawingPriority;
            priorityOf[op] = priority;
            var polygon = CreatePolygon(op.WorldShell, op.WorldHoles);
            if (polygon is null)
            {
                // Degenerate ring: keep the op visible rather than dropping it.
                unclippable.Add(op);
                continue;
            }

            var key = (op.PatternReference, priority);
            if (groupPolygons.TryGetValue(key, out var list))
            {
                groupTemplates[key] = groupTemplates[key].MergeBand(op.ScaleMinimum, op.ScaleMaximum);
            }
            else
            {
                list = [];
                groupPolygons[key] = list;
                groupOrder.Add(key);
                groupTemplates[key] = new PatternGroupTemplate(
                    op.FeatureReference, op.TilePng, op.ScaleMinimum, op.ScaleMaximum);
            }

            list.Add(polygon);

            if (groupInstructions is not null)
            {
                if (!groupInstructions.TryGetValue(key, out var members))
                    groupInstructions[key] = members = [];
                // A multi-part surface lowers to several ops of one instruction.
                if (!members.Contains(instruction, ReferenceEqualityComparer.Instance))
                    members.Add(instruction);
            }
        }

        // The shared clipper requires entries pre-sorted ascending by priority.
        groupOrder.Sort((a, b) => a.Priority.CompareTo(b.Priority));

        var entries = new List<PatternPriorityClipper.PatternGroup>(groupOrder.Count);
        foreach (var key in groupOrder)
            entries.Add(new PatternPriorityClipper.PatternGroup(key.PatternRef, key.Priority, groupPolygons[key]));

        var clipped = PatternClipCache is null
            ? PatternPriorityClipper.Clip(entries, excludes)
            : PatternClipCache(() => PatternPriorityClipper.Clip(entries, excludes));

        // Rebuild pattern ops from the clipped geometry, expanding a MultiPolygon
        // result into one op per polygon.
        var rebuilt = new List<(int Priority, PaintOp Op)>();
        foreach (var (patternRef, priority, geometry) in clipped)
        {
            if (geometry.IsEmpty)
                continue;

            var template = groupTemplates.TryGetValue((patternRef, priority), out var found)
                ? found
                // A memoized clip result (shared with the Mapsui feature arm via
                // PatternClipCache) can, in a pathological case, carry a group key
                // absent from this build's templates; skip it rather than throw.
                : (PatternGroupTemplate?)null;
            if (template is null)
                continue;

            if (groupInstructions is not null
                && groupInstructions.TryGetValue((patternRef, priority), out var members))
            {
                patternRegions!.Add(new PatternRegion(patternRef, priority, members, geometry));
            }

            foreach (var (shell, holes) in EnumeratePolygonRings(geometry))
            {
                rebuilt.Add((priority, new PatternAreaPaintOp
                {
                    FeatureReference = template.Value.FeatureReference,
                    ScaleMinimum = template.Value.ScaleMinimum,
                    ScaleMaximum = template.Value.ScaleMaximum,
                    PatternReference = patternRef,
                    WorldShell = shell,
                    WorldHoles = holes,
                    TilePng = template.Value.TilePng,
                }));
            }
        }

        foreach (var op in unclippable)
            rebuilt.Add((priorityOf[op], op));

        // Put each priority's clipped patterns back where that priority's first
        // pattern op was, so patterns keep their place in the Part 9 draw order.
        var placed = new HashSet<int>();
        var reordered = new List<PaintOp>(ops.Count - patternPriorities.Count + rebuilt.Count);
        foreach (var op in ops)
        {
            if (op is not PatternAreaPaintOp pattern)
            {
                reordered.Add(op);
                continue;
            }

            int priority = priorityOf[pattern];
            if (placed.Add(priority))
            {
                foreach (var (p, patternOp) in rebuilt)
                {
                    if (p == priority)
                        reordered.Add(patternOp);
                }
            }
        }

        ops.Clear();
        ops.AddRange(reordered);
    }

    /// <summary>
    /// Groups pattern-clip keys by drawing priority and case-insensitive pattern
    /// reference (<see cref="StringComparison.OrdinalIgnoreCase"/>), mirroring the
    /// Mapsui feature path's tile-resolution comparer so both render arms produce
    /// identical clip topology for mixed-case pattern references.
    /// </summary>
    private static readonly IEqualityComparer<(string, int)> PatternGroupKeyComparer =
        new PatternGroupKeyEqualityComparer();

    private sealed class PatternGroupKeyEqualityComparer : IEqualityComparer<(string, int)>
    {
        public bool Equals((string, int) x, (string, int) y)
            => x.Item2 == y.Item2
                && string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string, int) obj)
            => HashCode.Combine(
                obj.Item1 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item1),
                obj.Item2);
    }

    /// <summary>Per-group attributes carried through the pattern clip.</summary>
    private readonly record struct PatternGroupTemplate(
        string FeatureReference, byte[] TilePng, double? ScaleMinimum, double? ScaleMaximum)
    {
        /// <summary>
        /// Widens this template's scale-visibility band to the union of it and the
        /// supplied band (a null bound means "unbounded", which dominates the union).
        /// </summary>
        public PatternGroupTemplate MergeBand(double? scaleMinimum, double? scaleMaximum)
        {
            double? mergedMinimum = ScaleMinimum is null || scaleMinimum is null
                ? null
                : Math.Max(ScaleMinimum.Value, scaleMinimum.Value);
            double? mergedMaximum = ScaleMaximum is null || scaleMaximum is null
                ? null
                : Math.Min(ScaleMaximum.Value, scaleMaximum.Value);
            return this with { ScaleMinimum = mergedMinimum, ScaleMaximum = mergedMaximum };
        }
    }

    /// <summary>
    /// Builds an NTS polygon from already-projected EPSG:3857 ring coordinates,
    /// closing rings and dropping degenerate ones (fewer than three distinct
    /// vertices) exactly as the Mapsui feature path does, so both paths clip the
    /// same set of areas.
    /// </summary>
    private static Polygon? CreatePolygon(
        IReadOnlyList<(double X, double Y)> shell,
        IReadOnlyList<IReadOnlyList<(double X, double Y)>> holes)
    {
        var shellRing = BuildLinearRing(shell);
        if (shellRing is null)
            return null;

        if (holes.Count == 0)
            return ClipGeometryFactory.CreatePolygon(shellRing);

        var holeRings = new List<LinearRing>(holes.Count);
        foreach (var hole in holes)
        {
            var ring = BuildLinearRing(hole);
            if (ring is not null)
                holeRings.Add(ring);
        }

        return holeRings.Count == 0
            ? ClipGeometryFactory.CreatePolygon(shellRing)
            : ClipGeometryFactory.CreatePolygon(shellRing, [.. holeRings]);
    }

    private static LinearRing? BuildLinearRing(IReadOnlyList<(double X, double Y)> coords)
    {
        if (coords.Count < 3)
            return null;

        var ring = new List<Coordinate>(coords.Count + 1);
        foreach (var (x, y) in coords)
            ring.Add(new Coordinate(x, y));

        // Close the ring if not already closed.
        if (ring.Count > 0 && !ring[0].Equals2D(ring[^1]))
            ring.Add(new Coordinate(ring[0].X, ring[0].Y));

        if (ring.Count < 4)
            return null;

        return ClipGeometryFactory.CreateLinearRing([.. ring]);
    }

    /// <summary>
    /// Enumerates the exterior + interior rings of every polygon in a clipped
    /// geometry (a <see cref="Polygon"/> or <see cref="MultiPolygon"/>) as
    /// EPSG:3857 coordinate tuples, dropping each ring's closing duplicate vertex
    /// to match the open-ring convention of <see cref="PatternAreaPaintOp"/>.
    /// </summary>
    private static IEnumerable<(IReadOnlyList<(double X, double Y)> Shell,
        IReadOnlyList<IReadOnlyList<(double X, double Y)>> Holes)> EnumeratePolygonRings(Geometry geometry)
    {
        for (int i = 0; i < geometry.NumGeometries; i++)
        {
            if (geometry.GetGeometryN(i) is not Polygon polygon || polygon.IsEmpty)
                continue;

            var shell = RingToTuples(polygon.ExteriorRing);
            if (shell.Count < 3)
                continue;

            var holes = new List<IReadOnlyList<(double X, double Y)>>(polygon.NumInteriorRings);
            for (int h = 0; h < polygon.NumInteriorRings; h++)
            {
                var hole = RingToTuples(polygon.GetInteriorRingN(h));
                if (hole.Count >= 3)
                    holes.Add(hole);
            }

            yield return (shell, holes);
        }
    }

    private static List<(double X, double Y)> RingToTuples(LineString ring)
    {
        var coords = ring.Coordinates;
        int count = coords.Length;
        // Drop the closing duplicate vertex (NTS rings are explicitly closed).
        if (count >= 2 && coords[0].Equals2D(coords[count - 1]))
            count--;

        var result = new List<(double X, double Y)>(count);
        for (int i = 0; i < count; i++)
            result.Add((coords[i].X, coords[i].Y));
        return result;
    }

    private IEnumerable<PaintOp> BuildPatternArea(
        AreaInstruction instruction, string patternRef, FeatureGeometry geometry)
    {
        if (PatternResolver is null)
            yield break;

        if (geometry.Coordinates.Count < 3)
            yield break;

        var tile = PatternResolver(patternRef);
        if (tile is null || tile.Length == 0)
            yield break;

        foreach (var (shell, holes) in AntimeridianGeometry.ProjectSurface(geometry.Coordinates, geometry.InteriorRings))
        {
            yield return new PatternAreaPaintOp
            {
                FeatureReference = instruction.FeatureReference,
                ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
                ScaleMaximum = instruction.ScaleMaximum,
                PatternReference = patternRef,
                WorldShell = shell,
                WorldHoles = holes,
                TilePng = tile,
            };
        }
    }

    private IEnumerable<PaintOp> BuildArea(AreaInstruction instruction, FeatureGeometry geometry)
    {
        if (instruction.FillColor is null)
            yield break;

        if (geometry.Coordinates.Count < 3)
            yield break;

        var fill = ResolveColor(instruction.FillColor);
        if (instruction.Transparency.HasValue)
        {
            byte alpha = (byte)(255 * (1.0 - instruction.Transparency.Value));
            fill = new RgbaColor(fill.R, fill.G, fill.B, alpha);
        }

        // A surface clipped at its frame's edge, a pole or the latitude limit
        // gains edges that are not part of its boundary. Stroking them drew a
        // line through data that continues in the adjacent world copy (issue
        // #773), so such a surface is filled without a stroke and its real
        // rings are outlined as polylines, which split at the frame's edge.
        var plain = AntimeridianGeometry.IsPlainSurface(geometry.Coordinates, geometry.InteriorRings);
        foreach (var (shell, holes) in AntimeridianGeometry.ProjectSurface(geometry.Coordinates, geometry.InteriorRings))
        {
            yield return new AreaPaintOp
            {
                FeatureReference = instruction.FeatureReference,
                ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
                ScaleMaximum = instruction.ScaleMaximum,
                WorldShell = shell,
                WorldHoles = holes,
                Fill = fill,
                OutlineColor = plain ? AreaOutlineColor : default,
                OutlineWidthPx = plain ? AreaOutlineWidthPx : 0.0,
            };
        }

        if (plain)
            yield break;

        foreach (var ring in geometry.InteriorRings.Prepend(geometry.Coordinates))
        {
            if (ring.Count < 3)
                continue;

            var closed = ring[0] == ring[^1] ? ring : [.. ring, ring[0]];
            foreach (var world in AntimeridianGeometry.ProjectPolyline(closed))
            {
                yield return new LinePaintOp
                {
                    FeatureReference = instruction.FeatureReference,
                    ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
                    ScaleMaximum = instruction.ScaleMaximum,
                    World = world,
                    Color = AreaOutlineColor,
                    WidthPx = AreaOutlineWidthPx,
                };
            }
        }
    }

    // Matches the legacy renderer's faint area outline.
    private static readonly RgbaColor AreaOutlineColor = new(0, 0, 0, 40);
    private const double AreaOutlineWidthPx = 0.5;

    private IEnumerable<PaintOp> BuildLine(LineInstruction instruction, FeatureGeometry? geometry)
        => BuildLine(instruction, instruction.CoordinatesOverride ?? geometry?.Coordinates);

    private IEnumerable<PaintOp> BuildLine(LineInstruction instruction, IReadOnlyList<GeoPosition>? coords)
    {
        if (coords is null || coords.Count < 2)
            yield break;

        // A named catalogue line style (S-100 Part 9) defines the pen, dashes
        // and symbols itself; the instruction's colour is only the parser's
        // carried-over default, so the style wins (#1141).
        if (instruction.LineStyleReference is { } styleName
            && !string.Equals(styleName, LineInstruction.SimpleLineStyleReference, StringComparison.Ordinal)
            && LineStyleProvider?.Invoke(styleName) is { } namedStyle)
        {
            foreach (var part in namedStyle.Components.Count > 0 ? namedStyle.Components : [namedStyle])
            {
                foreach (var op in BuildStyledLine(instruction, coords, part))
                    yield return op;
            }

            yield break;
        }

        string? colorToken = instruction.LineColor;
        double width = instruction.LineWidth;
        bool dashed = instruction.Dashes is { Count: > 0 };

        if (colorToken is null && instruction.LineStyleReference is not null && LineStyleProvider is not null)
        {
            var externalStyle = LineStyleProvider(instruction.LineStyleReference);
            if (externalStyle is not null)
            {
                colorToken = externalStyle.Color;
                if (externalStyle.Width > 0)
                    width = externalStyle.Width;
                if (externalStyle.DashPattern is { Length: > 0 })
                    dashed = true;
            }
        }

        var widthPx = width > 0 ? (width / SizeProfile.MillimetresPerPixel) : 0.0;
        widthPx = Math.Max(widthPx, 1.0);

        IReadOnlyList<float>? dashArray = null;
        double dashPhase = 0;
        bool defaultDash = false;
        if (dashed && instruction.Dashes is { Count: > 0 } dashes)
        {
            // Dash:start,length pairs within LineStyle:_simple_'s interval
            // (S-100 Part 9). With no interval, each dash is followed by a gap
            // as long as itself.
            var flat = new float[dashes.Count * 2];
            double end = 0;
            for (var i = 0; i < dashes.Count; i++)
            {
                flat[2 * i] = (float)dashes[i].Offset;
                flat[2 * i + 1] = (float)dashes[i].Length;
                end = Math.Max(end, dashes[i].Offset + dashes[i].Length);
            }

            var interval = instruction.DashIntervalLength > end ? instruction.DashIntervalLength : end * 2;
            (dashArray, dashPhase) = BuildDashArray(flat, interval, SizeProfile.MillimetresPerPixel);
        }
        else if (dashed)
        {
            defaultDash = true;
        }

        var color = ResolveColor(colorToken);
        foreach (var world in AntimeridianGeometry.ProjectPolyline(coords))
        {
            yield return new LinePaintOp
            {
                FeatureReference = instruction.FeatureReference,
                ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
                ScaleMaximum = instruction.ScaleMaximum,
                World = world,
                Color = color,
                WidthPx = widthPx,
                DashArrayPx = dashArray,
                DashPhasePx = dashPhase,
                DefaultDash = defaultDash,
            };
        }
    }

    /// <summary>
    /// Builds the strokes of one line style (a simple style, or one part of a
    /// composite): its pen, its dashes as a pattern repeating every interval,
    /// and the symbols it places along the line.
    /// </summary>
    private IEnumerable<PaintOp> BuildStyledLine(
        LineInstruction instruction, IReadOnlyList<GeoPosition> coords, LineStyle style)
    {
        var widthPx = Math.Max(style.Width / SizeProfile.MillimetresPerPixel, 1.0);
        var interval = style.IntervalLength > 0 ? style.IntervalLength : DashPatternEnd(style.DashPattern);

        var (dashArray, dashPhase) = BuildDashArray(style.DashPattern, interval, SizeProfile.MillimetresPerPixel);

        var symbols = new List<LineSymbolPlacement>(style.Symbols.Count);
        if (SymbolResolver is not null && interval > 0)
        {
            foreach (var placed in style.Symbols)
            {
                if (SymbolResolver(placed.Reference) is not { } asset)
                    continue;
                symbols.Add(new LineSymbolPlacement(
                    new ResolvedSymbol(asset.ProcessedSvg, SizeProfile.LineSymbolScale * SymbolScale, asset.PivotRelativeX, asset.PivotRelativeY),
                    placed.Position / SizeProfile.MillimetresPerPixel,
                    placed.Rotation,
                    placed.Reference));
            }
        }

        if (!style.HasPen && symbols.Count == 0)
            yield break;

        var color = ResolveColor(style.Color);
        foreach (var world in AntimeridianGeometry.ProjectPolyline(coords))
        {
            yield return new LinePaintOp
            {
                FeatureReference = instruction.FeatureReference,
                ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
                ScaleMaximum = instruction.ScaleMaximum,
                World = world,
                Color = color,
                WidthPx = widthPx,
                DashArrayPx = dashArray,
                DashPhasePx = dashPhase,
                Stroke = style.HasPen,
                Symbols = symbols,
                SymbolIntervalPx = interval / SizeProfile.MillimetresPerPixel,
            };
        }
    }

    /// <summary>The end of a line style's last dash, in millimetres: its interval when the file gives none.</summary>
    private static double DashPatternEnd(float[]? dashes)
    {
        double end = 0;
        if (dashes is null)
            return end;
        for (var i = 0; i + 1 < dashes.Length; i += 2)
            end = Math.Max(end, dashes[i] + dashes[i + 1]);
        return end;
    }

    /// <summary>
    /// Turns a line style's dashes, given as (start, length) pairs in
    /// millimetres within an interval, into an alternating on/off array in
    /// display pixels beginning with the first dash, and the phase that puts
    /// that dash at its start within the interval. Returns no array for a solid
    /// line.
    /// </summary>
    internal static (IReadOnlyList<float>? DashArray, double Phase) BuildDashArray(
        float[]? dashes, double intervalMm, double millimetresPerPixel = S100PixelSizeMm)
    {
        if (dashes is null || dashes.Length < 2 || intervalMm <= 0)
            return (null, 0);

        var pairs = new List<(double Start, double Length)>();
        for (var i = 0; i + 1 < dashes.Length; i += 2)
        {
            if (dashes[i + 1] > 0)
                pairs.Add((dashes[i], dashes[i + 1]));
        }

        if (pairs.Count == 0)
            return (null, 0);
        pairs.Sort((a, b) => a.Start.CompareTo(b.Start));

        var array = new List<float>(pairs.Count * 2);
        for (var i = 0; i < pairs.Count; i++)
        {
            var (start, length) = pairs[i];
            var nextStart = i + 1 < pairs.Count ? pairs[i + 1].Start : pairs[0].Start + intervalMm;
            var gap = Math.Max(nextStart - (start + length), 0);
            array.Add((float)Math.Max(length / millimetresPerPixel, 0.5));
            array.Add((float)Math.Max(gap / millimetresPerPixel, 0.5));
        }

        // The pattern starts at the first dash; the line starts that far
        // before it in the interval.
        var phase = (intervalMm - pairs[0].Start) % intervalMm / millimetresPerPixel;
        return (array, phase);
    }

    private PointPaintOp BuildPoint(
        PointInstruction instruction, FeatureGeometry geometry, Func<FeatureGeometry, SurfacePlacement?> placementOf)
    {
        var (world, placementArea, anchorPlacement) = ResolveAnchor(
            geometry, instruction.CoordinateOverride, instruction.LinePlacementPosition,
            instruction.AreaPlacement, forText: false, placementOf)!.Value;

        var symOffsetXpx = instruction.LocalOffsetX / SizeProfile.MillimetresPerPixel;
        var symOffsetYpx = instruction.LocalOffsetY / SizeProfile.MillimetresPerPixel;

        SymbolAsset? asset = null;
        if (!string.IsNullOrEmpty(instruction.SymbolReference) && SymbolResolver is not null)
            asset = SymbolResolver(instruction.SymbolReference);

        ResolvedSymbol? symbol = asset is { } a
            ? new ResolvedSymbol(
                a.ProcessedSvg,
                SizeProfile.PointSymbolScale * instruction.SymbolScale * SymbolScale,
                a.PivotRelativeX,
                a.PivotRelativeY)
            : null;

        return new PointPaintOp
        {
            FeatureReference = instruction.FeatureReference,
            ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
            ScaleMaximum = instruction.ScaleMaximum,
            World = world,
            PlacementArea = placementArea,
            Placement = anchorPlacement,
            Symbol = symbol,
            FallbackColor = ColorResolver.ResolveSymbolColor(instruction.SymbolReference, ResolveColor),
            FallbackScale = SizeProfile.FallbackDotScale * instruction.SymbolScale * SymbolScale,
            Rotation = instruction.Rotation,
            RotationCrs = instruction.RotationCrs,
            OffsetXpx = symOffsetXpx,
            OffsetYpx = symOffsetYpx,
        };
    }

    private TextPaintOp? BuildText(
        TextInstruction instruction, FeatureGeometry geometry, Func<FeatureGeometry, SurfacePlacement?> placementOf)
    {
        if (string.IsNullOrEmpty(instruction.Text))
            return null;

        if (ResolveAnchor(
                geometry, instruction.CoordinateOverride, instruction.LinePlacementPosition,
                instruction.AreaPlacement, forText: true, placementOf) is not { } resolved)
        {
            return null;
        }

        var (world, placementArea, anchorPlacement) = resolved;

        var foreColor = ColorResolver.ApplyTransparency(
            ResolveColor(instruction.FontColor), instruction.FontTransparency);

        RgbaColor? backColor = null;
        if (!string.IsNullOrEmpty(instruction.BackgroundColor))
        {
            var bgBase = ResolveColor(instruction.BackgroundColor);
            backColor = ColorResolver.ApplyTransparency(bgBase, instruction.BackgroundTransparency ?? 0.5);
        }

        return new TextPaintOp
        {
            FeatureReference = instruction.FeatureReference,
            ScaleMinimum = CapScaleMinimum(instruction.ScaleMinimum),
            ScaleMaximum = instruction.ScaleMaximum,
            World = world,
            PlacementArea = placementArea,
            Placement = anchorPlacement,
            Text = instruction.Text,
            FontSizePx = instruction.FontSize * SizeProfile.PixelsPerFontPoint * TextScale,
            ForeColor = foreColor,
            BackColor = backColor,
            HorizontalAlignment = instruction.HorizontalAlignment,
            VerticalAlignment = instruction.VerticalAlignment,
            OffsetXpx = (instruction.OffsetX ?? 0) / SizeProfile.MillimetresPerPixel,
            OffsetYpx = (instruction.OffsetY ?? 0) / SizeProfile.MillimetresPerPixel,
            FontWeight = instruction.FontWeight,
            FontProportion = instruction.FontProportion,
            FontSlant = instruction.FontSlant,
            HaloColor = string.IsNullOrEmpty(instruction.HaloColor) ? null : ResolveColor(instruction.HaloColor),
            HaloWidthPx = instruction.HaloWidth / SizeProfile.MillimetresPerPixel * TextScale,
            KnockoutLine = instruction.KnockoutLine,
        };
    }

    /// <summary>
    /// The anchor a point symbol or text is drawn at (S-100 Part 9 §11.4/§11.5
    /// <c>AugmentedPoint</c>, <c>LinePlacement</c> and <c>AreaPlacement</c>),
    /// the surface a live view keeps it in, and how it was chosen. Point
    /// symbols and text share it, so they land on the same spot; text has its
    /// own fallbacks on a curve or surface. Null when there is nowhere to put text.
    /// </summary>
    private static ((double X, double Y) World, PlacementArea? Area, AnchorPlacement Placement)? ResolveAnchor(
        FeatureGeometry geometry,
        GeoPosition? coordinateOverride,
        double? linePlacementPosition,
        AreaPlacementMode areaPlacement,
        bool forText,
        Func<FeatureGeometry, SurfacePlacement?> placementOf)
    {
        if (coordinateOverride is { } anchor)
            return (ProjectAnchor(anchor.Latitude, anchor.Longitude), null, new(AnchorPlacementKind.Coordinate));

        // A line placement on a curve with several parts goes on its longest
        // curve, and text on its longest curve or largest surface: the joined
        // Coordinates would put it on a gap, or at a centroid outside every
        // part (issue #643).
        int part = 0;
        var coords = geometry.Coordinates;
        if (geometry.Parts.Count > 1
            && (forText || (linePlacementPosition.HasValue && geometry.Type == GeometryType.Curve)))
        {
            part = geometry.Type == GeometryType.Surface
                ? IndexOfMax(geometry.Parts, RingArea)
                : IndexOfMax(geometry.Parts, PolylineLength);
            coords = geometry.Parts[part];
        }

        if (coords.Count == 0)
            return forText ? null : (ProjectAnchor(geometry.Coordinates[0].Latitude, geometry.Coordinates[0].Longitude), null, new(AnchorPlacementKind.Point));

        if (linePlacementPosition is { } position && coords.Count >= 2 && geometry.Type == GeometryType.Curve)
        {
            var (at, fraction, segment, t) = InterpolateAlongPolyline(coords, position);
            return (ProjectAnchor(at.Latitude, at.Longitude), null,
                new(AnchorPlacementKind.Line, part, fraction, segment, t));
        }

        if (geometry.Type == GeometryType.Surface && placementOf(geometry) is { } placement)
        {
            bool visibleParts = areaPlacement == AreaPlacementMode.VisibleParts;
            return (placement.Anchor, visibleParts ? placement.Area : null,
                new(AnchorPlacementKind.Surface, placement.Part, VisibleParts: visibleParts));
        }

        if (forText && geometry.Type == GeometryType.Surface && coords.Count >= 3)
        {
            var (lat, lon) = ComputeRingCentroid(coords);
            return (ProjectAnchor(lat, lon), null, new(AnchorPlacementKind.RingVertexMean, part));
        }

        if (forText && geometry.Type == GeometryType.Curve && coords.Count >= 2)
        {
            int middle = coords.Count / 2;
            return (ProjectAnchor(coords[middle].Latitude, coords[middle].Longitude), null,
                new(AnchorPlacementKind.CurveMiddleVertex, part, Segment: middle));
        }

        return (ProjectAnchor(coords[0].Latitude, coords[0].Longitude), null, new(AnchorPlacementKind.Point, part));
    }

    private static int IndexOfMax(IReadOnlyList<IReadOnlyList<GeoPosition>> parts, Func<IReadOnlyList<GeoPosition>, double> measure)
    {
        int best = 0;
        double bestValue = measure(parts[0]);
        for (int i = 1; i < parts.Count; i++)
        {
            var value = measure(parts[i]);
            if (value > bestValue)
            {
                best = i;
                bestValue = value;
            }
        }
        return best;
    }

    /// <summary>
    /// Where a surface's point symbols and text go (S-100 Part 9
    /// <c>AreaPlacement</c>): <see cref="Anchor"/>, a representative point
    /// inside its largest part (<see cref="Part"/>, an index into
    /// <c>FeatureGeometry.Parts</c>), and <see cref="Area"/>, the whole surface
    /// for keeping them in view.
    /// </summary>
    private sealed record SurfacePlacement((double X, double Y) Anchor, PlacementArea Area, int Part);

    private static SurfacePlacement? PlaceOnSurface(FeatureGeometry geometry)
    {
        var polygons = new List<Polygon>();
        var partOf = new List<int>();
        void Add(IReadOnlyList<GeoPosition> shell, IReadOnlyList<IReadOnlyList<GeoPosition>> holes, int part)
        {
            if (shell.Count < 3)
                return;
            foreach (var (worldShell, worldHoles) in AntimeridianGeometry.ProjectSurface(shell, holes))
            {
                if (CreatePolygon(worldShell, worldHoles) is { IsEmpty: false } polygon)
                {
                    polygons.Add(polygon);
                    partOf.Add(part);
                }
            }
        }

        if (geometry.Parts.Count > 1)
        {
            for (int i = 0; i < geometry.Parts.Count; i++)
                Add(geometry.Parts[i], i < geometry.PartInteriorRings.Count ? geometry.PartInteriorRings[i] : [], i);
        }
        else
        {
            Add(geometry.Coordinates, geometry.InteriorRings, 0);
        }

        if (polygons.Count == 0)
            return null;

        int largest = 0;
        for (int i = 1; i < polygons.Count; i++)
        {
            if (polygons[i].Area > polygons[largest].Area)
                largest = i;
        }
        Geometry area = polygons.Count == 1 ? polygons[0] : ClipGeometryFactory.CreateMultiPolygon([.. polygons]);
        return new SurfacePlacement(
            PlacementArea.RepresentativePoint(polygons[largest]), new PlacementArea(area), partOf[largest]);
    }

    // A point or label anchor poleward of the Web-Mercator limit (e.g. the
    // centroid of an Arctic ice area) is pinned to the limit, so it still
    // draws at the top of the world and does not stretch a fitted extent.
    private static (double X, double Y) ProjectAnchor(double lat, double lon) =>
        WebMercator.FromLonLat(lon, Math.Clamp(lat, -WebMercator.MaxLatitude, WebMercator.MaxLatitude));

    // The parts of a multi-part curve or surface, each as a geometry of its
    // own (a surface part with its own holes).
    private static IEnumerable<FeatureGeometry> PartGeometries(FeatureGeometry geometry)
    {
        for (int i = 0; i < geometry.Parts.Count; i++)
        {
            yield return new FeatureGeometry
            {
                Type = geometry.Type,
                Coordinates = geometry.Parts[i],
                InteriorRings = i < geometry.PartInteriorRings.Count ? geometry.PartInteriorRings[i] : [],
            };
        }
    }

    // Planar area of a ring in square degrees, scaled by the cosine of
    // latitude; enough to rank a feature's parts.
    private static double RingArea(IReadOnlyList<GeoPosition> ring)
    {
        double twice = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var k = Math.Cos(ring[i].Latitude * Math.PI / 180.0);
            twice += (ring[j].Longitude * k) * ring[i].Latitude - (ring[i].Longitude * k) * ring[j].Latitude;
        }
        return Math.Abs(twice) / 2;
    }

    // Planar length in degrees, scaled by the cosine of latitude; enough to
    // rank a feature's parts.
    private static double PolylineLength(IReadOnlyList<GeoPosition> coords)
    {
        double length = 0;
        for (int i = 1; i < coords.Count; i++)
        {
            var k = Math.Cos(coords[i].Latitude * Math.PI / 180.0);
            var dLat = coords[i].Latitude - coords[i - 1].Latitude;
            var dLon = (coords[i].Longitude - coords[i - 1].Longitude) * k;
            length += Math.Sqrt(dLat * dLat + dLon * dLon);
        }
        return length;
    }

    // The point a fraction of the way along a polyline, measured in plain
    // latitude/longitude degrees, with the fraction used (clamped to 0–1), the
    // index of the vertex starting the segment it lands on and how far along
    // that segment it is.
    private static (GeoPosition At, double Fraction, int Segment, double SegmentPosition) InterpolateAlongPolyline(
        IReadOnlyList<GeoPosition> coords, double fraction)
    {
        fraction = Math.Clamp(fraction, 0.0, 1.0);
        if (coords.Count < 2)
            return (coords[0], fraction, 0, 0);

        double totalLength = 0;
        for (int i = 1; i < coords.Count; i++)
        {
            double dLat = coords[i].Latitude - coords[i - 1].Latitude;
            double dLon = coords[i].Longitude - coords[i - 1].Longitude;
            totalLength += Math.Sqrt(dLat * dLat + dLon * dLon);
        }

        if (totalLength <= 0)
            return (coords[0], fraction, 0, 0);

        double targetLength = totalLength * fraction;
        double accumulated = 0;

        for (int i = 1; i < coords.Count; i++)
        {
            double dLat = coords[i].Latitude - coords[i - 1].Latitude;
            double dLon = coords[i].Longitude - coords[i - 1].Longitude;
            double segmentLength = Math.Sqrt(dLat * dLat + dLon * dLon);

            if (accumulated + segmentLength >= targetLength)
            {
                double t = segmentLength > 0 ? (targetLength - accumulated) / segmentLength : 0;
                return (new GeoPosition(
                    coords[i - 1].Latitude + t * dLat,
                    coords[i - 1].Longitude + t * dLon), fraction, i - 1, t);
            }

            accumulated += segmentLength;
        }

        return (coords[^1], fraction, coords.Count - 2, 1);
    }

    private static GeoPosition ComputeRingCentroid(
        IReadOnlyList<GeoPosition> ring)
    {
        int count = ring.Count;
        if (count >= 2 && ring[0] == ring[count - 1])
            count--;
        double sumLat = 0, sumLon = 0;
        for (int i = 0; i < count; i++)
        {
            sumLat += ring[i].Latitude;
            sumLon += ring[i].Longitude;
        }
        return new GeoPosition(sumLat / count, sumLon / count);
    }
}
