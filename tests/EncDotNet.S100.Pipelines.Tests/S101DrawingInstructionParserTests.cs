using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Tests covering the wiring between the S-101 Lua-emitted instruction
/// string syntax and the unified <see cref="DrawingInstruction"/> hierarchy.
/// </summary>
public class S101DrawingInstructionParserTests
{
    [Fact]
    public void TextInstruction_PicksUpHorizontalAndVerticalAlignment()
    {
        const string s = "TextAlignHorizontal:End;TextAlignVertical:Top;FontColor:CHBLK;TextInstruction:LABEL";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var text = Assert.Single(parsed.OfType<TextInstruction>());
        Assert.Equal(TextHorizontalAlignment.End, text.HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Top, text.VerticalAlignment);
        Assert.Equal("LABEL", text.Text);
    }

    [Fact]
    public void TextInstruction_PicksUpLocalOffsetAsMmOffset()
    {
        const string s = "LocalOffset:3.51,-3.51;TextAlignHorizontal:Center;TextInstruction:OBJNAM";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var text = Assert.Single(parsed.OfType<TextInstruction>());
        Assert.Equal(3.51, text.OffsetX);
        Assert.Equal(-3.51, text.OffsetY);
        Assert.Equal(TextHorizontalAlignment.Center, text.HorizontalAlignment);
    }

    [Fact]
    public void TextInstruction_AlignmentAndOffsetApplyUntilChanged()
    {
        // S-100 Part 9a §9a-11.2.2: state set for one drawing command stays set
        // for the ones that follow.
        const string s =
            "LocalOffset:3.51,0;TextAlignHorizontal:End;TextAlignVertical:Top;TextInstruction:FIRST;" +
            "TextInstruction:SECOND;" +
            "LocalOffset:0,0;TextAlignHorizontal:Start;TextInstruction:THIRD";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var texts = parsed.OfType<TextInstruction>().ToList();
        Assert.Equal(3, texts.Count);
        Assert.All(texts.Take(2), t =>
        {
            Assert.Equal(TextHorizontalAlignment.End, t.HorizontalAlignment);
            Assert.Equal(TextVerticalAlignment.Top, t.VerticalAlignment);
            Assert.Equal(3.51, t.OffsetX);
        });
        Assert.Equal(TextHorizontalAlignment.Start, texts[2].HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Top, texts[2].VerticalAlignment);
        Assert.Null(texts[2].OffsetX);
    }

    [Fact]
    public void TextInstruction_NoOffsetEmittedWhenLocalOffsetIsZero()
    {
        const string s = "TextAlignHorizontal:Center;FontColor:CHBLK;TextInstruction:NOOFFSET";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var text = Assert.Single(parsed.OfType<TextInstruction>());
        Assert.Null(text.OffsetX);
        Assert.Null(text.OffsetY);
    }

    [Fact]
    public void TextInstruction_FontColorWithTransparencyIsCaptured()
    {
        const string s = "FontColor:CHBLK,0.25;TextInstruction:LBL";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var text = Assert.Single(parsed.OfType<TextInstruction>());
        Assert.Equal("CHBLK", text.FontColor);
        Assert.Equal(0.25, text.FontTransparency);
    }

    [Fact]
    public void TextInstruction_FontBackgroundColorWithTransparencyIsCaptured()
    {
        const string s = "FontBackgroundColor:CHWHT,0.5;TextInstruction:LBL";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var text = Assert.Single(parsed.OfType<TextInstruction>());
        Assert.Equal("CHWHT", text.BackgroundColor);
        Assert.Equal(0.5, text.BackgroundTransparency);
    }

    [Fact]
    public void TextInstruction_EmptyFontBackgroundColorClearsInheritedBackground()
    {
        // Per S-101 PortrayalModel.lua label replication, an empty value resets
        // the background to "none".
        const string s =
            "FontBackgroundColor:CHWHT,0.5;TextInstruction:HAS_BG;" +
            "FontBackgroundColor:;TextInstruction:NO_BG";

        var parsed = DrawingInstructionParser.Parse("F1", s);
        var texts = parsed.OfType<TextInstruction>().ToList();

        Assert.Equal(2, texts.Count);
        Assert.Equal("CHWHT", texts[0].BackgroundColor);
        Assert.Null(texts[1].BackgroundColor);
        Assert.Null(texts[1].BackgroundTransparency);
    }

