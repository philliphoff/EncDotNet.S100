using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>The words for the chart codes in route findings (#2253), against the bundled catalogues.</summary>
public sealed class RouteFindingTextTests
{
    // ChartCheck words these itself, by their depth.
    private static readonly string[] DepthDangers = ["Wreck", "Obstruction", "UnderwaterAwashRock", "Sounding"];

    [Theory]
    [InlineData("2.0.0")]
    [InlineData("2.1.0")]
    public void Every_code_of_the_S101_catalogue_has_its_label(string edition)
    {
        var catalogue = XDocument.Load(Path.Combine(Content(), "S101", edition, "fc", "FeatureCatalogue.xml"));

        AssertLabels(catalogue, "restriction", RouteFindingText.GetRestriction);
        AssertLabels(catalogue, "categoryOfRestrictedArea", c => RouteFindingText.GetCategory(RouteAreaKind.RestrictedArea, c));
        AssertLabels(catalogue, "categoryOfMilitaryPracticeArea", c => RouteFindingText.GetCategory(RouteAreaKind.MilitaryPracticeArea, c));
        AssertLabels(catalogue, "categoryOfAnchorage", c => RouteFindingText.GetCategory(RouteAreaKind.AnchorageArea, c));
    }

    private static void AssertLabels(XDocument catalogue, string attribute, Func<int, Core.LocalizableText?> text)
    {
        var values = catalogue.Descendants()
            .Single(e => e.Name.LocalName == "S100_FC_SimpleAttribute" && Child(e, "code") == attribute)
            .Descendants()
            .Where(e => e.Name.LocalName == "listedValue")
            .ToList();
        Assert.NotEmpty(values);
        Assert.All(values, v => Assert.Equal(
            Child(v, "label"),
            text(int.Parse(Child(v, "code")!, System.Globalization.CultureInfo.InvariantCulture))?.ToString(),
            ignoreCase: true));
    }

    private static string? Child(XElement element, string name) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    [Theory]
    [InlineData("S101/2.0.0")]
    [InlineData("S101/2.1.0")]
    [InlineData("S401/1.3.0")]
    public void Every_feature_type_whose_rule_raises_NavHazard_has_its_words(string catalogue)
    {
        // A file in capitals, such as UDWHAZ05, is a procedure that several types share.
        var types = Directory.EnumerateFiles(Path.Combine(Content(), catalogue, "pc", "Rules"), "*.lua")
            .Where(f => File.ReadAllText(f).Contains("NavHazard", StringComparison.Ordinal))
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(t => t.Any(char.IsLower) && !DepthDangers.Contains(t))
            .ToList();

        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.Equal(t, RouteFindingText.GetHazardKind(t)?.ToString().Replace(" ", "", StringComparison.Ordinal), ignoreCase: true));
    }

    [Fact]
    public void A_code_without_words_keeps_its_number_and_a_type_its_name()
    {
        Assert.Null(RouteFindingText.GetRestriction(999));
        Assert.Null(RouteFindingText.GetCategory(RouteAreaKind.AnchorageArea, 999));
        Assert.Null(RouteFindingText.GetHazardKind("SomethingNew"));

        var hazard = new HazardDetails
        {
            FeatureType = "SomethingNew",
            HazardClass = RouteHazardClass.Structure,
            Position = RouteFindingPosition.OnTrack,
            Side = RouteFindingSide.OnTrack,
            Offset = Quantities.Length.FromMetres(0),
        };
        Assert.Equal(
            "Something new on the track",
            RouteFindingFormatter.Default.Title(new RouteFinding("x", RouteFindingCodes.StructureOnTrack) { Details = hazard }));
    }

    private static string Content([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src", "EncDotNet.S100.Specifications", "content"));
}
