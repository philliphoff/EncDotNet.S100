using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Tags and notes on vessels: automatic tags, expiry, keeping them across restarts and the map's marks.</summary>
public sealed class VesselTagStateTests
{
    // 14:20 UTC; shifts change at 06:00 and 18:00 UTC.
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 14, 20, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly ViewerSettings _settings = new() { IsReadOnly = true };

    private VesselTagState Create() => new(_settings, _clock, TimeZoneInfo.Utc);

    private static VesselTagFacts Facts(int? type = 70, AisNavigationStatus? status = null, double? draught = null) =>
        new(type, status, draught);

    private static string[] Ids(IEnumerable<VesselTag> tags) => [.. tags.Select(t => t.Definition.Id)];

    [Fact]
    public void A_hazardous_ship_type_is_tagged_dangerous_cargo_and_says_why()
    {
        var tags = Create().TagsOf(1, Facts(type: 81));

        var tag = Assert.Single(tags);
        Assert.Equal(VesselTagSnapshot.DangerousCargo, tag.Definition.Id);
        Assert.Equal("DG", tag.Definition.ChipText);
        Assert.Equal(VesselMarkColour.Teal, tag.Definition.Colour);
        Assert.True(tag.IsAutomatic);
        Assert.Contains("81", tag.AutomaticSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Deep_draught_and_tow_are_automatic_and_each_can_be_turned_off()
    {
        var state = Create();
        var facts = Facts(type: 31, draught: 14.2);
        Assert.Equal([VesselTagSnapshot.DeepDraught, VesselTagSnapshot.Tow], Ids(state.TagsOf(1, facts)));
        Assert.Equal([VesselTagSnapshot.Tow], Ids(state.TagsOf(2, Facts(type: 70, status: AisNavigationStatus.PowerDrivenTowingAstern))));

        state.Update(s => s with { AutomaticTow = false, DeepDraughtMetres = 15 });

        Assert.Empty(state.TagsOf(1, facts));
    }

    [Fact]
    public void An_automatic_tag_turned_off_for_one_vessel_stays_on_for_others()
    {
        var state = Create();
        state.SetVessel(1, [], [VesselTagSnapshot.DangerousCargo], note: null, VesselTagExpiry.Never);

        Assert.Empty(state.TagsOf(1, Facts(type: 82)));
        Assert.Single(state.TagsOf(2, Facts(type: 82)));
    }

    [Fact]
    public void Tags_come_in_order_of_importance_whatever_order_they_were_given()
    {
        var state = Create();
        state.SetVessel(1, [VesselTagSnapshot.PilotRequired, VesselTagSnapshot.Watch], [], "Bunkering at berth 4", VesselTagExpiry.Never);

        Assert.Equal(
            [VesselTagSnapshot.DangerousCargo, VesselTagSnapshot.Watch, VesselTagSnapshot.PilotRequired],
            Ids(state.TagsOf(1, Facts(type: 84))));
        Assert.Equal("Bunkering at berth 4", state.Entry(1)?.Note);
    }

    [Fact]
    public void Tags_and_notes_survive_a_restart()
    {
        var first = Create();
        var custom = first.AddCustomTag("Bunkering");
        first.SetVessel(1, [VesselTagSnapshot.Watch, custom.Id], [], "Engine trouble reported 11:40.", VesselTagExpiry.Never);

        var restarted = Create();

        Assert.Equal([VesselTagSnapshot.Watch, custom.Id], Ids(restarted.TagsOf(1, Facts())));
        Assert.Equal("Engine trouble reported 11:40.", restarted.Entry(1)?.Note);
        Assert.Equal("Bunkering", restarted.Current.Definition(custom.Id)?.Name);
    }

    [Theory]
    [InlineData(true, 3 * 60 + 40)]
    [InlineData(false, 12 * 60)]
    public void An_entry_is_forgotten_when_it_expires(bool isEndOfShift, int minutes)
    {
        var expiry = isEndOfShift ? VesselTagExpiry.EndOfShift : VesselTagExpiry.TwelveHours;
        var state = Create();
        state.SetVessel(1, [VesselTagSnapshot.Watch], [], "note", expiry);
        Assert.Equal(Start.AddMinutes(minutes), state.Entry(1)?.ExpiresAt);

        _clock.Advance(TimeSpan.FromMinutes(minutes - 1));
        Assert.NotNull(state.Entry(1));

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(state.Entry(1));
        Assert.Empty(state.TagsOf(1, Facts()));

        // It isn't kept for the next start either.
        Assert.Empty(Create().Current.Settings.Vessels);
    }

    [Fact]
    public void Tags_are_written_to_and_read_from_the_settings_file()
    {
        var directory = Directory.CreateTempSubdirectory("vessel-tags-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var state = new VesselTagState(new ViewerSettings { SettingsFilePath = path }, _clock, TimeZoneInfo.Utc);
            var custom = state.AddCustomTag("Bunkering");
            state.SetVessel(1, [VesselTagSnapshot.Watch, custom.Id], [VesselTagSnapshot.DangerousCargo], "note", VesselTagExpiry.TwelveHours);
            state.Update(s => s with { DeepDraughtMetres = 14.5, AutomaticTow = false });

            var restarted = new VesselTagState(ViewerSettings.Load(path), _clock, TimeZoneInfo.Utc);

            var settings = restarted.Current.Settings;
            Assert.Equal(14.5, settings.DeepDraughtMetres);
            Assert.False(settings.AutomaticTow);
            Assert.Equal(custom.Colour, restarted.Current.Definition(custom.Id)?.Colour);
            var entry = Assert.Single(settings.Vessels);
            Assert.Equal([VesselTagSnapshot.Watch, custom.Id], entry.Tags);
            Assert.Equal([VesselTagSnapshot.DangerousCargo], entry.AutomaticOff);
            Assert.Equal(VesselTagExpiry.TwelveHours, entry.Expiry);
            Assert.Equal(Start.AddHours(12), entry.ExpiresAt);
            Assert.Contains("\"TwelveHours\"", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Never_keeps_an_entry()
    {
        var state = Create();
        state.SetVessel(1, [VesselTagSnapshot.Watch], [], null, VesselTagExpiry.Never);

        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Null(state.Entry(1)?.ExpiresAt);
        Assert.Single(state.TagsOf(1, Facts()));
    }

    [Fact]
    public void An_entry_that_says_nothing_is_not_kept()
    {
        var state = Create();
        state.SetVessel(1, [VesselTagSnapshot.Watch], [], null, VesselTagExpiry.Never);
        state.SetVessel(1, [], [], "  ", VesselTagExpiry.Never);

        Assert.Empty(state.Current.Settings.Vessels);
    }

    [Fact]
    public void Custom_tags_never_take_an_alert_colour_and_a_name_is_made_once()
    {
        var state = Create();
        var first = state.AddCustomTag("Bunkering");
        var again = state.AddCustomTag("bunkering");

        Assert.Equal(first.Id, again.Id);
        Assert.Single(state.Current.Settings.CustomTags);
        Assert.True(Enum.IsDefined(first.Colour));
    }

    [Fact]
    public void The_map_marks_a_tagged_vessel_in_its_first_tags_colour_with_every_tags_label()
    {
        var state = Create();
        state.SetVessel(1, [VesselTagSnapshot.PilotRequired], [], null, VesselTagExpiry.Never);
        var marks = state.Current.ToMarkProvider(_clock);

        var mark = marks(Feature(1, type: 81));

        Assert.Equal(new VesselMark(VesselMarkColour.Teal, "DG · Pilot"), mark);
        Assert.Null(marks(Feature(2, type: 70)));
    }

    private static DynamicFeature Feature(uint mmsi, int type) => new()
    {
        Id = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi),
        Kind = "vessel.ais.cargo",
        GeometryType = GeometryType.Point,
        Coordinates = [new GeoPosition(0, 0)],
        Attributes = new Dictionary<string, object?>
        {
            [AisTargetAttributes.Mmsi] = mmsi,
            [AisTargetAttributes.ShipType] = type,
        },
        LastUpdated = Start,
    };
}