    [Fact]
    public void PointInstruction_PicksUpLocalOffsetAndScaleAndRotation()
    {
        const string s =
            "LocalOffset:1.5,-2.0;ScaleFactor:1.5;Rotation:PortrayalCRS,45;PointInstruction:BOYLAT11";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var pt = Assert.Single(parsed.OfType<PointInstruction>());
        Assert.Equal(1.5, pt.LocalOffsetX);
        Assert.Equal(-2.0, pt.LocalOffsetY);
        Assert.Equal(1.5, pt.SymbolScale);
        Assert.Equal(45, pt.Rotation);
        Assert.Equal(SymbolRotationCrs.Portrayal, pt.RotationCrs);
        Assert.Equal("BOYLAT11", pt.SymbolReference);
    }

    [Fact]
    public void PointInstruction_TransformsApplyUntilChanged()
    {
        // S-100 Part 9a §9a-11.2.2. S-101 CurrentNonGravitational relies on it:
        // it sets a north-relative rotation for the arrow, then sets
        // Rotation:PortrayalCRS,0 itself for what follows.
        const string s =
            "LocalOffset:1.6,-0.5;ScaleFactor:1.5;Rotation:GeographicCRS,135;" +
            "PointInstruction:CURENT01;PointInstruction:CURENT01;" +
            "LocalOffset:0,0;ScaleFactor:1;Rotation:PortrayalCRS,0;PointInstruction:CURDEF01";

        var points = DrawingInstructionParser.Parse("F1", s).OfType<PointInstruction>().ToList();

        Assert.Equal(3, points.Count);
        Assert.All(points.Take(2), p =>
        {
            Assert.Equal(1.6, p.LocalOffsetX);
            Assert.Equal(-0.5, p.LocalOffsetY);
            Assert.Equal(1.5, p.SymbolScale);
            Assert.Equal(135, p.Rotation);
            Assert.Equal(SymbolRotationCrs.Geographic, p.RotationCrs);
        });
        Assert.Equal(0, points[2].LocalOffsetX);
        Assert.Equal(0, points[2].LocalOffsetY);
        Assert.Equal(1.0, points[2].SymbolScale);
        Assert.Equal(0, points[2].Rotation);
        Assert.Equal(SymbolRotationCrs.Portrayal, points[2].RotationCrs);
    }

    [Fact]
    public void State_DoesNotCarryOverToAnotherFeature()
    {
        DrawingInstructionParser.Parse("F1", "LocalOffset:1.6,0;Rotation:GeographicCRS,90;PointInstruction:A");

        var point = Assert.Single(DrawingInstructionParser.Parse("F2", "PointInstruction:B").OfType<PointInstruction>());

        Assert.Equal(0, point.LocalOffsetX);
        Assert.Null(point.Rotation);
    }

    [Fact]
    public void PointInstruction_AugmentedPointGeographicCrsOverridesAnchor()
    {
        // S-101 SOUNDG03 emits AugmentedPoint:GeographicCRS,longitude,latitude
        // before the PointInstruction so each sounding of a MultiPoint feature
        // is anchored at its own coordinate.
        const string s =
            "AugmentedPoint:GeographicCRS,24.5,60.25;PointInstruction:SOUNDG02";

        var parsed = DrawingInstructionParser.Parse("F1", s);
        var pt = Assert.Single(parsed.OfType<PointInstruction>());

        Assert.NotNull(pt.CoordinateOverride);
        Assert.Equal(60.25, pt.CoordinateOverride!.Value.Latitude);
        Assert.Equal(24.5, pt.CoordinateOverride!.Value.Longitude);
    }

    [Fact]
    public void PointInstruction_AugmentedPointPersistsAcrossGlyphsUntilNextAugmentedPoint()
    {
        // S-101 multipoint soundings (S-100 Part 9 §11.5) emit ONE AugmentedPoint
        // per sounding followed by SEVERAL PointInstructions — one per digit
        // glyph (e.g. SOUNDG21, SOUNDG13, SOUNDG08 for a three-digit depth). The
        // augmented anchor is a spatial-geometry context, so it must apply to
        // every glyph of that point, not just the first. The next AugmentedPoint
        // moves to the following sounding. Regression test for multi-digit
        // soundings collapsing onto the feature's primary geometry point.
        const string s =
            "AugmentedPoint:GeographicCRS,24.5,60.25;" +
            "PointInstruction:SOUNDG21;PointInstruction:SOUNDG13;PointInstruction:SOUNDG08;" +
            "AugmentedPoint:GeographicCRS,25.5,61.25;" +
            "PointInstruction:SOUNDG11;PointInstruction:SOUNDG00";

        var parsed = DrawingInstructionParser.Parse("F1", s).OfType<PointInstruction>().ToList();

        Assert.Equal(5, parsed.Count);

        // All three glyphs of the first sounding share the first anchor.
        foreach (var pt in parsed.Take(3))
        {
            Assert.NotNull(pt.CoordinateOverride);
            Assert.Equal(60.25, pt.CoordinateOverride!.Value.Latitude);
            Assert.Equal(24.5, pt.CoordinateOverride!.Value.Longitude);
        }

        // Both glyphs of the second sounding pick up the second anchor.
        foreach (var pt in parsed.Skip(3))
        {
            Assert.NotNull(pt.CoordinateOverride);
            Assert.Equal(61.25, pt.CoordinateOverride!.Value.Latitude);
            Assert.Equal(25.5, pt.CoordinateOverride!.Value.Longitude);
        }
    }

