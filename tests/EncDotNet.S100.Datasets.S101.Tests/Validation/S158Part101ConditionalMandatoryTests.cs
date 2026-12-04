using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// S-158:101 Ed 1.1.0 Critical check <c>101_1005</c>: the conditional
/// mandatory attributes of S-101 DCEG §2.4.3 Table 2-3 (issue #1826).
/// </summary>
public sealed class S158Part101ConditionalMandatoryTests
{
    private static readonly IValidationRule<S101DatasetView> Rule = S101DatasetRules.ConditionalMandatoryAttributes;

    [Fact]
    public void Check1005_IsCriticalAndNotDeferred()
    {
        Assert.Equal(ValidationSeverity.Critical, Rule.DefaultSeverity);
        Assert.Empty(S101DatasetRules.S158Part101Deferred);
    }

    [Theory]
    [InlineData("Obstruction", null, 1)]
    [InlineData("Obstruction", "height", 0)]
    [InlineData("Obstruction", "valueOfSounding", 0)]
    [InlineData("MarineFarmCulture", null, 1)]
    [InlineData("MarineFarmCulture", "height", 0)]
    [InlineData("Wreck", null, 1)]
    [InlineData("Wreck", "categoryOfWreck", 0)]
    [InlineData("LandRegion", null, 1)]
    [InlineData("LandRegion", "categoryOfLandRegion", 0)]
    [InlineData("SeaAreaNamedWaterArea", null, 1)]
    [InlineData("SeaAreaNamedWaterArea", "categoryOfSeaArea", 0)]
    public void Check1005_AtLeastOne(string type, string? attribute, int expected)
    {
        var f = Clean();
        Attr[] attributes = attribute is null ? [] : [Attr.Simple(attribute, "1")];
        f.Add(type, [Pt(f.Point(0.5, 0.5))], attributes);
        var findings = f.Run(Rule);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Critical, x.Severity));
    }

    [Fact]
    public void Check1005_UnknownValueCountsAsPresent()
    {
        // Without a * in Table 2-3 the attribute may be encoded as unknown;
        // a danger's depth often is (101_1236).
        var f = Clean();
        f.Add("Obstruction", [Pt(f.Point(0.5, 0.5))], Attr.Simple("valueOfSounding", ""));
        Assert.Empty(f.Run(Rule));
    }

    [Fact]
    public void Check1005_ComplexAttributeCounts()
    {
        var f = Clean();
        f.Add("LandRegion", [Pt(f.Point(0.5, 0.5))], Attr.Complex("featureName", ("name", "Point Hope")));
        Assert.Empty(f.Run(Rule));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("A chart 1 caption", 0)]
    public void Check1005_Chart1FeatureNeedsAKnownValue(string? name, int expected)
    {
        var f = Clean();
        Attr[] attributes = name is null ? [] : [Attr.Complex("featureName", ("name", name))];
        f.Add("Chart1Feature", [Pt(f.Point(0.5, 0.5))], attributes);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1005_SpatialQualityInformation(bool accuracy, int expected)
    {
        var f = Clean();
        f.Information("SpatialQuality", accuracy ? [Attr.Complex("spatialAccuracy", ("fixedDateRange", ""))] : []);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Theory]
    [InlineData("Bridge", null, true, 1)]
    [InlineData("Bridge", null, false, 0)]
    [InlineData("Bridge", "openingBridge", true, 0)]
    [InlineData("CableOverhead", null, true, 1)]
    [InlineData("CableOverhead", "verticalClearanceSafe", true, 0)]
    [InlineData("CableOverhead", "verticalClearanceFixed", true, 0)]
    [InlineData("Conveyor", null, true, 1)]
    [InlineData("Conveyor", null, false, 0)]
    [InlineData("PipelineOverhead", null, true, 1)]
    [InlineData("PipelineOverhead", "verticalClearanceFixed", true, 0)]
    [InlineData("Gate", null, true, 1)]
    [InlineData("Gate", "horizontalClearanceOpen", true, 0)]
    [InlineData("Gate", null, false, 0)]
    public void Check1005_OverNavigableWater(string type, string? attribute, bool overWater, int expected)
    {
        // The clean cell's DepthArea is the navigable water; the dry case
        // lies outside it.
        var f = Clean();
        var lat = overWater ? 0.5 : 2.5;
        Attr[] attributes = attribute switch
        {
            null => [],
            "openingBridge" => [Attr.Simple("openingBridge", "0")],
            _ when attribute.StartsWith("vertical", StringComparison.Ordinal) => [Attr.Complex(attribute, ("verticalClearanceValue", "12"))],
            _ => [Attr.Complex(attribute, ("horizontalClearanceValue", "12"))],
        };
        f.Add(type, [Crv(f.Curve((lat, 0.4), (lat, 0.6)))], attributes);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Fact]
    public void Check1005_CurveAlongTheWaterEdgeIsNotOver()
    {
        var f = Clean();
        f.Add("CableOverhead", [Crv(f.Curve((0, 0.4), (0, 0.6)))]);
        Assert.Empty(f.Run(Rule));
    }

    [Theory]
    [InlineData("1", false, 1)]
    [InlineData("1", true, 0)]
    [InlineData("0", false, 0)]
    public void Check1005_OpeningBridgeCategory(string opening, bool category, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("openingBridge", opening) };
        if (category) attributes.Add(Attr.Simple("categoryOfOpeningBridge", "2"));
        f.Add("Bridge", [Crv(f.Curve((0.5, 0.4), (0.5, 0.6)))], [.. attributes]);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Theory]
    [InlineData("ArchipelagicSeaLaneArea", false, null, 1)]
    [InlineData("ArchipelagicSeaLaneArea", false, "", 1)]
    [InlineData("ArchipelagicSeaLaneArea", false, "ID", 0)]
    [InlineData("ArchipelagicSeaLaneArea", true, null, 0)]
    [InlineData("ArchipelagicSeaLaneAxis", false, null, 1)]
    [InlineData("ArchipelagicSeaLaneAxis", true, null, 0)]
    public void Check1005_ArchipelagicSeaLaneNationality(string type, bool aggregated, string? nationality, int expected)
    {
        var f = Clean();
        Attr[] attributes = nationality is null ? [] : [Attr.Simple("nationality", nationality)];
        var lane = f.Add(type, [Crv(f.Curve((0.5, 0.2), (0.5, 0.8)))], attributes);
        if (aggregated) f.Associate(lane, f.Add("ArchipelagicSeaLane", []), "ASLAggregation", "theCollection");
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)]
    [InlineData(false, false, 0)]
    public void Check1005_RadioCallingInPointOrientation(bool point, bool orientation, int expected)
    {
        var f = Clean();
        var attributes = new List<Attr> { Attr.Simple("trafficFlow", "1") };
        if (orientation) attributes.Add(Attr.Simple("orientationValue", "90"));
        var spatial = point ? Pt(f.Point(0.5, 0.5)) : Crv(f.Curve((0.5, 0.4), (0.5, 0.6)));
        f.Add("RadioCallingInPoint", [spatial], [.. attributes]);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("natureOfSurface", 0)]
    [InlineData("natureOfSurfaceQualifyingTerms", 0)]
    public void Check1005_SeabedSurfaceCharacteristics(string? sub, int expected)
    {
        var f = Clean();
        var characteristics = sub is null
            ? Attr.Complex("surfaceCharacteristics", ("underlyingLayer", "1"))
            : Attr.Complex("surfaceCharacteristics", (sub, "4"));
        f.Add("SeabedArea", [Surf(f.Square(0.4, 0.4, 0.6, 0.6))], characteristics);
        Assert.Equal(expected, f.Run(Rule).Count);
    }

    [Fact]
    public void Check1005_TrafficSeparationLanePartIsNotChecked()
    {
        // A junction lane part leaves orientationValue out, and nothing else
        // in the data says it's a junction (DCEG §16).
        var f = Clean();
        f.Add("TrafficSeparationSchemeLanePart", [Surf(f.Square(0.4, 0.4, 0.6, 0.6))]);
        Assert.Empty(f.Run(Rule));
    }
}
