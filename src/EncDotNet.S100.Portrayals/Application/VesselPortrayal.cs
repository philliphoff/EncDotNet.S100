using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// The code-defined portrayal of a vessel: own-ship or an AIS target. It
/// draws, as S-100 Part 9 drawing instructions:
/// <list type="bullet">
/// <item><description>a course vector with an arrowhead: the vessel's
/// <c>predictedPath</c>, or a straight line along its course, as far as it
/// goes in <see cref="VesselPortrayalOptions.CourseVectorLength"/>, with a tick
/// across it every <see cref="VesselPortrayalOptions.CourseVectorTickInterval"/>;</description></item>
/// <item><description>the past tracks <see cref="VesselPortrayalOptions.PastTracks"/> asks for;</description></item>
/// <item><description>when the feature carries
/// <see cref="DynamicFeature.VesselGeometry"/>, the true-scale outline and a
/// consistent common reference point (CCRP) cross, on a halo, while the hull is at least
/// <see cref="MinVesselPixels"/> long on screen, and a disc further out;</description></item>
/// <item><description>a disc when it has no geometry;</description></item>
/// <item><description>for a vessel with a close approach alert, a ring, a label
/// with its name and the predicted distance and time, and a labelled line
/// between the two vessels' predicted positions;</description></item>
/// <item><description>for a vessel <see cref="VesselPortrayalOptions.Approaches"/>
/// says is in a close approach with another vessel, a ring, its name and a
/// labelled line between the two vessels' predicted positions, in grey when
/// it's subdued;</description></item>
/// <item><description>for a vessel <see cref="VesselPortrayalOptions.Marks"/>
/// marks, a ring in the mark's colour and its label after the vessel's
/// name.</description></item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// The vector and the outline are solid while the vessel's reports keep
/// coming, even though a live position is carried forward from the last one.
/// They're dashed when the position is an estimate: the vessel has gone silent
/// (its <c>lifecycleState</c> is <c>Coasting</c> or <c>Lost</c>), or the map's
/// time is ahead of now (<c>isPrediction</c>).
/// </para>
/// <para>
/// A course vector is never shortened: its end is where the vessel will be
/// after the chosen time, so vectors can be compared. A fast craft's
/// 30-minute vector can therefore be over 20 NM long.
/// </para>
/// <para>
/// An alert doesn't change the vessel's own colour, which shows its type.
/// Its labels declutter like any others, the vessel with the least time left
/// first, and the ring always shows.
/// </para>
/// <para>
/// The course vector, arrowhead and outline are augmented geometry (S-100
/// Part 9 §11.5), so they draw and pick as the vessel's own feature. The
/// outline is drawn as a line, as IHO S-52 draws a true-scale vessel outline.
/// </para>
/// <para>
/// The hull and the disc switch at a scale denominator set by the vessel's
/// length: the outline shows where a pixel (0.28 mm) covers at most
/// <c>length / 22</c> metres, so the switch is the same at every latitude.
/// </para>
/// <para>
/// Each vessel class has its own pair of palette tokens, <c>VSL{class}</c>
/// for the stroke and <c>VSL{class}F</c> for the fill, and its own symbols:
/// <c>VSLDISC_{class}</c>, <c>VSLARRW_{class}</c>, <c>VSLCCRP_{class}</c> and
/// <c>VSLTICK_{class}</c>, the time tick on the course vector.
/// Alerts use <c>VSLALERT</c>, or <c>VSLOTHER</c> for a subdued approach,
/// on a <c>VSLALERTH</c> halo. A mark uses
/// <c>VSLMK{colour}</c> and the symbol <c>VSLMARK_{colour}</c>, with
/// <c>{colour}</c> the upper-case <see cref="VesselMarkColour"/> name.
/// </para>
/// <para>
/// Own-ship is orange, the Day value of the S-52 orange tokens (<c>NINFO</c>,
/// <c>APLRT</c>: sRGB 227 128 57 in the S-101 portrayal catalogue colour
/// profile), so it doesn't read as one more blue on the depth areas. (S-52
/// itself draws own ship in <c>SHIPS</c>, black by day.) AIS targets keep
/// their class colours. Its outline and
/// disc are drawn on a <c>VSLOWNH</c> halo: white by day, near-black at dusk
/// and night, like the alert halo.
/// </para>
/// <para>
/// A portrayal is immutable. <see cref="With"/> returns one with other options.
/// </para>
/// </remarks>
public sealed class VesselPortrayal : IDynamicFeaturePortrayal
{
    /// <summary>The shortest on-screen hull length, in pixels, that draws the outline rather than the disc.</summary>
    public const double MinVesselPixels = 22.0;

    /// <summary>The shortest on-screen radius, in pixels, at which own-ship's horizontal accuracy ring is drawn.</summary>
    public const double MinAccuracyRingPixels = 6.0;

    /// <summary>The class of own-ship.</summary>
    public const string OwnShipClass = "OWN";

    /// <summary>The prefix of an AIS target's <see cref="DynamicFeature.Kind"/> (<c>vessel.ais.{class}</c>).</summary>
    public const string AisKindPrefix = "vessel.ais.";

    // S-100 display pixel and the nominal pixel the scale denominator is reckoned in.
    private const double DisplayPixelMillimetres = 0.32;
    private const double ScalePixelMetres = 0.00028;
    private const int AccuracyRingSegments = 48;