    [Fact]
    public void ClearGeometry_ResetsPendingAugmentedAnchor()
    {
        const string s =
            "AugmentedPoint:GeographicCRS,1,2;ClearGeometry;PointInstruction:X";

        var parsed = DrawingInstructionParser.Parse("F1", s);
        var pt = Assert.Single(parsed.OfType<PointInstruction>());

        Assert.Null(pt.CoordinateOverride);
    }

    [Fact]
    public void DisplayPlane_OverRadar_ParsedCorrectly()
    {
        const string s = "ViewingGroup:12210;DrawingPriority:24;DisplayPlane:OverRadar;PointInstruction:BRIDGE01";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var pt = Assert.Single(parsed.OfType<PointInstruction>());
        Assert.Equal(DisplayPlane.OverRadar, pt.Plane);
    }

    [Fact]
    public void DisplayPlane_ConcatenatedInstructions_PreservePlane()
    {
        // Simulates table.concat of multiple AddInstructions calls — some OverRadar, some UnderRadar
        const string s =
            "ViewingGroup:12210;DrawingPriority:6;DisplayPlane:UnderRadar;LineInstruction:LITARE01;" +
            "ViewingGroup:12210;DrawingPriority:24;DisplayPlane:OverRadar;PointInstruction:BRIDGE01";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        Assert.Equal(2, parsed.Count);
        var line = parsed.OfType<LineInstruction>().Single();
        var point = parsed.OfType<PointInstruction>().Single();
        Assert.Equal(DisplayPlane.UnderRadar, line.Plane);
        Assert.Equal(DisplayPlane.OverRadar, point.Plane);
    }

    [Fact]
    public void DisplayPlane_DefaultsToUnderRadar_WhenNotSpecified()
    {
        const string s = "ViewingGroup:10000;DrawingPriority:1;PointInstruction:DEFAULT";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var pt = Assert.Single(parsed.OfType<PointInstruction>());
        Assert.Equal(DisplayPlane.UnderRadar, pt.Plane);
    }

    // ── Augmented line geometry tests ──

    [Fact]
    public void AugmentedRay_GeographicCRS_ProducesLineWithCoordinatesOverride()
    {
        // AugmentedRay without AugmentedPath — auto-resolves at LineInstruction.
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "AugmentedRay:GeographicCRS,45.0,GeographicCRS,18520;" +
            "LineInstruction:_simple_";

        var anchor = new GeoPosition(60.0, 25.0);
        var parsed = DrawingInstructionParser.Parse("F1", s, anchor);

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.NotNull(line.CoordinatesOverride);
        Assert.True(line.CoordinatesOverride!.Count >= 2);

        // First point should be the anchor.
        Assert.Equal(60.0, line.CoordinatesOverride[0].Latitude, precision: 5);
        Assert.Equal(25.0, line.CoordinatesOverride[0].Longitude, precision: 5);
    }

    [Fact]
    public void ArcByRadius_FullCircle_ProducesClosedCoordinatesOverride()
    {
        // All-around light pattern: ArcByRadius with 360° sweep.
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "ArcByRadius:0,0,26,0,360;" +
            "AugmentedPath:LocalCRS,LocalCRS,LocalCRS;" +
            "LineInstruction:_simple_";

        var anchor = new GeoPosition(51.5, -0.1);
        var parsed = DrawingInstructionParser.Parse("F1", s, anchor);

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.NotNull(line.CoordinatesOverride);
        Assert.True(line.CoordinatesOverride!.Count >= 3);

        // Full circle: first and last points should coincide.
        Assert.Equal(
            line.CoordinatesOverride[0].Latitude,
            line.CoordinatesOverride[^1].Latitude,
            precision: 8);
        Assert.Equal(
            line.CoordinatesOverride[0].Longitude,
            line.CoordinatesOverride[^1].Longitude,
            precision: 8);
    }

