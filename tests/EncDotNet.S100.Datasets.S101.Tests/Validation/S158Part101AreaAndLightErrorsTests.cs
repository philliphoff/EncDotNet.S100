using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on regulated
/// and restricted areas (S-101 DCEG §16, §17) and on lights (DCEG §19) in
/// <see cref="S101DatasetRules"/> (issue #1826). The clean cell
/// (<see cref="S101Fixture.Clean"/>) is one DepthArea of 0–10 m over the
/// whole coverage, 0–1° of latitude and longitude.
/// </summary>
public sealed class S158Part101AreaAndLightErrorsTests
{
    [Fact]
    public void EveryAreaAndLightErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All
            .Where(c => c.Classification == S158CheckClassification.Error
                && (c.ClauseReference.StartsWith("16.", StringComparison.Ordinal)
                    || c.ClauseReference.StartsWith("17.", StringComparison.Ordinal)
                    || c.ClauseReference.StartsWith("19.", StringComparison.Ordinal)))
            .Select(c => c.CheckId)
            .ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(18, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithAreasAndLightsHasNoFindings()
    {
        var f = Clean();
        f.Add("RestrictedArea", Surf(f.Square(0.1, 0.1, 0.2, 0.2)), ("restriction", "7"));
        f.Add("AnchorageArea", Pt(f.Point(0.3, 0.3)), ("categoryOfAnchorage", "15"));
        f.Add("DumpingGround", Surf(f.Square(0.1, 0.3, 0.2, 0.4)));
        f.Add("MarinePollutionRegulationsArea", [Surf(f.Square(0.1, 0.5, 0.2, 0.6))], Attr.Complex("information", ("text", "MARPOL Annex V")));
        var first = f.Point(0.5, 0.5);
        var second = f.Point(0.5, 0.6);
        var third = f.Point(0.5, 0.7);
        OnPile(f, first, f.Add("LightAllAround", [Pt(first)], Rhythm("2", "(1)", "5", (1, 1), (4, 2))));
        OnPile(f, second, f.Add("LightAllAround", [Pt(second)], Attr.Complex("rhythmOfLight", ("lightCharacteristic", "1"))));
        var sectored = f.Add("LightSectored", [Pt(third)],
            Attr.Complex("sectorCharacteristics",
                Attr.Simple("lightCharacteristic", "2"), Attr.Simple("signalGroup", "(1)"), Attr.Simple("signalPeriod", "3"),
                LightSector(visibility: "1", lineLength: 2, range: 10, bearing: 90),
                LightSector(visibility: "6", lineLength: 2, range: 10, bearing: 180)));
        OnPile(f, third, sectored);

        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => x.RuleId.StartsWith("S158-101-101_13", StringComparison.Ordinal))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §16, §17: regulated and restricted areas ─────────────

    [Theory]
    [InlineData(0.25, 1)]
    [InlineData(0.3, 0)]
    public void Check1307_TerritorialSeaClearOfEez(double eezSouth, int expected)
    {
        var f = Clean();
        f.Add("TerritorialSeaArea", Surf(f.Square(0.1, 0.1, 0.3, 0.9)));
        f.Add("ExclusiveEconomicZone", Surf(f.Square(eezSouth, 0.1, 0.9, 0.9)));
        var findings = f.Run(S101DatasetRules.TerritorialSeaClearOfEez);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Theory]
    [InlineData(true, "15", 1)]
    [InlineData(false, "15", 0)]
    [InlineData(true, "1", 0)]
    public void Check1309_ReportedAnchorageIsPoint(bool surface, string category, int expected)
    {
        var f = Clean();
        f.Add("AnchorageArea", surface ? Surf(f.Square(0.2, 0.2, 0.3, 0.3)) : Pt(f.Point(0.2, 0.2)), ("categoryOfAnchorage", category));
        Assert.Equal(expected, f.Run(S101DatasetRules.ReportedAnchorageIsPoint).Count);
    }

    [Theory]
    [InlineData(0.2, 0)]
    [InlineData(0.95, 1)]
    public void Check1310_DumpingGroundInWater(double south, int expected)
    {
        var f = Clean();
        f.Add("DumpingGround", Surf(f.Square(south, 0.2, south + 0.1, 0.3)));
        Assert.Equal(expected, f.Run(S101DatasetRules.DumpingGroundInWater).Count);
    }

    [Theory]
    [InlineData("own", 0)]
    [InlineData("associated", 0)]
    [InlineData("associatedEmpty", 1)]
    [InlineData("none", 1)]
    public void Check1314_PollutionAreaHasInformation(string where, int expected)
    {
        var f = Clean();
        var area = where == "own"
            ? f.Add("MarinePollutionRegulationsArea", [Surf(f.Square(0.2, 0.2, 0.3, 0.3))], Attr.Complex("information", ("text", "MARPOL")))
            : f.Add("MarinePollutionRegulationsArea", Surf(f.Square(0.2, 0.2, 0.3, 0.3)));
        if (where == "associated")
            f.AssociateInformation(area, f.Information("NauticalInformation", Attr.Complex("information", ("text", "MARPOL"))), "AdditionalInformation", "providesInformation");
        if (where == "associatedEmpty")
            f.AssociateInformation(area, f.Information("NauticalInformation", Attr.Simple("pictorialRepresentation", "a.tif")), "AdditionalInformation", "providesInformation");
        Assert.Equal(expected, f.Run(S101DatasetRules.PollutionAreaHasInformation).Count);
    }

    [Theory]
    [InlineData("7", 0)]
    [InlineData("", 1)]
    [InlineData(null, 1)]
    public void Check1316_RestrictedAreaHasRestriction(string? restriction, int expected)
    {
        var f = Clean();
        var area = Surf(f.Square(0.2, 0.2, 0.3, 0.3));
        if (restriction is null) f.Add("RestrictedArea", area);
        else f.Add("RestrictedArea", area, ("restriction", restriction));
        Assert.Equal(expected, f.Run(S101DatasetRules.RestrictedAreaHasRestriction).Count);
    }

    // ── S-101 DCEG §19: lights ──────────────────────────────────────────

    [Theory]
    [InlineData("5", 0)]
    [InlineData("6", 1)]
    public void Check1322_SignalPeriodMatchesSequence(string period, int expected)
    {
        var f = Clean();
        f.Add("LightAllAround", [Pt(f.Point(0.5, 0.5))], Rhythm("2", "(1)", period, (1, 1), (4, 2)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SignalPeriodMatchesSequence).Count);
    }

    [Theory]
    [InlineData("30", 0)]
    [InlineData("20", 1)]
    public void Check1322_ReadsAFogSignalsOwnSequence(string period, int expected)
    {
        var f = Clean();
        f.Add("FogSignal", [Pt(f.Point(0.5, 0.5))],
            Attr.Simple("signalPeriod", period),
            Attr.Complex("signalSequence", ("signalDuration", "5"), ("signalStatus", "1")),
            Attr.Complex("signalSequence", ("signalDuration", "25"), ("signalStatus", "2")));
        Assert.Equal(expected, f.Run(S101DatasetRules.SignalPeriodMatchesSequence).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1323_FixedLightHasNoRhythm(bool period, int expected)
    {
        var f = Clean();
        Attr[] subs = period ? [Attr.Simple("lightCharacteristic", "1"), Attr.Simple("signalPeriod", "4")] : [Attr.Simple("lightCharacteristic", "1")];
        f.Add("LightAllAround", [Pt(f.Point(0.5, 0.5))], Attr.Complex("rhythmOfLight", subs));
        Assert.Equal(expected, f.Run(S101DatasetRules.FixedLightHasNoRhythm).Count);
    }

    [Theory]
    [InlineData("2", "(1)", "5", 0)]
    [InlineData("2", "(1)", null, 1)]
    [InlineData("2", null, "5", 1)]
    [InlineData("1", null, null, 0)]
    public void Check1325_RhythmicLightHasGroupAndPeriod(string characteristic, string? group, string? period, int expected)
    {
        var f = Clean();
        var subs = new List<Attr> { Attr.Simple("lightCharacteristic", characteristic) };
        if (group is not null) subs.Add(Attr.Simple("signalGroup", group));
        if (period is not null) subs.Add(Attr.Simple("signalPeriod", period));
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], Attr.Complex("sectorCharacteristics", [.. subs, LightSector(range: 10)]));
        Assert.Equal(expected, f.Run(S101DatasetRules.RhythmicLightHasGroupAndPeriod).Count);
    }

    [Theory]
    [InlineData("LateralBuoy", true, 1)]
    [InlineData("LateralBuoy", false, 0)]
    [InlineData("Landmark", true, 0)]
    public void Check1326_LightOnBuoyHasNoHeight(string structureType, bool height, int expected)
    {
        var f = Clean();
        var structure = f.Add(structureType, Pt(f.Point(0.5, 0.5)));
        var light = height
            ? f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)), ("height", "3"))
            : f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)));
        f.Associate(light, structure, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.LightOnBuoyHasNoHeight).Count);
    }

    [Theory]
    [InlineData("20", "2", 0)]
    [InlineData("20", "1", 1)]
    [InlineData("19", null, 1)]
    [InlineData("1", null, 0)]
    public void Check1327_DisposedLightsCounted(string category, string? number, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("categoryOfLight", category) };
        if (number is not null) attributes.Add(Attr.Complex("multiplicityOfFeatures", ("multiplicityKnown", "1"), ("numberOfFeatures", number)));
        f.Add("LightAllAround", [Pt(f.Point(0.5, 0.5))], [.. attributes]);
        Assert.Equal(expected, f.Run(S101DatasetRules.DisposedLightsCounted).Count);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Check1328_EmergencyLightHasPrimary(bool primary, int expected)
    {
        var f = Clean();
        f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)), ("categoryOfLight", "17"));
        f.Add("LightSectored", Pt(f.Point(0.5, primary ? 0.5 : 0.6)));
        Assert.Equal(expected, f.Run(S101DatasetRules.EmergencyLightHasPrimary).Count);
    }

    [Theory]
    [InlineData(true, "1", false, 1)]
    [InlineData(true, "1", true, 0)]
    [InlineData(true, "0", false, 0)]
    [InlineData(false, "1", false, 0)]
    public void Check1330_MajorLightOnLandHasStructure(bool onLand, string major, bool structure, int expected)
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        var at = onLand ? (0.5, 0.5) : (0.2, 0.2);
        f.Add("LightAllAround", Pt(f.Point(at.Item1, at.Item2)), ("majorLight", major));
        if (structure) f.Add("Landmark", Pt(f.Point(at.Item1, at.Item2)));
        Assert.Equal(expected, f.Run(S101DatasetRules.MajorLightOnLandHasStructure).Count);
    }

    [Fact]
    public void Check1330_AcceptsAStructureByAssociation()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        var light = f.Add("LightAllAround", Pt(f.Point(0.5, 0.5)), ("majorLight", "1"));
        f.Associate(light, f.Add("Building", Surf(f.Square(0.45, 0.45, 0.48, 0.48))), "StructureEquipment", "theStructure");
        Assert.Empty(f.Run(S101DatasetRules.MajorLightOnLandHasStructure));
    }

    [Theory]
    [InlineData(90.0, 1)]
    [InlineData(null, 0)]
    public void Check1333_DirectionalSectorHasNoLimits(double? bearing, int expected)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], SectorLight(LightSector(range: 10, orientation: 270, bearing: bearing)));
        Assert.Equal(expected, f.Run(S101DatasetRules.DirectionalSectorHasNoLimits).Count);
    }

    [Theory]
    [InlineData("RangeSystemAggregation", "NavigationLine", 1, 1)]
    [InlineData("FairwayAggregation", "RecommendedTrack", 1, 0)]
    [InlineData("RangeSystemAggregation", "Daymark", 0, 0)]
    public void Check1334_1335_DirectionalLightWithTrack(string association, string otherType, int expected1334, int expected1335)
    {
        var f = Clean();
        var light = f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], SectorLight(LightSector(range: 10, orientation: 270)));
        var other = otherType == "Daymark" ? f.Add(otherType, Pt(f.Point(0.5, 0.6))) : f.Add(otherType, Crv(f.Curve((0.5, 0.5), (0.5, 0.2))));
        var collection = f.Add("RangeSystem", []);
        f.Associate(light, collection, association, "theCollection");
        f.Associate(other, collection, association, "theCollection");
        Assert.Equal(expected1334, f.Run(S101DatasetRules.DirectionalLightNotAggregatedWithTrack).Count);
        Assert.Equal(expected1335, f.Run(S101DatasetRules.DirectionalLightNotInRangeSystem).Count);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Check1336_DirectionalLightNotOnBuoy(bool directional, int expected)
    {
        var f = Clean();
        var buoy = f.Add("SafeWaterBuoy", Pt(f.Point(0.5, 0.5)));
        var light = f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], SectorLight(directional ? LightSector(range: 10, orientation: 270) : LightSector(range: 10, bearing: 90)));
        f.Associate(light, buoy, "StructureEquipment", "theStructure");
        Assert.Equal(expected, f.Run(S101DatasetRules.DirectionalLightNotOnBuoy).Count);
    }

    [Theory]
    [InlineData("6", "6", 1)]
    [InlineData("6", "1", 0)]
    public void Check1338_NotEverySectorRestricted(string first, string second, int expected)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], SectorLight(LightSector(visibility: first, range: 10, bearing: 90), LightSector(visibility: second, range: 10, bearing: 180)));
        Assert.Equal(expected, f.Run(S101DatasetRules.NotEverySectorRestricted).Count);
    }

    [Theory]
    [InlineData(5.0, 1)]
    [InlineData(2.0, 0)]
    public void Check1339_SectorLineWithinRange(double lineLength, int expected)
    {
        var f = Clean();
        f.Add("LightSectored", [Pt(f.Point(0.5, 0.5))], SectorLight(LightSector(range: 3, lineLength: lineLength, bearing: 90)));
        Assert.Equal(expected, f.Run(S101DatasetRules.SectorLineWithinRange).Count);
    }

    /// <summary>A <c>rhythmOfLight</c> with a <c>signalSequence</c> of (duration, status) pairs.</summary>
    private static Attr Rhythm(string characteristic, string group, string period, params (double Duration, int Status)[] sequence)
        => Attr.Complex("rhythmOfLight",
        [
            Attr.Simple("lightCharacteristic", characteristic),
            Attr.Simple("signalGroup", group),
            Attr.Simple("signalPeriod", period),
            .. sequence.Select(s => Attr.Complex("signalSequence", ("signalDuration", s.Duration.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("signalStatus", s.Status.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
        ]);

    /// <summary>The <c>sectorCharacteristics</c> of a flashing LightSectored with these light sectors.</summary>
    private static Attr SectorLight(params Attr[] sectors)
        => Attr.Complex("sectorCharacteristics",
            [Attr.Simple("lightCharacteristic", "2"), Attr.Simple("signalGroup", "(1)"), Attr.Simple("signalPeriod", "3"), .. sectors]);

    /// <summary>A <c>lightSector</c>, with a sector limit when <paramref name="bearing"/> is given and a directional character when <paramref name="orientation"/> is.</summary>
    private static Attr LightSector(string? visibility = null, double? lineLength = null, double range = 10, double? orientation = null, double? bearing = null)
    {
        static string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var subs = new List<Attr> { Attr.Simple("colour", "1"), Attr.Simple("valueOfNominalRange", N(range)) };
        if (visibility is not null) subs.Add(Attr.Simple("lightVisibility", visibility));
        if (orientation is { } o) subs.Add(Attr.Complex("directionalCharacter", Attr.Complex("orientation", ("orientationValue", N(o)))));
        if (bearing is { } b)
        {
            Attr Limit(string code, double at) => lineLength is { } l
                ? Attr.Complex(code, ("sectorBearing", N(at)), ("sectorLineLength", N(l)))
                : Attr.Complex(code, ("sectorBearing", N(at)));
            subs.Add(Attr.Complex("sectorLimit", Limit("sectorLimitOne", b), Limit("sectorLimitTwo", b + 60)));
        }
        return Attr.Complex("lightSector", [.. subs]);
    }

    // Lights stand on a structure (S-101 DCEG §25.16, check 101_1378).
    private static void OnPile(S101Fixture f, uint point, S101Fixture.Draft light)
        => f.Associate(light, f.Add("Pile", Pt(point)), "StructureEquipment", "theStructure");
}