    private const string AlertToken = "VSLALERT";
    private const string OwnShipHaloToken = "VSLOWNH";
    private const string OwnShipAccuracyToken = "VSLOWNACC";
    private const string OwnShipStaleStrokeToken = "VSLOWNST";
    private const string OwnShipStaleFillToken = "VSLOWNSTF";
    private const string OwnShipStaleDiscSymbol = "VSLDISC_OWN_STALE";
    private const string OwnShipStaleArrowSymbol = "VSLARRW_OWN_STALE";
    private const string OwnShipStaleCcrpSymbol = "VSLCCRP_OWN_STALE";
    private const string AlertHaloToken = "VSLALERTH";
    private const string AlertRingSymbol = "VSLRING";
    private const string PredictedPositionSymbol = "VSLPRED";
    private const string SubduedToken = "VSLOTHER";
    private const string SubduedRingSymbol = "VSLRING_OTHER";
    private const string SubduedPositionSymbol = "VSLPRED_OTHER";
    private const string SilentStrokeToken = "VSLSILENT";
    private const string SilentFillToken = "VSLSILENTF";
    private const string SilentDiscSymbol = "VSLDISC_SILENT";
    private const string SilentCcrpSymbol = "VSLCCRP_SILENT";
    private const string DimStrokeToken = "VSLDIM";
    private const string DimFillToken = "VSLDIMF";
    private const string DimDiscSymbol = "VSLDISC_DIM";
    private const string DimArrowSymbol = "VSLARRW_DIM";
    private const string DimCcrpSymbol = "VSLCCRP_DIM";
    private const string MarkTokenPrefix = "VSLMK";
    private const string MarkSymbolPrefix = "VSLMARK_";
    private const string TickSymbolPrefix = "VSLTICK_";
    private const string OwnShipStaleTickSymbol = "VSLTICK_OWN_STALE";

    // Line widths, in display pixels: a full-strength vessel, then a dimmed one.
    private const double OutlinePixels = 2.0;
    private const double DimOutlinePixels = 1.3;
    private const double OutlineHaloPixels = 4.0;
    private const double VectorPixels = 2.0;
    private const double DimVectorPixels = 1.0;
    private const int MaxVectorTicks = 10;
    private const double MinTickSpacingPixels = 8.0;
    private static readonly int[] TickMinutes = [1, 2, 5, 10, 15, 30, 60];

    private const int MarkLabelPriority = 3;
    private const int LinkLabelPriority = 3;
    private const int AlertLabelPriority = 4;
    private const double MaxLabelMinutes = 60;
    private const double MetresPerNauticalMile = 1852.0;