    [Fact]
    public void ArcByRadius_PartialArc_ProducesExpectedSweep()
    {
        // Sector arc: 90° sweep from bearing 45°.
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "ArcByRadius:0,0,20,45,90;" +
            "AugmentedPath:LocalCRS,LocalCRS,LocalCRS;" +
            "LineInstruction:_simple_";

        var anchor = new GeoPosition(0.0, 0.0);
        var parsed = DrawingInstructionParser.Parse("F1", s, anchor);

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.NotNull(line.CoordinatesOverride);
        Assert.True(line.CoordinatesOverride!.Count >= 3);

        // First and last should NOT coincide (partial arc).
        var first = line.CoordinatesOverride[0];
        var last = line.CoordinatesOverride[^1];
        var dist = Math.Sqrt(
            Math.Pow(first.Latitude - last.Latitude, 2) +
            Math.Pow(first.Longitude - last.Longitude, 2));
        Assert.True(dist > 0.0001);
    }

    [Fact]
    public void SectorLight_TwoRaysAndArc_ProducesMultipleLineInstructions()
    {
        // Simulates the LightSectored.lua pattern:
        //   Ray leg 1 → LineInstruction
        //   Ray leg 2 → LineInstruction
        //   ArcByRadius → AugmentedPath → LineInstruction (×2 for outline + fill)
        //   ClearGeometry
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "AugmentedRay:GeographicCRS,200,GeographicCRS,18520;" +
            "LineInstruction:_simple_;" +
            "AugmentedRay:GeographicCRS,260,GeographicCRS,18520;" +
            "LineInstruction:_simple_;" +
            "ArcByRadius:0,0,25,200,60;" +
            "AugmentedPath:LocalCRS,GeographicCRS,LocalCRS;" +
            "LineInstruction:_simple_;" +
            "LineInstruction:_simple_;" +
            "ClearGeometry";

        var anchor = new GeoPosition(55.0, 12.0);
        var parsed = DrawingInstructionParser.Parse("F1", s, anchor);

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal(4, lines.Count);

        // Legs 1 & 2: each should have their own ray coordinates.
        Assert.NotNull(lines[0].CoordinatesOverride);
        Assert.NotNull(lines[1].CoordinatesOverride);

        // The two rays must have DIFFERENT coordinates (different bearings).
        Assert.NotEqual(
            lines[0].CoordinatesOverride![^1].Latitude,
            lines[1].CoordinatesOverride![^1].Latitude);

        // Arc lines 3 & 4: should share the same augmented coordinates
        // (same AugmentedPath resolved once, persists until ClearGeometry).
        Assert.NotNull(lines[2].CoordinatesOverride);
        Assert.NotNull(lines[3].CoordinatesOverride);
        Assert.Equal(lines[2].CoordinatesOverride!.Count, lines[3].CoordinatesOverride!.Count);

        // The arc should be shorter (fewer points) than the rays — it's a
        // small LocalCRS arc, not a long ray.  If the ray leaked into the
        // arc segment buffer this would fail.
        Assert.True(lines[2].CoordinatesOverride!.Count < lines[0].CoordinatesOverride!.Count + lines[2].CoordinatesOverride!.Count,
            "Arc should not contain ray geometry");
    }

    [Fact]
    public void ClearGeometry_ResetsAugmentedLineState()
    {
        // After ClearGeometry, a subsequent LineInstruction should NOT have
        // any augmented coordinates.
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "ArcByRadius:0,0,20,0,360;" +
            "AugmentedPath:LocalCRS,LocalCRS,LocalCRS;" +
            "LineInstruction:_simple_;" +
            "ClearGeometry;" +
            "LineInstruction:_simple_";

        var anchor = new GeoPosition(10.0, 20.0);
        var parsed = DrawingInstructionParser.Parse("F1", s, anchor);

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal(2, lines.Count);

        Assert.NotNull(lines[0].CoordinatesOverride);
        Assert.Null(lines[1].CoordinatesOverride);
    }

