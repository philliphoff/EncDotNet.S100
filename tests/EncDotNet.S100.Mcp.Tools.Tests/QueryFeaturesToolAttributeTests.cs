using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Features;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;

namespace EncDotNet.S100.Mcp.Tools.Tests;

public class QueryFeaturesToolAttributeTests
{
    private static S122Feature Feature(string id, string featureType, params (string Key, string Value)[] attributes)
    {
        var builder = new Dictionary<string, string>();
        foreach (var (key, value) in attributes)
        {
            builder[key] = value;
        }

        return new S122Feature
        {
            Id = id,
            FeatureType = featureType,
            GeometryType = S100GeometryType.Point,
            Points = [new GeoPosition(5.0, 5.0)],
            Curves = [],
            ExteriorRing = [],
            InteriorRings = [],
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues(builder.ToDictionary()).Concat([])),
        };
    }

    private static FakeDatasetCatalog BuildCatalog(params S122Feature[] features)
    {
        var dataset = new S122Dataset
        {
            Features = features.ToArray(),
            InformationTypes = [],
        };
        var catalog = new FakeDatasetCatalog();
        catalog.Add(new LoadedDataset(
            new DatasetId("mpa"),
            LoadedDatasetFactory.S122Spec,
            LoadedDatasetFactory.Box(0, 0, 10, 10),
            null,
            new S122DatasetData(dataset)));
        return catalog;
    }

    private static GeoQuery Box => new GeoQuery.Box(new GeoBoundingBox(0, 0, 10, 10));

    [Fact]
    public async Task Equality_predicate_filters_matched_features()
    {
        var catalog = BuildCatalog(
            Feature("a", "MarineProtectedArea", ("categoryOfMarineProtectedArea", "1")),
            Feature("b", "MarineProtectedArea", ("categoryOfMarineProtectedArea", "2")));
        var tool = new QueryFeaturesTool(catalog);

        var result = await tool.InvokeAsync(new QueryFeaturesRequest(
            Box,
            Attributes: [
                new AttributePredicate("categoryOfMarineProtectedArea", AttributeOperator.Eq, "1")]), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        var match = Assert.Single(value.Features);
        Assert.Equal("a", match.FeatureId);
        Assert.Equal(1, value.TotalCount);
    }

    [Fact]
    public async Task Numeric_predicate_filters_matched_features()
    {
        var catalog = BuildCatalog(
            Feature("shallow", "MarineProtectedArea", ("valueOfDepth", "5")),
            Feature("deep", "MarineProtectedArea", ("valueOfDepth", "20")));
        var tool = new QueryFeaturesTool(catalog);

        var result = await tool.InvokeAsync(new QueryFeaturesRequest(
            Box,
            Attributes: [
                new AttributePredicate("valueOfDepth", AttributeOperator.Ge, "10")]), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        var match = Assert.Single(value.Features);
        Assert.Equal("deep", match.FeatureId);
    }

    [Fact]
    public async Task Type_breakdown_reflects_attribute_filtered_set()
    {
        var catalog = BuildCatalog(
            Feature("a", "MarineProtectedArea", ("restriction", "1")),
            Feature("b", "MarineProtectedArea"),
            Feature("c", "RestrictedAreaRegulatory", ("restriction", "1")));
        var tool = new QueryFeaturesTool(catalog);

        var result = await tool.InvokeAsync(new QueryFeaturesRequest(
            Box,
            Attributes: [
                new AttributePredicate("restriction", AttributeOperator.Exists, null)]), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.Equal(2, value.TotalCount);
        Assert.Equal(2, value.TypeBreakdown.Count);
        Assert.Contains(value.TypeBreakdown, t => t.FeatureType == "MarineProtectedArea" && t.Count == 1);
        Assert.Contains(value.TypeBreakdown, t => t.FeatureType == "RestrictedAreaRegulatory" && t.Count == 1);
    }

    [Fact]
    public async Task No_predicates_returns_all_features()
    {
        var catalog = BuildCatalog(
            Feature("a", "MarineProtectedArea", ("x", "1")),
            Feature("b", "MarineProtectedArea"));
        var tool = new QueryFeaturesTool(catalog);

        var result = await tool.InvokeAsync(new QueryFeaturesRequest(Box), TestContext.Current.CancellationToken);

        Assert.True(result.TryGetValue(out var value));
        Assert.Equal(2, value.TotalCount);
    }
}