    private static readonly IReadOnlyDictionary<string, (string Stroke, string Fill)> ClassColours =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            // The S-52 orange (Day NINFO / APLRT, 227 128 57) with a lighter fill.
            [OwnShipClass] = ("#E38039", "#F4BF94"),
            ["DEF"] = ("#00A040", "#66CC88"),
            ["TNK"] = ("#CC3333", "#E69999"),
            ["PAS"] = ("#008080", "#66C2C2"),
            ["HSC"] = ("#8033CC", "#C299E6"),
            ["UNK"] = ("#666666", "#B3B3B3"),
        };

    // Day, then a lighter tone for the dark Dusk and Night charts.
    private static readonly IReadOnlyDictionary<VesselMarkColour, (string Day, string Dark)> MarkColours =
        new Dictionary<VesselMarkColour, (string, string)>
        {
            [VesselMarkColour.Teal] = ("#0F766E", "#2DD4BF"),
            [VesselMarkColour.Violet] = ("#7C3AED", "#A78BFA"),
            [VesselMarkColour.Blue] = ("#1D4ED8", "#60A5FA"),
            [VesselMarkColour.Slate] = ("#475569", "#94A3B8"),
            [VesselMarkColour.Olive] = ("#4D7C0F", "#A3E635"),
            [VesselMarkColour.Sky] = ("#0369A1", "#38BDF8"),
        };

    private static readonly Func<string, string?> Symbols = ResolveSymbol;

    private static readonly TextInstructionStyle NameStyle = new()
    {
        FontSize = 11,
        FontColor = AlertToken,
        FontWeight = TextFontWeight.Bold,
        HaloColor = AlertHaloToken,
        HaloWidth = 0.5,
        HorizontalAlignment = TextHorizontalAlignment.Start,
        VerticalAlignment = TextVerticalAlignment.Bottom,
        OffsetX = 4.8,
    };

    private static readonly TextInstructionStyle ApproachStyle = NameStyle with
    {
        VerticalAlignment = TextVerticalAlignment.Top,
    };

    private static readonly TextInstructionStyle MarkStyle = NameStyle with
    {
        FontWeight = TextFontWeight.Medium,
    };

    private static readonly TextInstructionStyle SilentStyle = MarkStyle with
    {
        FontSize = 10,
        FontColor = SilentStrokeToken,
    };

    private static readonly TextInstructionStyle LinkStyle = NameStyle with
    {
        FontSize = 10,
        VerticalAlignment = TextVerticalAlignment.Center,
        OffsetX = 1.6,
    };

    private readonly Func<DynamicFeature, string?> _classOf;
    private readonly InstructionBuilder _trail = new() { DrawingPriority = 0 };
    private readonly InstructionBuilder _vector = new() { DrawingPriority = 1 };
    private readonly InstructionBuilder _vessel = new() { DrawingPriority = 2 };

    private VesselPortrayal(Func<DynamicFeature, string?> classOf, VesselPortrayalOptions options)
    {
        _classOf = classOf;
        Options = options;
    }

    /// <summary>
    /// The own-ship portrayal: any point feature, drawn in orange on a halo.
    /// </summary>
    public static VesselPortrayal OwnShip { get; } = new(_ => OwnShipClass, new());

    /// <summary>
    /// The AIS target portrayal: point features whose kind starts with
    /// <see cref="AisKindPrefix"/>, coloured by ship type class (tankers red,
    /// passenger teal, high-speed craft purple, unknown grey, every other
    /// class green).
    /// </summary>
    public static VesselPortrayal Ais { get; } = new(AisClassOf, new());

    /// <summary>The colours of every vessel class's stroke and fill tokens.</summary>
    public static ApplicationPalette VesselPalette { get; } = BuildPalette();

    /// <inheritdoc />
    public ApplicationPalette Palette => VesselPalette;

    /// <inheritdoc />
    public Func<string, string?> SymbolProvider => Symbols;

    /// <summary>What this portrayal draws besides the vessels.</summary>
    public VesselPortrayalOptions Options { get; }

    /// <summary>The same portrayal with other options.</summary>
    /// <param name="options">The options.</param>
    public VesselPortrayal With(VesselPortrayalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new VesselPortrayal(_classOf, options);
    }

    /// <inheritdoc />
    public bool CanPortray(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return feature.GeometryType == GeometryType.Point
            && feature.Coordinates.Count > 0
            && _classOf(feature) is not null;
    }

    /// <inheritdoc />
    public IReadOnlyList<DrawingInstruction> Portray(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (!CanPortray(feature) || _classOf(feature) is not { } cls)
            return [];

        var isOwnShip = cls == OwnShipClass;
        var isAlerting = Flag(feature, "isDangerous");
        var approaches = Options.Approaches?.Invoke(feature) ?? [];
        var hasAlert = isAlerting || approaches.Any(e => !e.IsSubdued);
        var isStale = isOwnShip && Flag(feature, "isStale");
        var isSilent = !isOwnShip && IsSilent(feature);
        var isDimmed = !isOwnShip && !hasAlert && Options.Emphasize is { } emphasize && !emphasize(feature);
        var isEstimated = isSilent || IsEstimated(feature) || isStale;
        var (stroke, discSymbol, arrowSymbol, ccrpSymbol) = (isStale, isSilent, isDimmed) switch
        {
            (true, _, _) => (OwnShipStaleStrokeToken, OwnShipStaleDiscSymbol, OwnShipStaleArrowSymbol, OwnShipStaleCcrpSymbol),
            (_, true, _) => (SilentStrokeToken, SilentDiscSymbol, DimArrowSymbol, SilentCcrpSymbol),
            (_, _, true) => (DimStrokeToken, DimDiscSymbol, DimArrowSymbol, DimCcrpSymbol),
            _ => ("VSL" + cls, "VSLDISC_" + cls, "VSLARRW_" + cls, "VSLCCRP_" + cls),
        };
        var tickSymbol = isStale ? OwnShipStaleTickSymbol : TickSymbolPrefix + cls;
        var position = feature.Coordinates[0];
        var heading = (feature.Motion?.Heading ?? feature.Motion?.CourseOverGround)?.TotalDegrees;
        var instructions = new List<DrawingInstruction>(8);

        if (isOwnShip
            && Number(feature, "horizontalAccuracyMetres") is { } accuracyMetres
            && accuracyMetres > 0.0)
        {
            var accuracyScale = accuracyMetres / MinAccuracyRingPixels / ScalePixelMetres;
            var ringBuilder = _trail with { ScaleMinimum = accuracyScale };
            var ringColor = isStale ? OwnShipStaleStrokeToken : OwnShipAccuracyToken;
            instructions.Add(ringBuilder.Path(
                feature.Id,
                Circle(position, accuracyMetres, AccuracyRingSegments),
                ringColor,
                1.0 * DisplayPixelMillimetres,
                dashLength: isStale ? 1.2 : 0.0,
                gapLength: isStale ? 1.0 : 0.0));
        }

        if (DrawsPastTrack(feature, isAlerting)
            && feature.Attributes.TryGetValue("trackSegments", out var segmentsObj)
            && segmentsObj is IReadOnlyList<IReadOnlyList<GeoPosition>> segments)
        {
            foreach (var segment in segments)
            {
                if (segment.Count >= 2)
                {
                    instructions.Add(_trail.Path(
                        feature.Id,
                        segment,
                        stroke,
                        1.0 * DisplayPixelMillimetres,
                        dashLength: 0.9,
                        gapLength: 0.9));
                }
            }
        }

        var dashLength = isEstimated ? 1.4 : 0.0;
        var gapLength = isEstimated ? 1.0 : 0.0;
        var selectedApproach = isSilent ? null : approaches.FirstOrDefault(e => e.IsSelected);
        IReadOnlyList<GeoPosition> vector = isSilent
            ? []
            : selectedApproach is not null
                ? [position, selectedApproach.PredictedPosition]
                : CourseVector(feature);
        if (vector.Count >= 2)
        {
            var bearing = InitialBearingDegrees(vector[^2], vector[^1]);
            var vectorWidth = (isDimmed ? DimVectorPixels : VectorPixels) * DisplayPixelMillimetres;
            instructions.Add(_vector.Path(feature.Id, vector, stroke, vectorWidth, dashLength, gapLength));
            if (!isDimmed)
            {
                // Time ticks only on a course vector: an approach line ends at another time.
                if (selectedApproach is null)
                    AddVectorTicks(instructions, feature.Id, vector, tickSymbol);
                instructions.Add(_vector.PointAt(feature.Id, arrowSymbol, vector[^1], bearing, SymbolRotationCrs.Geographic));
            }
        }

        if (isAlerting)
            AddAlert(instructions, feature, vector, stroke);
        if (approaches.Count > 0)
            AddApproaches(instructions, feature, approaches, isAlerting);
        if (!isDimmed)
        {
            var mark = Options.Marks?.Invoke(feature);
            if (isSilent)
            {
                AddSilentMarkAndLabel(instructions, feature, mark, hasName: isAlerting || approaches.Count > 0);
            }
            else if (mark is not null)
            {
                AddMark(instructions, feature, mark, hasName: isAlerting || approaches.Count > 0);
            }
        }

        if (feature.VesselGeometry is { LengthMetres: > 0, BeamMetres: > 0 } geometry)
        {
            var hullScale = geometry.LengthMetres / MinVesselPixels / ScalePixelMetres;
            var hull = _vessel with { ScaleMinimum = hullScale };
            var outline = geometry.Outline(position, heading ?? 0.0);
            // A halo under the outline keeps it clear of the depth areas; a dimmed vessel stays quiet.
            if (!isDimmed)
            {
                var halo = isOwnShip ? OwnShipHaloToken : AlertHaloToken;
                instructions.Add(hull.Path(feature.Id, outline, halo, OutlineHaloPixels * DisplayPixelMillimetres, dashLength, gapLength));
            }
            instructions.Add(hull.Path(feature.Id, outline, stroke, (isDimmed ? DimOutlinePixels : OutlinePixels) * DisplayPixelMillimetres, dashLength, gapLength));
            instructions.Add(hull.Point(feature.Id, ccrpSymbol, heading ?? 0.0, SymbolRotationCrs.Geographic));
            instructions.Add((_vessel with { ScaleMaximum = hullScale }).Point(feature.Id, discSymbol));
        }
        else
        {
            instructions.Add(_vessel.Point(feature.Id, discSymbol));
        }

        return instructions;
    }

    private bool DrawsPastTrack(DynamicFeature feature, bool isAlerting) => Options.PastTracks switch
    {
        VesselPastTracks.All => true,
        VesselPastTracks.SelectedAndAlerts => isAlerting
            || feature.Id == Options.SelectedFeatureId
            || (Options.ExtraTrackFeatureIds is { } extra && extra.Contains(feature.Id)),
        _ => false,
    };

    // The predicted path when the source gives one (it can curve), else a
    // straight line along the course; empty when there is none to draw.
    private IReadOnlyList<GeoPosition> CourseVector(DynamicFeature feature)
    {
        if (Options.CourseVectorLength <= TimeSpan.Zero)
            return [];
        if (feature.Attributes.TryGetValue("predictedPath", out var pathObj)
            && pathObj is IReadOnlyList<GeoPosition> { Count: >= 2 } predictedPath)
        {
            return predictedPath;
        }

        var metresPerSecond = feature.Motion?.SpeedOverGround?.TotalMetresPerSecond ?? 0.0;
        if ((feature.Motion?.CourseOverGround ?? feature.Motion?.Heading) is not { } course
            || !(metresPerSecond > 0.0)
            || Flag(feature, "isStationary"))
        {
            return [];
        }

        var position = feature.Coordinates[0];
        return [position, Destination(position, course.TotalDegrees, metresPerSecond * Options.CourseVectorLength.TotalSeconds)];
    }

    // A tick across the vector at each whole interval of time along it, as
    // ECDIS time marks on a vector (IEC 62388), so the vessel's position after
    // a minute, two, ... reads off it. A predicted path is taken to cover
    // CourseVectorLength at an even speed.
    private void AddVectorTicks(
        List<DrawingInstruction> instructions, string featureId, IReadOnlyList<GeoPosition> vector, string tickSymbol)
    {
        if (TickInterval(Options.CourseVectorTickInterval, Options.CourseVectorLength) is not { } interval)
            return;

        var lengths = new double[vector.Count - 1];
        var total = 0.0;
        for (var i = 0; i < lengths.Length; i++)
        {
            lengths[i] = ApproximateMetres(vector[i], vector[i + 1]);
            total += lengths[i];
        }

        if (!(total > 0.0))
            return;

        // Ticks closer than MinTickSpacingPixels on screen would smear into the
        // vector, so they show only at scales where they're at least that far apart.
        var seconds = Options.CourseVectorLength.TotalSeconds;
        var spacingMetres = total * interval.TotalSeconds / seconds;
        var ticks = _vector with { ScaleMinimum = spacingMetres / MinTickSpacingPixels / ScalePixelMetres };
        var segment = 0;
        var segmentStart = 0.0;
        for (var k = 1; k * interval.TotalSeconds < seconds - 1e-6; k++)
        {
            var along = total * (k * interval.TotalSeconds / seconds);
            while (segment < lengths.Length - 1 && segmentStart + lengths[segment] < along)
            {
                segmentStart += lengths[segment];
                segment++;
            }

            var (from, to) = (vector[segment], vector[segment + 1]);
            var t = lengths[segment] > 0.0 ? Math.Clamp((along - segmentStart) / lengths[segment], 0.0, 1.0) : 0.0;
            var at = new GeoPosition(
                from.Latitude + (to.Latitude - from.Latitude) * t,
                from.Longitude + (Math.IEEERemainder(to.Longitude - from.Longitude, 360.0) * t));
            instructions.Add(ticks.PointAt(featureId, tickSymbol, at, InitialBearingDegrees(from, to), SymbolRotationCrs.Geographic));
        }
    }

    // The tick interval: the one asked for, or the shortest of 1, 2, 5, 10,
    // 15, 30 and 60 minutes that puts at most MaxVectorTicks on the vector;
    // null when none are drawn.
    private static TimeSpan? TickInterval(TimeSpan? asked, TimeSpan vectorLength)
    {
        if (vectorLength <= TimeSpan.Zero)
            return null;
        if (asked is { } interval)
            return interval > TimeSpan.Zero && vectorLength / interval <= 100 ? interval : null;
        foreach (var minutes in TickMinutes)
        {
            if (vectorLength.TotalMinutes / minutes <= MaxVectorTicks)
                return TimeSpan.FromMinutes(minutes);
        }

        return null;
    }

    private static double ApproximateMetres(GeoPosition a, GeoPosition b)
    {
        const double metresPerDegree = 111_320.0;
        var north = (b.Latitude - a.Latitude) * metresPerDegree;
        var east = Math.IEEERemainder(b.Longitude - a.Longitude, 360.0) * metresPerDegree
            * Math.Cos((a.Latitude + b.Latitude) * Math.PI / 360.0);
        return Math.Sqrt(north * north + east * east);
    }

    private void AddAlert(
        List<DrawingInstruction> instructions, DynamicFeature feature, IReadOnlyList<GeoPosition> vector, string stroke)
    {
        var text = Options.AlertText;
        var seconds = Number(feature, "tcpaSeconds");
        var miles = Number(feature, "cpaMetres") / MetresPerNauticalMile;
        if (feature.Attributes.TryGetValue("cpaReferencePosition", out var referenceObj) && referenceObj is GeoPosition reference
            && feature.Attributes.TryGetValue("cpaTargetPosition", out var targetObj) && targetObj is GeoPosition target)
        {
            if (vector.Count >= 2 && seconds > Options.CourseVectorLength.TotalSeconds)
            {
                // On from the vector to where the vessel is predicted to be.
                instructions.Add(_vector.Path(
                    feature.Id, [vector[^1], target], stroke, 1.0 * DisplayPixelMillimetres, dashLength: 0.4, gapLength: 1.0));
            }

            instructions.Add(_vector.Path(
                feature.Id, [reference, target], AlertToken, 1.5 * DisplayPixelMillimetres, dashLength: 1.2, gapLength: 1.0));
            instructions.Add(_vector.PointAt(feature.Id, PredictedPositionSymbol, reference));
            instructions.Add(_vector.PointAt(feature.Id, PredictedPositionSymbol, target));
            if (miles is { } length)
            {
                instructions.Add((_vessel with { DrawingPriority = LinkLabelPriority }).TextAt(
                    feature.Id, string.Format(text.FormatProvider, text.LinkFormat, length), Middle(reference, target), LinkStyle));
            }
        }

        instructions.Add(_vessel.Point(feature.Id, AlertRingSymbol));

        // Of two labels that collide the higher priority stays: the vessel with less time left.
        var minutes = Math.Clamp((seconds ?? 0.0) / 60.0, 0.0, MaxLabelMinutes);
        var labels = _vessel with { DrawingPriority = AlertLabelPriority + (int)(MaxLabelMinutes - minutes) };
        if (NameOf(feature) is { } name)
            instructions.Add(labels.Text(feature.Id, name, NameStyle));
        if (Flag(feature, "isApproaching") && seconds is >= 0.0 && miles is { } distance)
        {
            var approach = seconds < 60.0
                ? string.Format(text.FormatProvider, text.ApproachNowFormat, distance)
                : string.Format(text.FormatProvider, text.ApproachFormat, distance, Math.Floor(seconds.Value / 60.0));
            instructions.Add(labels.Text(feature.Id, approach, ApproachStyle));
        }
    }

    // Close approaches with other vessels. The vessel has one ring and one
    // name however many it's in, in the alert colour when any isn't subdued;
    // an alert with own ship has drawn both already.
    private void AddApproaches(
        List<DrawingInstruction> instructions, DynamicFeature feature, IReadOnlyList<VesselApproach> approaches, bool isAlerting)
    {
        foreach (var approach in approaches)
        {
            if (approach.LinkLabel is not { } label)
                continue;
            var (token, symbol) = approach.IsSubdued
                ? (SubduedToken, SubduedPositionSymbol)
                : (AlertToken, PredictedPositionSymbol);
            var (here, there) = (approach.PredictedPosition, approach.OtherPredictedPosition);
            instructions.Add(_vector.Path(
                feature.Id, [here, there], token, 1.5 * DisplayPixelMillimetres, dashLength: 1.2, gapLength: 1.0));
            instructions.Add(_vector.PointAt(feature.Id, symbol, here));
            instructions.Add(_vector.PointAt(feature.Id, symbol, there));
            instructions.Add((_vessel with { DrawingPriority = LinkLabelPriority }).TextAt(
                feature.Id, label, Middle(here, there), LinkStyle with { FontColor = token }));
        }

        if (isAlerting)
            return;
        var isSubdued = approaches.All(e => e.IsSubdued);
        instructions.Add(_vessel.Point(feature.Id, isSubdued ? SubduedRingSymbol : AlertRingSymbol));
        if (NameOf(feature) is { } name)
        {
            instructions.Add((_vessel with { DrawingPriority = isSubdued ? MarkLabelPriority : AlertLabelPriority }).Text(
                feature.Id, name, NameStyle with { FontColor = isSubdued ? SubduedToken : AlertToken }));
        }
    }

    private static GeoPosition Middle(GeoPosition a, GeoPosition b) => new(
        (a.Latitude + b.Latitude) / 2.0,
        a.Longitude + (Math.IEEERemainder(b.Longitude - a.Longitude, 360.0) / 2.0));

    // The ring goes under the vessel. Beside an alert's name the label goes
    // on the other side, so the two don't collide.
    private void AddMark(List<DrawingInstruction> instructions, DynamicFeature feature, VesselMark mark, bool hasName)
    {
        var name = Name(mark.Colour);
        instructions.Add(_vessel.Point(feature.Id, MarkSymbolPrefix + name));
        if (string.IsNullOrWhiteSpace(mark.Label))
            return;
        var style = MarkStyle with { FontColor = MarkTokenPrefix + name };
        var labels = _vessel with { DrawingPriority = MarkLabelPriority };
        if (hasName)
        {
            instructions.Add(labels.Text(feature.Id, mark.Label, style with
            {
                HorizontalAlignment = TextHorizontalAlignment.End,
                VerticalAlignment = TextVerticalAlignment.Center,
                OffsetX = -4.8,
            }));
        }
        else
        {
            var text = NameOf(feature) is { } vesselName ? vesselName + "  " + mark.Label : mark.Label;
            instructions.Add(labels.Text(feature.Id, text, style));
        }
    }

    private void AddSilentMarkAndLabel(
        List<DrawingInstruction> instructions,
        DynamicFeature feature,
        VesselMark? mark,
        bool hasName)
    {
        if (mark is not null)
        {
            instructions.Add(_vessel.Point(feature.Id, MarkSymbolPrefix + Name(mark.Colour)));
        }

        if (hasName)
            return;

        var name = NameOf(feature);
        var age = FormatSilentAge(feature);
        var label = (name, mark?.Label, age) switch
        {
            ({ } n, { Length: > 0 } m, { } a) => $"{n}  {m} ({a})",
            ({ } n, { Length: > 0 } m, null) => $"{n}  {m}",
            ({ } n, _, { } a) => $"{n} ({a})",
            ({ } n, _, null) => n,
            (null, { Length: > 0 } m, { } a) => $"{m} ({a})",
            (null, { Length: > 0 } m, null) => m,
            _ => age,
        };

        if (!string.IsNullOrWhiteSpace(label))
        {
            var labels = _vessel with { DrawingPriority = MarkLabelPriority };
            instructions.Add(labels.Text(feature.Id, label, SilentStyle));
        }
    }

    private string? FormatSilentAge(DynamicFeature feature)
    {
        if (feature.Attributes.TryGetValue("silentAge", out var ageObj)
            && ageObj is string ageText
            && !string.IsNullOrWhiteSpace(ageText))
        {
            return ageText.Trim();
        }

        DateTimeOffset? observed = null;
        if (feature.Attributes.TryGetValue("lastUpdated", out var attrObj)
            && attrObj is DateTimeOffset attrTime
            && attrTime > DateTimeOffset.UnixEpoch)
        {
            observed = attrTime;
        }
        else if (feature.LastUpdated > DateTimeOffset.UnixEpoch)
        {
            observed = feature.LastUpdated;
        }

        if (observed is not { } then)
            return null;

        var age = Options.Time.GetUtcNow() - then;
        if (age < TimeSpan.Zero || age >= TimeSpan.FromDays(365))
            return then.UtcDateTime.ToString("HH:mm'Z'", CultureInfo.InvariantCulture);
        if (age.TotalMinutes < 1)
            return Options.AlertText.AgeUnderMinute;
        if (age.TotalHours < 1)
            return string.Format(Options.AlertText.FormatProvider, Options.AlertText.AgeMinutesFormat, (int)Math.Floor(age.TotalMinutes));
        if (age.TotalDays < 1)
            return string.Format(Options.AlertText.FormatProvider, Options.AlertText.AgeHoursFormat, (int)Math.Floor(age.TotalHours));
        return string.Format(Options.AlertText.FormatProvider, Options.AlertText.AgeDaysFormat, (int)Math.Floor(age.TotalDays));
    }

    private static bool IsSilent(DynamicFeature feature) =>
        feature.Attributes.TryGetValue("lifecycleState", out var stateObj)
        && stateObj is not null
        && string.Equals(stateObj.ToString(), "Silent", StringComparison.OrdinalIgnoreCase);

    /// <summary>The palette token of a mark colour, <c>VSLMK{COLOUR}</c>, for a host that shows the same colour elsewhere.</summary>
    /// <param name="colour">The colour.</param>
    public static string MarkColourToken(VesselMarkColour colour) => MarkTokenPrefix + Name(colour);

    private static string Name(VesselMarkColour colour) => colour.ToString().ToUpperInvariant();

    private string? NameOf(DynamicFeature feature)
    {
        if (feature.Attributes.TryGetValue("vesselName", out var nameObj)
            && nameObj is string name
            && !string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        return feature.Attributes.TryGetValue("mmsi", out var mmsi) && mmsi is not null
            ? string.Format(
                Options.AlertText.FormatProvider,
                Options.AlertText.MmsiFormat,
                string.Format(CultureInfo.InvariantCulture, "{0:000000000}", mmsi))
            : null;
    }

    private static bool Flag(DynamicFeature feature, string name) =>
        feature.Attributes.TryGetValue(name, out var value) && value is true;

    private static double? Number(DynamicFeature feature, string name) =>
        feature.Attributes.TryGetValue(name, out var value) && value is double number && double.IsFinite(number) ? number : null;

    private static bool IsEstimated(DynamicFeature feature)
    {
        if (feature.Attributes.TryGetValue("lifecycleState", out var stateObj) && stateObj is not null)
        {
            var text = stateObj.ToString();
            if (string.Equals(text, "Coasting", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "Lost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return Flag(feature, "isPrediction");
    }

    private static double InitialBearingDegrees(GeoPosition from, GeoPosition to)
    {
        var phi1 = from.Latitude * Math.PI / 180.0;
        var phi2 = to.Latitude * Math.PI / 180.0;
        var dLambda = (to.Longitude - from.Longitude) * Math.PI / 180.0;
        var y = Math.Sin(dLambda) * Math.Cos(phi2);
        var x = Math.Cos(phi1) * Math.Sin(phi2) - Math.Sin(phi1) * Math.Cos(phi2) * Math.Cos(dLambda);
        var bearing = Math.Atan2(y, x) * 180.0 / Math.PI;
        return (bearing + 360.0) % 360.0;
    }

    /// <summary>
    /// The class token of an AIS target's kind: <c>TNK</c>, <c>PAS</c>,
    /// <c>HSC</c>, <c>DEF</c> for the other known classes, <c>UNK</c>
    /// otherwise; <see langword="null"/> when it isn't an AIS target.
    /// </summary>
    /// <param name="feature">The feature.</param>
    public static string? AisClassOf(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (feature.Kind is not { } kind || !kind.StartsWith(AisKindPrefix, StringComparison.Ordinal))
            return null;
        return kind[AisKindPrefix.Length..] switch
        {
            "tanker" => "TNK",
            "passenger" => "PAS",
            "highspeedcraft" => "HSC",
            "cargo" or "fishing" or "tug" or "pleasure" or "sailing"
                or "pilot" or "sar" or "lawenforcement" or "military"
                or "other" => "DEF",
            _ => "UNK",
        };
    }

    private static GeoPosition Destination(GeoPosition start, double bearingDegrees, double distanceMetres)
    {
        const double earthRadiusMetres = 6_371_008.8;
        var delta = distanceMetres / earthRadiusMetres;
        var theta = bearingDegrees * Math.PI / 180.0;
        var phi1 = start.Latitude * Math.PI / 180.0;
        var lambda1 = start.Longitude * Math.PI / 180.0;
        var sinPhi2 = Math.Sin(phi1) * Math.Cos(delta) + Math.Cos(phi1) * Math.Sin(delta) * Math.Cos(theta);
        var phi2 = Math.Asin(sinPhi2);
        var lambda2 = lambda1 + Math.Atan2(
            Math.Sin(theta) * Math.Sin(delta) * Math.Cos(phi1),
            Math.Cos(delta) - Math.Sin(phi1) * sinPhi2);
        return new GeoPosition(phi2 * 180.0 / Math.PI, ((lambda2 * 180.0 / Math.PI) + 540.0) % 360.0 - 180.0);
    }

    private static IReadOnlyList<GeoPosition> Circle(GeoPosition center, double radiusMetres, int segments)
    {
        var ring = new GeoPosition[segments + 1];
        var step = 360.0 / segments;
        for (var i = 0; i < segments; i++)
        {
            ring[i] = Destination(center, i * step, radiusMetres);
        }

        ring[^1] = ring[0];
        return ring;
    }

    private static ApplicationPalette BuildPalette()
    {
        var tokens = new Dictionary<string, PaletteColors>(StringComparer.Ordinal);
        foreach (var (cls, (stroke, fill)) in ClassColours)
        {
            tokens["VSL" + cls] = PaletteColors.FromHex(day: stroke, dusk: stroke, night: Dim(stroke));
            tokens["VSL" + cls + "F"] = PaletteColors.FromHex(day: fill, dusk: fill, night: Dim(fill));
        }

        // The alert keeps its contrast on the darker charts rather than being dimmed with the vessels.
        tokens[AlertToken] = PaletteColors.FromHex(day: "#C8102E", dusk: "#FF5A5F", night: "#B23A44");
        tokens[SubduedToken] = PaletteColors.FromHex(day: "#5B6570", dusk: "#A3ADB8", night: "#6B747E");
        tokens[AlertHaloToken] = PaletteColors.FromHex(day: "#FFFFFF", dusk: "#101418", night: "#000000");

        foreach (var (colour, (day, dark)) in MarkColours)
            tokens[MarkTokenPrefix + Name(colour)] = PaletteColors.FromHex(day: day, dusk: dark, night: Dim(dark));

        // Own-ship's halo separates its outline and disc from the depth areas: white on the pale Day
        // chart, dark on the dark Dusk and Night charts, where the orange itself stands out.
        tokens[OwnShipHaloToken] = PaletteColors.FromHex(day: "#FFFFFF", dusk: "#101418", night: "#000000");
        // Subtle accuracy ring and dimmed stale-fix colours for live own-ship position inputs.
        tokens[OwnShipAccuracyToken] = PaletteColors.FromHex(day: "#D89A6A", dusk: "#B87846", night: "#6E4627");
        tokens[OwnShipStaleStrokeToken] = PaletteColors.FromHex(day: "#9A8575", dusk: "#9C8A7C", night: "#584C44");
        tokens[OwnShipStaleFillToken] = PaletteColors.FromHex(day: "#DFD6CE", dusk: "#5D534C", night: "#36302C");
        // Muted tokens for silent pinned vessels (dashed, no course vector) and dimmed background traffic.
        tokens[SilentStrokeToken] = PaletteColors.FromHex(day: "#64748B", dusk: "#94A3B8", night: "#5A6675");
        tokens[SilentFillToken] = PaletteColors.FromHex(day: "#CBD5E1", dusk: "#475569", night: "#2C3540");
        tokens[DimStrokeToken] = PaletteColors.FromHex(day: "#94A3B8", dusk: "#64748B", night: "#3F4A59");
        tokens[DimFillToken] = PaletteColors.FromHex(day: "#E2E8F0", dusk: "#334155", night: "#1E2631");
        return new ApplicationPalette("VESSEL", tokens);
    }

    // Night colours at 55 % brightness, so vessels don't glare on a dark chart.
    private static string Dim(string hex)
    {
        var r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"#{(int)(r * 0.55):X2}{(int)(g * 0.55):X2}{(int)(b * 0.55):X2}");
    }

    // VSLDISC_{class}, VSLARRW_{class} and VSLCCRP_{class}, the alert ring and
    // the predicted position, in millimetres, north up, pivoting on the origin.
    private static string? ResolveSymbol(string name)
    {
        switch (name)
        {
            case AlertRingSymbol:
                return Svg(name, 5, $"""<circle class="s{AlertHaloToken}" fill="none" stroke-width="1.3" cx="0" cy="0" r="3.8"/><circle class="s{AlertToken}" fill="none" stroke-width="0.7" cx="0" cy="0" r="3.8"/>""");
            case SubduedRingSymbol:
                return Svg(name, 5, $"""<circle class="s{AlertHaloToken}" fill="none" stroke-width="1.3" cx="0" cy="0" r="3.8"/><circle class="s{SubduedToken}" fill="none" stroke-width="0.7" cx="0" cy="0" r="3.8"/>""");
            case PredictedPositionSymbol:
                return Svg(name, 3, $"""<circle class="f{AlertHaloToken} s{AlertToken}" stroke-width="0.4" cx="0" cy="0" r="0.8"/>""");
            case SubduedPositionSymbol:
                return Svg(name, 3, $"""<circle class="f{AlertHaloToken} s{SubduedToken}" stroke-width="0.4" cx="0" cy="0" r="0.8"/>""");
            case OwnShipStaleDiscSymbol:
                return Svg(name, 3, $"""<circle class="s{OwnShipHaloToken}" fill="none" stroke-width="1.1" cx="0" cy="0" r="2.2"/><circle class="f{OwnShipStaleFillToken} s{OwnShipStaleStrokeToken}" stroke-width="0.48" stroke-dasharray="1.1 0.8" cx="0" cy="0" r="2.2"/>""");
            case OwnShipStaleArrowSymbol:
                return Svg(name, 3, $"""<path class="f{OwnShipStaleStrokeToken} s{OwnShipStaleStrokeToken}" stroke-width="0.32" d="M 0 -1.6 L 1.1 0.8 L -1.1 0.8 Z"/>""");
            case OwnShipStaleTickSymbol:
                return Svg(name, 3, $"""<path class="s{OwnShipStaleStrokeToken}" fill="none" stroke-width="0.6" d="M -1.6 0 L 1.6 0"/>""");
            case OwnShipStaleCcrpSymbol:
                return Svg(name, 3, $"""<path class="s{OwnShipStaleStrokeToken}" fill="none" stroke-width="0.48" d="M -1.9 0 L 1.9 0 M 0 -1.9 L 0 1.9"/>""");
            case SilentDiscSymbol:
                return Svg(name, 3, $"""<circle class="f{SilentFillToken} s{SilentStrokeToken}" stroke-width="0.48" stroke-dasharray="1.1 0.8" cx="0" cy="0" r="2.2"/>""");
            case SilentCcrpSymbol:
                return Svg(name, 3, $"""<path class="s{SilentStrokeToken}" fill="none" stroke-width="0.48" d="M -1.9 0 L 1.9 0 M 0 -1.9 L 0 1.9"/>""");
            case DimDiscSymbol:
                return Svg(name, 3, $"""<circle class="f{DimFillToken} s{DimStrokeToken}" stroke-width="0.42" cx="0" cy="0" r="2.0"/>""");
            case DimArrowSymbol:
                return Svg(name, 3, $"""<path class="f{DimStrokeToken} s{DimStrokeToken}" stroke-width="0.28" d="M 0 -1.4 L 0.9 0.7 L -0.9 0.7 Z"/>""");
            case DimCcrpSymbol:
                return Svg(name, 3, $"""<path class="s{DimStrokeToken}" fill="none" stroke-width="0.42" d="M -1.7 0 L 1.7 0 M 0 -1.7 L 0 1.7"/>""");
        }

        if (name.StartsWith(MarkSymbolPrefix, StringComparison.Ordinal))
        {
            var token = MarkTokenPrefix + name[MarkSymbolPrefix.Length..];
            return MarkColours.Keys.Any(c => MarkTokenPrefix + Name(c) == token)
                ? Svg(name, 5, $"""<circle class="s{AlertHaloToken}" fill="none" stroke-width="1.6" cx="0" cy="0" r="3.3"/><circle class="s{token}" fill="none" stroke-width="0.9" cx="0" cy="0" r="3.3"/>""")
                : null;
        }

        var separator = name.IndexOf('_', StringComparison.Ordinal);
        if (separator < 0 || !ClassColours.ContainsKey(name[(separator + 1)..]))
            return null;
        var stroke = "VSL" + name[(separator + 1)..];
        var fill = stroke + "F";
        return name[..separator] switch
        {
            "VSLDISC" when stroke == "VSL" + OwnShipClass => Svg(name, 3, $"""<circle class="s{OwnShipHaloToken}" fill="none" stroke-width="1.1" cx="0" cy="0" r="2.2"/><circle class="f{fill} s{stroke}" stroke-width="0.48" cx="0" cy="0" r="2.2"/>"""),
            "VSLDISC" => Svg(name, 3, $"""<circle class="f{fill} s{stroke}" stroke-width="0.48" cx="0" cy="0" r="2.2"/>"""),
            "VSLARRW" => Svg(name, 3, $"""<path class="f{stroke} s{stroke}" stroke-width="0.32" d="M 0 -1.6 L 1.1 0.8 L -1.1 0.8 Z"/>"""),
            "VSLTICK" => Svg(name, 3, $"""<path class="s{stroke}" fill="none" stroke-width="0.6" d="M -1.6 0 L 1.6 0"/>"""),
            "VSLCCRP" => Svg(name, 3, $"""<path class="s{stroke}" fill="none" stroke-width="0.48" d="M -1.9 0 L 1.9 0 M 0 -1.9 L 0 1.9"/>"""),
            _ => null,
        };
    }

    private static string Svg(string name, int half, string body) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"""<svg xmlns="http://www.w3.org/2000/svg" version="1.2" width="{half * 2}mm" height="{half * 2}mm" viewBox="{-half} {-half} {half * 2} {half * 2}"><title>{name}</title><rect class="symbolBox layout" fill="none" x="{-half}" y="{-half}" width="{half * 2}" height="{half * 2}"/>{body}<circle class="pivotPoint layout" fill="none" cx="0" cy="0" r="1"/></svg>""");
}
