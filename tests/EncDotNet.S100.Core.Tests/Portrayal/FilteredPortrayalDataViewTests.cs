using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>
/// Tests for <see cref="FilteredPortrayalDataView"/>: the features it leaves
/// out are gone for both portrayal inputs, and the handles stay dense.
/// </summary>
public sealed class FilteredPortrayalDataViewTests
{
    private static readonly SpatialId Shared = new(SpatialType.Point, 1);

    [Fact]
    public void Left_out_features_are_gone_and_handles_are_renumbered()
    {
        var view = FilteredPortrayalDataView.Without(Create(), new HashSet<string> { "B" });

        Assert.Equal([0, 1], view.FeatureHandles.ToArray());
        Assert.Equal([2], view.InformationHandles.ToArray());
        Assert.Equal(["A", "C"], [view.GetExternalId(0), view.GetExternalId(1)]);
        Assert.Equal("Info", view.GetCode(2));
        Assert.False(view.IsFeature(2));
        Assert.False(view.TryGetHandle("B", out _));
        Assert.True(view.TryGetHandle("I", out var info));
        Assert.Equal(2, info);
        Assert.Equal(["7"], view.GetSimpleAttribute(1, null, "value"));
    }

    [Fact]
    public void Associations_to_left_out_features_are_dropped_and_targets_translated()
    {
        var view = FilteredPortrayalDataView.Without(Create(), new HashSet<string> { "B" });

        var association = Assert.Single(view.GetAssociations(0));
        Assert.Equal(PortrayalAssociationKind.Information, association.Kind);
        Assert.Equal(2, association.Target);
    }

    [Fact]
    public void Spatial_users_and_spatial_information_associations_are_translated()
    {
        var view = FilteredPortrayalDataView.Without(Create(), new HashSet<string> { "B" });

        Assert.Equal([0], view.GetFeaturesUsingSpatial(Shared).ToArray());
        var record = Assert.IsType<SpatialPoint>(view.GetSpatial(Shared));
        Assert.Equal(2, Assert.Single(record.InformationAssociations).Target);
    }

    [Fact]
    public void Without_nothing_left_out_returns_the_view_itself()
    {
        var inner = Create();

        Assert.Same(inner, FilteredPortrayalDataView.Without(inner, new HashSet<string>()));
    }

    // Features A, B, C and information type I; A and B share a point that
    // carries an information association to I; A associates with B and I.
    private static InMemoryPortrayalDataView Create()
    {
        var view = new InMemoryPortrayalDataView();
        var spatial = new SpatialAssociation(Shared, SpatialOrientation.Forward);
        var a = view.AddFeature("Buoy", "A", spatial);
        var b = view.AddFeature("Buoy", "B", spatial);
        var c = view.AddFeature("Light", "C");
        var i = view.AddInformation("Info", "I");
        view.SetAttribute(c, "value", "7");
        view.AddAssociation(a, new PortrayalAssociation(PortrayalAssociationKind.Feature, "Peers", "peer", b));
        view.AddAssociation(a, new PortrayalAssociation(PortrayalAssociationKind.Information, "Status", "status", i));
        view.AddRecord(new SpatialPoint
        {
            Id = Shared,
            Position = new(1, 2),
            InformationAssociations = [new PortrayalAssociation(PortrayalAssociationKind.Information, "Quality", "quality", i)],
        });
        return view;
    }
}