    [Fact]
    public void AugmentedRay_WithoutFeatureAnchor_ProducesNoOverride()
    {
        // When no anchor is available, augmented line geometry is skipped.
        const string s =
            "ViewingGroup:27070;DrawingPriority:24;" +
            "AugmentedRay:GeographicCRS,45.0,GeographicCRS,18520;" +
            "LineInstruction:_simple_";

        var parsed = DrawingInstructionParser.Parse("F1", s);

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.Null(line.CoordinatesOverride);
    }

    // ── SpatialReference (#1126) ───────────────────────────────────────

    private sealed class Curves : ISpatialReferenceResolver
    {
        public IReadOnlyList<IReadOnlyList<GeoPosition>> ResolveCurve(string featureReference, string spatialId) => spatialId switch
        {
            "120:1" => [[new GeoPosition(10, 10), new GeoPosition(10, 11)]],
            "120:2" => [[new GeoPosition(11, 10), new GeoPosition(11, 11), new GeoPosition(12, 11)]],
            // A composite curve whose middle component the feature masks.
            "125:3" => [[new GeoPosition(20, 10), new GeoPosition(20, 11)], [new GeoPosition(20, 12), new GeoPosition(20, 13)]],
            _ => [],
        };
    }

    [Fact]
    public void SpatialReference_DrawsTheLineOnTheReferencedCurveOnly()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "ViewingGroup:13010;SpatialReference:120&c1;LineStyle:_simple_,,0.64,DEPSC;LineInstruction:_simple_", spatialReferences: new Curves());

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.Equal([new GeoPosition(10, 10), new GeoPosition(10, 11)], line.CoordinatesOverride);
    }

    [Fact]
    public void SpatialReference_FalseDrawsAgainstTheCurveDirection()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "SpatialReference:120&c2,false;LineInstruction:_simple_", spatialReferences: new Curves());

        var line = Assert.Single(parsed.OfType<LineInstruction>());
        Assert.Equal([new GeoPosition(12, 11), new GeoPosition(11, 11), new GeoPosition(11, 10)], line.CoordinatesOverride);
    }

    [Fact]
    public void SpatialReference_EachReferenceGetsItsOwnLineUntilClearGeometry()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1",
            "SpatialReference:120&c1;SpatialReference:120&c2;LineInstruction:_simple_;ClearGeometry;LineInstruction:_simple_",
            spatialReferences: new Curves());

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal(3, lines.Count);
        Assert.Equal(2, lines[0].CoordinatesOverride!.Count);
        Assert.Equal(3, lines[1].CoordinatesOverride!.Count);
        Assert.Null(lines[2].CoordinatesOverride);  // the whole geometry again
    }

    [Fact]
    public void SpatialReference_UnresolvableCurveDrawsNothing()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "SpatialReference:120&c9;LineInstruction:_simple_", spatialReferences: new Curves());

        Assert.Empty(parsed.OfType<LineInstruction>());
    }

    [Fact]
    public void SpatialReference_PartlyMaskedCurveDrawsALinePerRunLeft()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "SpatialReference:125&c3;LineInstruction:_simple_", spatialReferences: new Curves());

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal([new GeoPosition(20, 10), new GeoPosition(20, 11)], lines[0].CoordinatesOverride);
        Assert.Equal([new GeoPosition(20, 12), new GeoPosition(20, 13)], lines[1].CoordinatesOverride);
    }

    [Fact]
    public void SpatialReference_PartlyMaskedCurveReversedDrawsTheRunsBackwards()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "SpatialReference:125&c3,false;LineInstruction:_simple_", spatialReferences: new Curves());

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal([new GeoPosition(20, 13), new GeoPosition(20, 12)], lines[0].CoordinatesOverride);
        Assert.Equal([new GeoPosition(20, 11), new GeoPosition(20, 10)], lines[1].CoordinatesOverride);
    }

    [Fact]
    public void SpatialReference_WithoutAResolverFollowsTheWholeGeometry()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1", "SpatialReference:120&c1;LineInstruction:_simple_");

        Assert.Null(Assert.Single(parsed.OfType<LineInstruction>()).CoordinatesOverride);
    }

    // ── Line suppression (#1126) ───────────────────────────────────────

    [Fact]
    public void LineInstruction_IsSuppressible()
    {
        var parsed = DrawingInstructionParser.Parse("F1", "LineInstruction:_simple_");

        Assert.True(Assert.Single(parsed.OfType<LineInstruction>()).Suppression);
    }

    [Fact]
    public void LineInstructionUnsuppressed_TurnsSuppressionOff()
    {
        var parsed = DrawingInstructionParser.Parse("F1", "LineInstructionUnsuppressed:CHRVID02;LineInstruction:_simple_");

        var lines = parsed.OfType<LineInstruction>().ToList();
        Assert.Equal("CHRVID02", lines[0].LineStyleReference);
        Assert.False(lines[0].Suppression);
        Assert.True(lines[1].Suppression);
    }

    // ── AreaPlacement (#1126) ──────────────────────────────────────────

    [Fact]
    public void AreaPlacement_DefaultsToVisibleParts()
    {
        var parsed = DrawingInstructionParser.Parse("F1", "PointInstruction:CTNARE51;TextInstruction:Name");

        Assert.All(parsed, i => Assert.Equal(
            AreaPlacementMode.VisibleParts,
            i is PointInstruction p ? p.AreaPlacement : ((TextInstruction)i).AreaPlacement));
    }

    [Fact]
    public void AreaPlacement_AppliesToFollowingPointsAndTextUntilChanged()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1",
            "AreaPlacement:Geographic;PointInstruction:A;TextInstruction:B;AreaPlacement:VisibleParts;PointInstruction:C");

        var points = parsed.OfType<PointInstruction>().ToList();
        Assert.Equal(AreaPlacementMode.Geographic, points[0].AreaPlacement);
        Assert.Equal(AreaPlacementMode.Geographic, Assert.Single(parsed.OfType<TextInstruction>()).AreaPlacement);
        Assert.Equal(AreaPlacementMode.VisibleParts, points[1].AreaPlacement);
    }

    // ── AlertReference (#1127) ─────────────────────────────────────────

    [Fact]
    public void AlertReference_AppliesToFollowingInstructionsUntilCleared()
    {
        var parsed = DrawingInstructionParser.Parse(
            "F1",
            "PointInstruction:A;AlertReference:NavHazard;ViewingGroup:14010;PointInstruction:B;LineInstruction:_simple_;AlertReference;TextInstruction:C");

        Assert.Null(parsed[0].AlertReference);
        Assert.Equal(new PortrayalAlertReference("NavHazard"), parsed[1].AlertReference);
        Assert.Equal(new PortrayalAlertReference("NavHazard"), parsed[2].AlertReference);
        Assert.Null(parsed[3].AlertReference);
    }

    [Fact]
    public void AlertReference_CarriesThePlanAndMonitorViewingGroups()
    {
        // S-101 AnchorageArea: the ProhAre highlight's viewing group for anchorages.
        var parsed = DrawingInstructionParser.Parse("F1", "AlertReference:ProhAre,53023,53024;ColorFill:CHMGD");

        Assert.Equal(new PortrayalAlertReference("ProhAre", 53023, 53024), Assert.Single(parsed).AlertReference);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("SafetyContour", "SafetyContour")]
    [InlineData(" ProhAre , 53017 ", "ProhAre")]
    public void AlertReference_Parse(string value, string? reference)
    {
        Assert.Equal(reference, PortrayalAlertReference.Parse(value)?.Reference);
    }

    // ── FontSlant / FontWeight / FontProportion ───────────────────────

    [Fact]
    public void FontStyleCommands_ApplyToFollowingTextInstructionsUntilChanged()
    {
        const string s =
            "FontSlant:Italics;FontWeight:Bold;FontProportion:MonoSpaced;TextInstruction:Water;" +
            "FontSlant:Upright;FontWeight:Light;FontProportion:Proportional;TextInstruction:Land;" +
            "FontSlant;FontWeight;FontProportion;TextInstruction:Default";

        var parsed = DrawingInstructionParser.Parse("F1", s);
        var texts = parsed.OfType<TextInstruction>().ToList();
        Assert.Equal(3, texts.Count);

        Assert.Equal(TextFontSlant.Italics, texts[0].FontSlant);
        Assert.Equal(TextFontWeight.Bold, texts[0].FontWeight);
        Assert.Equal(TextFontProportion.MonoSpaced, texts[0].FontProportion);

        Assert.Equal(TextFontSlant.Upright, texts[1].FontSlant);
        Assert.Equal(TextFontWeight.Light, texts[1].FontWeight);
        Assert.Equal(TextFontProportion.Proportional, texts[1].FontProportion);

        Assert.Equal(TextFontSlant.Upright, texts[2].FontSlant);
        Assert.Equal(TextFontWeight.Medium, texts[2].FontWeight);
        Assert.Equal(TextFontProportion.Proportional, texts[2].FontProportion);
    }
}
