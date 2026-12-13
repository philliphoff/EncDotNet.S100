using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// One synthetic fixture per IHO S-158:101 Ed 1.1.0 Error check on text
/// placement and information types (S-101 DCEG §23–§24) in
/// <see cref="S101DatasetRules"/> (issue #1826).
/// </summary>
public sealed class S158Part101TextAndInformationErrorsTests
{
    private static bool InSection(S158Part101Check c)
        => c.Classification == S158CheckClassification.Error
            && (c.ClauseReference.StartsWith("23.", StringComparison.Ordinal) || c.ClauseReference.StartsWith("24.", StringComparison.Ordinal));

    [Fact]
    public void EveryTextAndInformationErrorCheckIsImplemented()
    {
        var section = S158Part101Checks.All.Where(InSection).Select(c => c.CheckId).ToHashSet();
        var rules = S101DatasetRules.Default.Rules.Where(r => r.SourceCheck?.CheckId is { } id && section.Contains(id)).ToList();

        Assert.Equal(9, section.Count);
        Assert.Equal(section.Order(), rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().Order());
        Assert.All(rules, r => Assert.Equal(ValidationSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void CleanCellWithTextAndServiceHoursHasNoFindings()
    {
        var f = Clean();
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"), ("scaleMinimum", "50000"));
        Text(f, landmark, "1", "45000");
        Text(f, landmark, "2", null);
        f.Information("ServiceHours", Schedule(
            Interval(["1", "5"], range: true, ("080000", "120000"), ("130000", "170000")),
            Interval(["6"], range: false, ("090000", "120000"))));
        f.AssociateInformation(landmark, f.Information("NauticalInformation", Attr.Simple("pictorialRepresentation", "tower.jpg")),
            "AdditionalInformation", "providesInformation");

        var ids = S158Part101Checks.All.Where(InSection).Select(c => $"S158-101-{c.CheckId}").ToHashSet();
        var findings = S101DatasetRules.Default.Run(S101DatasetView.From(f.Build(), decoder: null)).Findings
            .Where(x => ids.Contains(x.RuleId))
            .ToList();
        Assert.True(findings.Count == 0, string.Join("\n", findings.Select(x => $"{x.RuleId}: {x.Message}")));
    }

    // ── S-101 DCEG §23: text placement ──────────────────────────────────

    [Theory]
    [InlineData("45000", "50000", 0)]
    [InlineData("50000", "50000", 0)]
    [InlineData("90000", "50000", 1)]
    [InlineData("90000", null, 0)]
    public void Check1361_TextPlacementScaleMinimum(string text, string? feature, int expected)
    {
        var f = Clean();
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)), feature is null ? [("categoryOfLandmark", "17")] : [("categoryOfLandmark", "17"), ("scaleMinimum", feature)]);
        Text(f, landmark, "1", text);
        var findings = f.Run(S101DatasetRules.TextPlacementScaleMinimum);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Error, x.Severity));
    }

    [Theory]
    [InlineData("1", "2", 0)]
    [InlineData("1", "1", 1)]
    public void Check1362_TextTypesDistinct(string first, string second, int expected)
    {
        var f = Clean();
        var landmark = f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"));
        Text(f, landmark, first, null);
        Text(f, landmark, second, null);
        Assert.Equal(expected, f.Run(S101DatasetRules.TextTypesDistinct).Count);
    }

    // ── S-101 DCEG §24: information types ───────────────────────────────

    [Theory]
    [InlineData("120000", "130000", 0)]
    [InlineData("120000", "120000", 0)]
    [InlineData("130000", "120000", 1)]
    public void Check1364_ServiceHoursDontOverlap(string firstEnd, string secondStart, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(Interval(["1"], range: false, ("080000", firstEnd), (secondStart, "170000"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceHoursDontOverlap).Count);
    }

    [Fact]
    public void Check1364_IntervalsOnADayInARangeOverlap()
    {
        // Monday to Friday 08:00–12:00, and Wednesday 11:00–14:00.
        var f = Clean();
        f.Information("ServiceHours", Schedule(
            Interval(["1", "5"], range: true, ("080000", "120000")),
            Interval(["3"], range: false, ("110000", "140000"))));
        Assert.Single(f.Run(S101DatasetRules.ServiceHoursDontOverlap));
    }

    [Theory]
    [InlineData("1", "3", 0)]
    [InlineData("3", "1", 1)]
    public void Check1365_ServiceDaysOrdered(string first, string second, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(
            Interval([first], range: false, ("080000", "120000")),
            Interval([second], range: false, ("080000", "120000"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceDaysOrdered).Count);
    }

    [Theory]
    [InlineData("080000", "130000", 0)]
    [InlineData("130000", "080000", 1)]
    public void Check1366_ServiceTimesOrdered(string first, string second, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(Interval(["1"], range: false, (first, "120000"), (second, "170000"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceTimesOrdered).Count);
    }

    [Theory]
    [InlineData(new[] { "1", "5" }, true, 0)]
    [InlineData(new[] { "1" }, true, 1)]
    [InlineData(new[] { "1", "3", "5" }, true, 1)]
    [InlineData(new[] { "1", "3", "5" }, false, 0)]
    public void Check1367_ServiceDayRangeHasTwoDays(string[] days, bool range, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(Interval(days, range, ("080000", "120000"))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceDayRangeHasTwoDays).Count);
    }

    [Fact]
    public void Check1371_ServiceTimesPaired()
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(Attr.Complex("timeIntervalsByDayOfWeek",
            Attr.Simple("dayOfWeek", "1"), Attr.Simple("timeOfDayStart", "080000"), Attr.Simple("timeOfDayStart", "130000"), Attr.Simple("timeOfDayEnd", "120000"))));
        f.Information("ServiceHours", Schedule(Interval(["2"], range: false, ("080000", "120000"))));
        Assert.Single(f.Run(S101DatasetRules.ServiceTimesPaired));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check1372_ServiceIntervalKnown(bool withDay, int expected)
    {
        var f = Clean();
        f.Information("ServiceHours", Schedule(withDay
            ? Attr.Complex("timeIntervalsByDayOfWeek", Attr.Simple("dayOfWeek", "1"), Attr.Simple("timeOfDayStart", ""))
            : Attr.Complex("timeIntervalsByDayOfWeek", Attr.Simple("dayOfWeek", ""), Attr.Simple("timeOfDayStart", ""))));
        Assert.Equal(expected, f.Run(S101DatasetRules.ServiceIntervalKnown).Count);
    }

    [Theory]
    [InlineData("Landmark", 0)]
    [InlineData("DepthArea", 1)]
    public void Check1373_PictureOnPictorialFeature(string type, int expected)
    {
        var f = Clean();
        var feature = type == "Landmark"
            ? f.Add("Landmark", Pt(f.Point(0.5, 0.5)), ("categoryOfLandmark", "17"))
            : f.DepthArea;
        f.AssociateInformation(feature, f.Information("NauticalInformation", Attr.Simple("pictorialRepresentation", "view.jpg")),
            "AdditionalInformation", "providesInformation");
        Assert.Equal(expected, f.Run(S101DatasetRules.PictureOnPictorialFeature, withCatalogue: true).Count);
    }

    [Fact]
    public void Check1373_NeedsTheCatalogue()
    {
        var f = Clean();
        f.AssociateInformation(f.DepthArea, f.Information("NauticalInformation", Attr.Simple("pictorialRepresentation", "view.jpg")),
            "AdditionalInformation", "providesInformation");
        Assert.Empty(f.Run(S101DatasetRules.PictureOnPictorialFeature));
    }

    /// <summary>Adds a TextPlacement for <paramref name="feature"/>.</summary>
    private static void Text(S101Fixture f, Draft feature, string textType, string? scaleMinimum)
    {
        (string, string)[] attributes = scaleMinimum is null
            ? [("textOffsetBearing", "0"), ("textOffsetDistance", "0"), ("textType", textType)]
            : [("textOffsetBearing", "0"), ("textOffsetDistance", "0"), ("textType", textType), ("scaleMinimum", scaleMinimum)];
        var text = f.Add("TextPlacement", Pt(f.Point(0.5, 0.5)), attributes);
        f.Associate(text, feature, "TextAssociation", "thePositionProvider");
    }

    private static Attr Schedule(params Attr[] intervals) => Attr.Complex("scheduleByDayOfWeek", intervals);

    private static Attr Interval(string[] days, bool range, params (string Start, string End)[] times)
    {
        var subs = days.Select(d => Attr.Simple("dayOfWeek", d)).ToList();
        if (range) subs.Add(Attr.Simple("dayOfWeekIsRange", "true"));
        subs.AddRange(times.Select(t => Attr.Simple("timeOfDayStart", t.Start)));
        subs.AddRange(times.Select(t => Attr.Simple("timeOfDayEnd", t.End)));
        return Attr.Complex("timeIntervalsByDayOfWeek", [.. subs]);
    }
}
