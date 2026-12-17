using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Watch areas in the viewer (#2043): kept in settings, subscribed, drawn, picked and shown.</summary>
public sealed class WatchAreaTests
{
    private readonly ViewerSettings _settings = new() { IsReadOnly = true };

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];

    private static WatchArea Kestrel() =>
        new("area-1", "Kestrel inner", Box(50.0, 0.0, 50.2, 0.3))
        {
            Sectors =
            [
                new WatchSector("sector-1", "West", Box(50.0, 0.0, 50.2, 0.15)),
                new WatchSector("sector-2", "East", Box(50.0, 0.15, 50.2, 0.3)),
            ],
            Limits = WatchLimits.Harbour,
        };

    private static readonly Dictionary<(string AreaId, string LineId), WatchLineStatus> NoReports = [];

    private WatchAreaState State() => new(_settings);

    [Fact]
    public void Areas_sectors_and_my_sectors_are_kept_in_settings_and_restored()
    {
        var state = State();
        var custom = WatchAreaSettingsMapping.Limits(WatchLimitsPreset.Custom, 0.3, 8);
        state.Put(new WatchArea(Kestrel()) { Limits = custom, Source = new WatchFeatureLink("GB4X0000.000", "42", "VesselTrafficServiceArea") }, WatchAreaColour.Magenta);
        state.SetMine(new WatchSectorKey("area-1", "sector-2"), true);

        Assert.NotNull(_settings.Watch);
        var restored = new WatchAreaState(_settings).Current;

        var entry = Assert.Single(restored.Entries);
        Assert.Equal("Kestrel inner", entry.Area.Name);
        Assert.Equal(WatchAreaColour.Magenta, entry.Colour);
        Assert.Equal(["West", "East"], entry.Area.Sectors.Select(s => s.Name));
        Assert.Equal(WatchLimitsPreset.Custom, entry.Area.Limits.Preset);
        Assert.Equal((0.3, 8.0), WatchAreaSettingsMapping.CustomLimits(entry.Area.Limits));
        Assert.Equal("42", entry.Area.Source?.FeatureId);
        Assert.True(restored.MySectors.IsTicked(entry.Area, entry.Area.Sectors[1]));
        Assert.False(restored.MySectors.IsTicked(entry.Area, entry.Area.Sectors[0]));
        Assert.NotNull(restored.FromFeature("42", "VesselTrafficServiceArea"));
    }

    [Fact]
    public void A_saved_area_that_is_not_a_surface_is_dropped_not_thrown()
    {
        _settings.Watch = new WatchAreaSettings
        {
            Areas =
            [
                new SavedWatchArea { Id = "bad", Name = "Line", Surfaces = [new SavedWatchSurface { Exterior = [new SavedWatchPoint { Latitude = 50, Longitude = 0 }] }] },
                WatchAreaSettingsMapping.ToSaved(Kestrel(), WatchAreaColour.Indigo),
            ],
        };

        var entry = Assert.Single(new WatchAreaState(_settings).Current.Entries);
        Assert.Equal("area-1", entry.Area.Id);
    }

    [Fact]
    public void Removing_a_sector_drops_its_tick()
    {
        var state = State();
        state.Put(Kestrel(), WatchAreaColour.Indigo);
        state.SetMine(new WatchSectorKey("area-1", "sector-1"), true);

        state.Put(new WatchArea(Kestrel()) { Sectors = [Kestrel().Sectors[1]] }, WatchAreaColour.Indigo);

        Assert.False(state.Current.MySectors.HasTicksIn(state.Current.Entries[0].Area));
    }

    [Fact]
    public void The_ais_subscription_follows_the_areas_whatever_the_zoom()
    {
        var state = State();
        using var watch = new WatchAreaSubscription(state).Open();
        Assert.Empty(watch.Areas);
        var changed = 0;
        watch.AreasChanged += (_, _) => changed++;

        state.Put(Kestrel(), WatchAreaColour.Indigo);

        Assert.Equal(1, changed);
        var box = Assert.Single(watch.Areas);
        Assert.Equal(0.0, box.MinLongitude, 6);
        Assert.Equal(50.0, box.MinLatitude, 6);
        Assert.Equal(0.3, box.MaxLongitude, 6);
        Assert.Equal(50.2, box.MaxLatitude, 6);

        state.Remove("area-1");
        Assert.Empty(watch.Areas);
    }

    [Fact]
    public void Drawing_a_new_area_needs_three_corners_and_suggests_limits()
    {
        var state = State();
        var editor = new WatchAreaEditor(state, _ => WatchLimits.Harbour);
        editor.BeginNewArea(new GeoPosition(50.0, 0.0));
        editor.AddVertex(new GeoPosition(50.1, 0.0));
        Assert.False(editor.CanFinish);
        Assert.False(editor.Finish());

        editor.AddVertex(new GeoPosition(50.1, 0.1));
        Assert.True(editor.LimitsSuggested);
        Assert.Equal(WatchLimitsPreset.Harbour, editor.Limits.Preset);
        editor.SetName("Approach");
        string? finished = null;
        editor.Finished += (_, id) => finished = id;

        Assert.True(editor.Finish());

        Assert.False(editor.IsActive);
        var entry = Assert.Single(state.Current.Entries);
        Assert.Equal(finished, entry.Area.Id);
        Assert.Equal("Approach", entry.Area.Name);
        Assert.Equal(WatchLimitsPreset.Harbour, entry.Area.Limits.Preset);
        Assert.True(entry.Area.Contains(new GeoPosition(50.05, 0.02)));
    }

    [Fact]
    public void Reshaping_keeps_three_corners_the_sectors_and_the_source()
    {
        var state = State();
        var link = new WatchFeatureLink("GB", "7", "AnchorageArea");
        state.Put(new WatchArea(Kestrel()) { Source = link }, WatchAreaColour.Brown);
        var editor = new WatchAreaEditor(state);

        Assert.True(editor.BeginEditArea("area-1"));
        Assert.Equal(4, editor.Vertices.Count);
        Assert.True(editor.RemoveVertex(3));
        Assert.False(editor.RemoveVertex(0));
        editor.InsertVertex(1, new GeoPosition(50.1, -0.05));
        Assert.True(editor.Finish());

        var area = state.Current.Entries[0].Area;
        Assert.Equal(2, area.Sectors.Count);
        Assert.Equal(link, area.Source);
        Assert.Equal(WatchLimitsPreset.Harbour, area.Limits.Preset);
        Assert.Equal(WatchAreaColour.Brown, state.Current.Entries[0].Colour);
    }

    [Fact]
    public void Drawing_a_sector_adds_it_to_its_area_and_cancel_changes_nothing()
    {
        var state = State();
        state.Put(new WatchArea(Kestrel()) { Sectors = [] }, WatchAreaColour.Indigo);
        var editor = new WatchAreaEditor(state);

        Assert.True(editor.BeginNewSector("area-1"));
        editor.AddVertex(new GeoPosition(50.0, 0.0));
        editor.AddVertex(new GeoPosition(50.1, 0.0));
        editor.AddVertex(new GeoPosition(50.1, 0.1));
        editor.Cancel();
        Assert.Empty(state.Current.Entries[0].Area.Sectors);

        editor.BeginNewSector("area-1");
        editor.AddVertex(new GeoPosition(50.0, 0.0));
        editor.AddVertex(new GeoPosition(50.1, 0.0));
        editor.AddVertex(new GeoPosition(50.1, 0.1));
        Assert.True(editor.Finish());

        var sector = Assert.Single(state.Current.Entries[0].Area.Sectors);
        Assert.Equal("Sector 1", sector.Name);
    }

    [Fact]
    public void Watch_this_area_applies_to_charted_areas_and_turns_into_stop_watching()
    {
        var state = State();
        var registry = new PickActionRegistry();
        WatchAreaPickActions.Register(registry, state);
        PickContext Context(string type) => new()
        {
            Spec = SpecRef.Parse("S-101/2.0.0"),
            FeatureRef = "42",
            FeatureType = type,
            Attributes = [],
        };

        Assert.Equal([WatchAreaPickActions.WatchId], registry.ActionsFor(Context("VesselTrafficServiceArea")).Select(a => a.Id));
        Assert.Equal([WatchAreaPickActions.WatchId], registry.ActionsFor(Context("AnchorageArea")).Select(a => a.Id));
        Assert.Empty(registry.ActionsFor(Context("DepthArea")));

        state.Put(new WatchArea(Kestrel()) { Source = new WatchFeatureLink("GB", "42", "AnchorageArea") }, WatchAreaColour.Indigo);

        Assert.Equal([WatchAreaPickActions.StopId], registry.ActionsFor(Context("AnchorageArea")).Select(a => a.Id));
    }

    [Fact]
    public void Draw_watch_area_here_shows_only_while_watch_is_open_and_nothing_is_drawn()
    {
        var editor = new WatchAreaEditor(State());
        var open = false;
        var menu = new WatchMapMenu(editor, () => open);
        var at = new GeoPosition(50, 0);

        Assert.Empty(menu.ItemsAt(at));
        open = true;
        var item = Assert.Single(menu.ItemsAt(at));
        item.Command?.Execute(null);
        Assert.Equal(WatchDrawMode.NewArea, editor.Mode);
        Assert.Equal([at], editor.Vertices);
        Assert.Empty(menu.ItemsAt(at));
    }

    [Fact]
    public void Another_operators_sectors_are_grey_and_a_hidden_overlay_still_shows_the_drawing()
    {
        var state = State();
        state.Put(Kestrel(), WatchAreaColour.Indigo);

        var all = WatchAreaOverlayScene.Build(state.Current, null, NoReports, [], PaletteType.Day);
        Assert.All(all.Areas[0].Sectors, s => Assert.True(s.IsOperators));

        state.SetMine(new WatchSectorKey("area-1", "sector-1"), true);
        var mine = WatchAreaOverlayScene.Build(state.Current, null, NoReports, [], PaletteType.Day);
        Assert.Equal([true, false], mine.Areas[0].Sectors.Select(s => s.IsOperators));
        Assert.Equal(WatchAreaColours.Other(PaletteType.Day), mine.Areas[0].Sectors[1].Colour);

        state.SetShowOnMap(false);
        Assert.Empty(WatchAreaOverlayScene.Build(state.Current, null, NoReports, [], PaletteType.Day).Areas);
        var editor = new WatchAreaEditor(state);
        editor.BeginEditArea("area-1");
        var drawing = WatchAreaOverlayScene.Build(state.Current, editor, NoReports, [], PaletteType.Day);
        Assert.NotNull(drawing.Draft);
        Assert.True(drawing.Draft.ShowMidpoints);
        Assert.Empty(drawing.Areas[0].Surfaces);
    }

    [Fact]
    public void A_label_sits_upright_along_the_top_edge()
    {
        // A screen-space square, y down: the top edge is y = 0.
        Avalonia.Point[] ring = [new(0, 0), new(200, 0), new(200, 200), new(0, 200)];

        var place = WatchAreaOverlayRenderer.LabelPlace(ring, 60, top: true);

        Assert.NotNull(place);
        Assert.True(place.Value.At.Y < 100);
        Assert.InRange(place.Value.Degrees, -90, 90);
        Assert.Null(WatchAreaOverlayRenderer.LabelPlace(ring, 500, top: true));
    }

    // The vessel tag colours of #2053 (VesselPortrayal's mark colours, Day then Dusk/Night).
    private static readonly (string Day, string Dark)[] TagColours =
    [
        ("#0F766E", "#2DD4BF"), ("#7C3AED", "#A78BFA"), ("#1D4ED8", "#60A5FA"),
        ("#475569", "#94A3B8"), ("#4D7C0F", "#A3E635"), ("#0369A1", "#38BDF8"),
    ];

    [Theory]
    [InlineData(PaletteType.Day)]
    [InlineData(PaletteType.Dusk)]
    [InlineData(PaletteType.Night)]
    public void Outline_colours_stand_out_from_the_chart_and_from_the_tag_colours(PaletteType palette)
    {
        var (r, g, b) = MeasureOverlayAppearance.ChartBackgroundFor(palette);
        var water = new SKColor(r, g, b);
        foreach (var colour in Enum.GetValues<WatchAreaColour>())
        {
            var outline = WatchAreaColours.Of(colour, palette);
            Assert.True(Contrast(outline, water) >= (palette == PaletteType.Night ? 2.0 : 3.0),
                $"{colour} on {palette} water: {Contrast(outline, water):0.0}");
            foreach (var (day, dark) in TagColours)
            {
                var tag = SKColor.Parse(palette == PaletteType.Day ? day : dark);
                Assert.True(DeltaE(outline, tag) >= 20, $"{colour} vs tag {tag} on {palette}");
            }
        }
    }

    [Fact]
    public void The_layer_stack_entry_shows_with_areas_and_hides_them_from_the_map()
    {
        var state = State();
        var entry = new WatchAreaLayerStackEntry(state, a => a());
        Assert.False(entry.IsAvailable);

        state.Put(Kestrel(), WatchAreaColour.Indigo);
        Assert.True(entry.IsAvailable);
        Assert.True(entry.IsVisible);
        entry.IsVisible = false;
        Assert.False(state.Current.ShowOnMap);
    }

    [Fact]
    public async Task The_panel_opens_on_areas_and_its_rows_follow_the_state()
    {
        await using var rig = new WatchRig();
        var state = State();
        var editor = new WatchAreaEditor(state);
        var panel = new WatchPanelViewModel(state, rig.Encounters, rig.Reports, rig.Anchored, new WatchPanelActions { Editor = editor });
        Assert.True(panel.IsEmpty);
        Assert.False(panel.ShowsAreas);

        state.Put(Kestrel(), WatchAreaColour.Indigo);

        Assert.True(panel.ShowsAreas);
        var row = Assert.Single(panel.Areas);
        Assert.Equal("Drawn on the map", row.SourceText);
        Assert.Equal(2, row.Sectors.Count);
        Assert.All(row.Sectors, s => Assert.True(s.Counts));

        row.Sectors[0].IsMine = true;
        Assert.False(panel.Areas[0].Sectors[1].Counts);

        row.Limits.Selected = WatchLimitsOption.Of(WatchLimitsPreset.Coastal);
        Assert.Equal(WatchLimitsPreset.Coastal, state.Current.Entries[0].Area.Limits.Preset);

        panel.Encounters.Count = 3;
        Assert.Equal("Encounters, 3", panel.Encounters.Name);

        row.RemoveCommand.Execute(null);
        Assert.True(panel.IsEmpty);
    }

    private static double Luminance(SKColor c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.Red)) + (0.7152 * Channel(c.Green)) + (0.0722 * Channel(c.Blue));
    }

    private static double Contrast(SKColor a, SKColor b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    // CIE76 colour difference in L*a*b* (D65).
    private static double DeltaE(SKColor a, SKColor b)
    {
        var (l1, a1, b1) = Lab(a);
        var (l2, a2, b2) = Lab(b);
        return Math.Sqrt(Math.Pow(l1 - l2, 2) + Math.Pow(a1 - a2, 2) + Math.Pow(b1 - b2, 2));
    }

    private static (double L, double A, double B) Lab(SKColor c)
    {
        static double Linear(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : (7.787 * t) + (16.0 / 116);
        var (r, g, b) = (Linear(c.Red), Linear(c.Green), Linear(c.Blue));
        var x = ((0.4124 * r) + (0.3576 * g) + (0.1805 * b)) / 0.95047;
        var y = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
        var z = ((0.0193 * r) + (0.1192 * g) + (0.9505 * b)) / 1.08883;
        return ((116 * F(y)) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }
}
