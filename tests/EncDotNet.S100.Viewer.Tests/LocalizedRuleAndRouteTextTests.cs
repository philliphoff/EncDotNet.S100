using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ChartReference;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.ViewModels.ChartReference;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The words for restrictions and hazards in route findings, and for rule
/// conditions in the Chart reference, in SoundCharts' language (#2253).
/// </summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed class LocalizedRuleAndRouteTextTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 6, 0, 0, TimeSpan.Zero);

    private readonly CultureInfo _before = Strings.Culture;

    public void Dispose() => Strings.Culture = _before;

    [Fact]
    public void An_area_s_restrictions_and_categories_are_in_the_app_s_language_and_the_library_s_stay_English()
    {
        var finding = new RouteFinding("x", RouteFindingCodes.EntersProhibitedArea)
        {
            Details = new AreaDetails
            {
                Kind = RouteAreaKind.RestrictedArea,
                Product = RouteAreaProduct.S101,
                FeatureType = "RestrictedArea",
                ProductName = "S-101",
                Relation = RouteAreaRelation.Enters,
                Restrictions = [7, 999],
                Categories = [9],
                InForce = true,
                From = Now,
                Until = Now,
            },
        };
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");

        var shown = new ViewerFindingFormatter(DepthUnit.Metres, TimeFormat.Utc, Now).Render(finding).Meta;

        Assert.Equal("S-101 · entry prohibited, code 999 · military area", RouteFindingFormatter.Default.Meta(finding));
        Assert.DoesNotContain("entry prohibited", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("military area", shown, StringComparison.Ordinal);
        Assert.Contains(LocalizedText.Of(RouteFindingText.GetRestriction(7)!), shown, StringComparison.Ordinal);
        Assert.Contains("999", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hazard_s_kind_is_in_the_app_s_language()
    {
        var finding = new RouteFinding("x", RouteFindingCodes.AidToNavigation)
        {
            Details = new HazardDetails
            {
                FeatureType = "LateralBuoy",
                HazardClass = RouteHazardClass.AidToNavigation,
                Position = RouteFindingPosition.OnTrack,
                Side = RouteFindingSide.OnTrack,
                Offset = Length.FromMetres(0),
            },
        };
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");

        var shown = new ViewerFindingFormatter(DepthUnit.Metres, TimeFormat.Utc, Now).Title(finding);

        Assert.Contains(LocalizedText.Of(RouteFindingText.GetHazardKind("LateralBuoy")!), shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Lateral buoy", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rule_s_conditions_are_in_the_app_s_language_with_the_catalogue_s_names()
    {
        var index = await ChartReferenceIndexes.S101Async();
        RuleCondition shape = new() { Kind = RuleConditionKind.Attribute, Operator = ConditionOperator.Equal, Subject = "beaconShape", Value = "1" };
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");

        var shown = RuleConditionText.DescribeTerms(shape, index, ViewerRuleConditionWording.Instance);

        // The names are still links to their entries, without an English article.
        Assert.Equal(["Beacon shape", "stake, pole, perch or post"], shown.Runs.Where(r => r.IsTerm).Select(r => r.Text));
        Assert.StartsWith("[", shown.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("a stake", shown.Text, StringComparison.Ordinal);
        Assert.Equal("Beacon shape is a stake, pole, perch or post", RuleConditionText.Describe(shape, index));
    }

    [Fact]
    public async Task Words_of_another_language_keep_their_capitals_in_a_sentence()
    {
        var index = await ChartReferenceIndexes.S101Async();
        RuleCondition either = new()
        {
            Kind = RuleConditionKind.Expression,
            Operator = ConditionOperator.Holds,
            Text = "feature.PrimitiveType == PrimitiveType.Surface or feature.PrimitiveType == PrimitiveType.Curve or feature.colour",
        };

        Assert.Equal("Geometrie: FLÄCHE, Geometrie: LINIE oder colour is given", RuleConditionText.Describe(either, index, new German()));
        Assert.Equal("Geometry is area, geometry is line or colour is given", RuleConditionText.Describe(either, index));
    }

    [Theory]
    [InlineData("")]
    [InlineData("de")]
    [InlineData("qps-ploc")]
    public async Task Cases_with_a_setting_on_and_off_read_as_one_in_every_language(string language)
    {
        var index = await ChartReferenceIndexes.S101Async();
        Strings.Culture = CultureInfo.GetCultureInfo(language);
        List<TermText> Case(ConditionOperator op) =>
        [
            .. RuleConditionText.DescribeParts(
                [
                    new() { Kind = RuleConditionKind.ContextParameter, Operator = op, Subject = "SimplifiedSymbols" },
                    new() { Kind = RuleConditionKind.Attribute, Operator = ConditionOperator.Equal, Subject = "beaconShape", Value = "3" },
                ],
                index,
                wording: ViewerRuleConditionWording.Instance),
        ];

        var merged = Assert.Single(FeatureTypeEntryViewModel.MergeOnOff([Case(ConditionOperator.IsTrue), Case(ConditionOperator.IsFalse)]));

        Assert.DoesNotContain("Simplified symbols", merged.Text, StringComparison.Ordinal);
        Assert.Contains("Beacon shape", merged.Text, StringComparison.Ordinal);
    }

    private sealed class German() : RuleConditionWording(CultureInfo.InvariantCulture)
    {
        protected override string GetWords(LocalizableText text) => text.ToString() switch
        {
            "{0} is {1}" => "{0}: {1}",
            "{0} or {1}" => "{0} oder {1}",
            "Geometry" => "Geometrie",
            "area" => "FLÄCHE",
            "line" => "LINIE",
            var other => other,
        };
    }
}
