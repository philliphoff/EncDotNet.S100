using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Tracking.Tests.Watch;

/// <summary>Who must report (issue #2046, design note P4).</summary>
public sealed class ReportingRuleTests
{
    [Fact]
    public void All_covers_every_vessel()
    {
        Assert.True(ReportingRule.All.IsAll);
        Assert.True(ReportingRule.All.Applies(Length.FromMetres(5), 37));
        Assert.True(ReportingRule.All.Applies(null, null));
    }

    [Theory]
    [InlineData(80.0, 37, true)]    // long enough
    [InlineData(20.0, 37, false)]   // short pleasure craft
    [InlineData(20.0, 84, true)]    // short tanker, an included type
    [InlineData(null, 37, true)]    // length unknown: counts
    [InlineData(20.0, null, true)]  // type unknown: counts
    [InlineData(20.0, 0, true)]     // type 0, not available: counts
    public void A_vessel_reports_by_length_or_by_included_type(double? metres, int? shipType, bool applies)
    {
        var rule = new ReportingRule(Length.FromMetres(50), [80, 81, 82, 83, 84]);
        Length? length = metres is { } m ? Length.FromMetres(m) : null;

        Assert.False(rule.IsAll);
        Assert.Equal(applies, rule.Applies(length, shipType));
    }

    [Fact]
    public void A_rule_of_types_only_ignores_length()
    {
        var rule = new ReportingRule(null, [60, 61]);

        Assert.True(rule.Applies(Length.FromMetres(10), 60));
        Assert.False(rule.Applies(Length.FromMetres(300), 70));
    }

    [Fact]
    public void A_rule_of_length_only_ignores_type()
    {
        var rule = new ReportingRule(Length.FromMetres(50), []);

        Assert.True(rule.Applies(Length.FromMetres(50), 37));
        Assert.False(rule.Applies(Length.FromMetres(49.9), 70));
    }

    [Fact]
    public void Ship_types_are_sorted_and_distinct_and_checked()
    {
        Assert.Equal([60, 70], new ReportingRule(null, [70, 60, 70]).ShipTypes);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReportingRule(null, [100]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReportingRule(null, [-1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReportingRule(Length.FromMetres(-1), []));
    }
}
