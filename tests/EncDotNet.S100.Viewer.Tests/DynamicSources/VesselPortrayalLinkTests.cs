using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources;

/// <summary><see cref="VesselPortrayalLink"/>: the map follows the vessel settings and the selected vessel.</summary>
public sealed class VesselPortrayalLinkTests
{
    [Fact]
    public async Task Course_vectors_follow_the_setting_on_both_layers()
    {
        await using var f = new RouteTrafficFixture();
        var own = new PortrayedDynamicFeatureRenderer(VesselPortrayal.OwnShip);
        f.Traffic.Update(s => s with { CourseVectorMinutes = 12 });
        using var link = new VesselPortrayalLink(f.Traffic, new(), f.Clock, own, f.OwnShipLayer);
        using var layer = Layer(f);
        link.Attach(layer);
        Assert.Equal(12, OptionsOf(own.Portrayal).CourseVectorLength.TotalMinutes);
        Assert.Equal(12, OptionsOf(layer.Portrayal).CourseVectorLength.TotalMinutes);
        var (ownRedraws, aisRedraws) = (0, 0);
        f.OwnShipLayer.Changed += (_, _) => ownRedraws++;
        layer.Changed += (_, _) => aisRedraws++;

        f.Traffic.Update(s => s with { CourseVectorMinutes = 0 });

        Assert.Equal(TimeSpan.Zero, OptionsOf(own.Portrayal).CourseVectorLength);
        Assert.Equal(TimeSpan.Zero, OptionsOf(layer.Portrayal).CourseVectorLength);
        Assert.Equal(1, ownRedraws);
        Assert.Equal(1, aisRedraws);
    }

    [Fact]
    public async Task Selecting_a_vessel_redraws_only_while_its_track_depends_on_it()
    {
        await using var f = new RouteTrafficFixture();
        var selected = new Services.DynamicSources.Ais.SelectedVessel();
        using var link = new VesselPortrayalLink(f.Traffic, selected, f.Clock);
        using var layer = Layer(f);
        link.Attach(layer);
        var redraws = 0;
        layer.Changed += (_, _) => redraws++;

        selected.Select(2);
        Assert.Equal(1, redraws);
        Assert.Equal(VesselPastTracks.SelectedAndAlerts, OptionsOf(layer.Portrayal).PastTracks);
        Assert.Equal("ais:2", OptionsOf(layer.Portrayal).SelectedFeatureId);

        f.Traffic.Update(s => s with { PastTracks = PastTrackVessels.All });
        Assert.Equal(VesselPastTracks.All, OptionsOf(layer.Portrayal).PastTracks);
        var before = redraws;
        selected.Select(3);
        f.Traffic.Update(s => s with { IncludeCrossingAhead = false });
        Assert.Equal(before, redraws);
    }

    [Fact]
    public async Task Tagging_a_vessel_redraws_the_layer_with_its_mark()
    {
        await using var f = new RouteTrafficFixture();
        var tags = new Services.DynamicSources.Ais.VesselTagState(new ViewerSettings { IsReadOnly = true }, f.Clock, TimeZoneInfo.Utc);
        using var link = new VesselPortrayalLink(f.Traffic, new(), f.Clock, tags: tags);
        using var layer = Layer(f);
        link.Attach(layer);
        var before = OptionsOf(layer.Portrayal).Marks;
        Assert.NotNull(before);
        var redraws = 0;
        layer.Changed += (_, _) => redraws++;

        tags.SetVessel(2, [Services.DynamicSources.Ais.VesselTagSnapshot.Watch], [], null, VesselTagExpiry.Never);

        Assert.Equal(1, redraws);
        var marks = OptionsOf(layer.Portrayal).Marks;
        Assert.NotNull(marks);
        Assert.NotSame(before, marks);
        var vessel = new S100.DynamicSources.DynamicFeature
        {
            Id = "ais:2",
            Kind = "vessel.ais.cargo",
            GeometryType = S100.Pipelines.Vector.GeometryType.Point,
            Coordinates = [new S100.DataModel.GeoPosition(0, 0)],
            Attributes = new Dictionary<string, object?> { [S100.DynamicSources.Ais.AisTargetAttributes.Mmsi] = 2u },
            LastUpdated = f.Clock.GetUtcNow(),
        };
        Assert.Equal(new VesselMark(VesselMarkColour.Violet, "Watch"), marks(vessel));
    }

    [Fact]
    public async Task A_removed_layer_is_let_go()
    {
        await using var f = new RouteTrafficFixture();
        using var link = new VesselPortrayalLink(f.Traffic, new(), f.Clock);
        using var layer = Layer(f);
        link.Attach(layer).Dispose();
        var portrayal = layer.Portrayal;

        f.Traffic.Update(s => s with { CourseVectorMinutes = 30 });

        Assert.Same(portrayal, layer.Portrayal);
    }

    private static DynamicSourceProcessor Layer(RouteTrafficFixture f) =>
        new(new QuietSource(), VesselPortrayal.Ais, new SpecRef(SpecName.Ais, default), timeProvider: f.Clock);

    private static VesselPortrayalOptions OptionsOf(IDynamicFeaturePortrayal portrayal) =>
        Assert.IsType<VesselPortrayal>(portrayal).Options;

    private sealed class QuietSource : S100.DynamicSources.IDynamicFeatureSource
    {
        public string Id => "ais";

        public S100.DynamicSources.DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "AIS" };

        public IReadOnlyList<S100.DynamicSources.DynamicFeature> CurrentFeatures => [];

        public event EventHandler<S100.DynamicSources.DynamicFeaturesChanged>? Changed { add { } remove { } }
    }
}
