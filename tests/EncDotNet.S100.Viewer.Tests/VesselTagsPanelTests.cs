using Avalonia.Controls;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Viewer.Tests.VesselsPanelFixture;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Tags and notes in the Vessels panel: chips, the tag filter, the detail and the editor.</summary>
public sealed class VesselTagsPanelTests : IDisposable
{
    private readonly VesselsPanelFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static Dictionary<string, object?> Type(int code, double? draught = null) => new()
    {
        [AisTargetAttributes.ShipType] = code,
        [AisTargetAttributes.DraughtMetres] = draught,
    };

    private static string[] Chips(VesselListItem item) => [.. item.Chips.Select(c => c.Text)];

    [Fact]
    public void Rows_show_automatic_and_given_tags_as_chips_and_the_note()
    {
        _fixture.Tags.SetVessel(2, [VesselTagSnapshot.Watch], [], "Engine trouble reported 11:40.", VesselTagExpiry.Never);
        var panel = _fixture.Create(
            Vessel(1, "NORDIC STAR", 1, more: Type(81)),
            Vessel(2, "HOLLIN BANK", 2),
            Vessel(3, "KITTIWAKE", 3));

        var rows = panel.Vessels.ToDictionary(v => v.Name);
        Assert.Equal(["DG"], Chips(rows["NORDIC STAR"]));
        Assert.Equal(["Watch"], Chips(rows["HOLLIN BANK"]));
        Assert.Equal("Engine trouble reported 11:40.", rows["HOLLIN BANK"].TagNote);
        Assert.Contains("Engine trouble", rows["HOLLIN BANK"].HelpText, StringComparison.Ordinal);
        Assert.Empty(Chips(rows["KITTIWAKE"]));
    }

    [Fact]
    public void The_tag_filter_lists_only_vessels_with_the_tag_and_showing_a_vessel_clears_it()
    {
        var panel = _fixture.Create(Vessel(1, "NORDIC STAR", 1, more: Type(81)), Vessel(2, "KITTIWAKE", 2));
        var filter = Assert.IsType<VesselTagFilterViewModel>(panel.TagFilter);
        Assert.Equal("Tag: Any tag", filter.Text);

        filter.Options.Single(o => o.Definition?.Id == VesselTagSnapshot.DangerousCargo).ChooseCommand.Execute(null);

        Assert.Equal(["NORDIC STAR"], panel.Vessels.Select(v => v.Name));
        Assert.Equal("Tag: Dangerous cargo", filter.Text);
        Assert.True(filter.IsActive);

        panel.ShowVessel(2);
        Assert.False(filter.IsActive);
        Assert.Equal(2, panel.Vessels.Count);
    }

    [Fact]
    public void Saving_in_the_editor_tags_the_vessel_and_the_row_follows()
    {
        var panel = _fixture.Create(Vessel(1, "NORDIC STAR", 1, more: Type(81)));
        panel.SelectedRow = panel.Vessels[0];
        panel.Detail.EditTagsCommand.Execute(null);
        var editor = Assert.IsType<VesselTagEditorViewModel>(panel.Detail.Editor);
        Assert.Equal("Tags and note · NORDIC STAR", editor.Title);

        var dangerous = editor.Options.Single(o => o.Definition.Id == VesselTagSnapshot.DangerousCargo);
        Assert.True(dangerous.IsAutomatic);
        Assert.True(dangerous.IsChecked);
        dangerous.IsChecked = false;
        editor.Options.Single(o => o.Definition.Id == VesselTagSnapshot.PilotRequired).IsChecked = true;
        editor.NewTagName = "Bunkering";
        editor.AddTagCommand.Execute(null);
        editor.Note = "Bunkering at berth 4 after 16:00.";
        editor.IsTwelveHours = true;
        var closed = false;
        panel.Detail.EditorClosed += (_, _) => closed = true;
        editor.SaveCommand.Execute(null);

        Assert.True(closed);
        Assert.Equal(["Pilot required", "Bunkering"], Chips(panel.Vessels[0]));
        Assert.Equal("Bunkering at berth 4 after 16:00.", panel.Detail.TagNote);
        Assert.Equal("Tags and note expire at 02:20 UTC.", panel.Detail.TagExpiryText);
        var entry = _fixture.Tags.Entry(1);
        Assert.NotNull(entry);
        Assert.Equal([VesselTagSnapshot.DangerousCargo], entry.AutomaticOff);
        Assert.Equal(VesselTagExpiry.TwelveHours, entry.Expiry);
    }

    [Fact]
    public void Cancel_leaves_the_tags_as_they_were()
    {
        var panel = _fixture.Create(Vessel(1, "NORDIC STAR", 1));
        panel.SelectedRow = panel.Vessels[0];
        panel.Detail.EditTagsCommand.Execute(null);
        var editor = Assert.IsType<VesselTagEditorViewModel>(panel.Detail.Editor);
        editor.Options.Single(o => o.Definition.Id == VesselTagSnapshot.Watch).IsChecked = true;

        editor.CancelCommand.Execute(null);

        Assert.Null(_fixture.Tags.Entry(1));
        Assert.Empty(panel.Vessels[0].Chips);
    }

    [AvaloniaFact]
    public void The_editor_is_reached_from_the_detail_and_its_tag_shows_on_the_row()
    {
        var panel = _fixture.Create(Vessel(1, "HOLLIN BANK", 1), Vessel(2, "KITTIWAKE", 2));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 340, height: 900);
        host.Click(host.Find<ListBoxItem>(r => r.DataContext is VesselListItem { Name: "HOLLIN BANK" }));

        host.Click(host.Find<Button>("Vessels.EditTags"));
        var watch = host.Find<CheckBox>(c => c.DataContext is VesselTagOption { Definition.Id: VesselTagSnapshot.Watch });
        host.Click(watch);
        var note = host.Find<TextBox>("Tags.Editor.Note");
        note.Text = "Dragging anchor.";
        host.Click(host.Find<Button>("Tags.Editor.Save"));

        Assert.Equal(["Watch"], Chips(panel.Vessels.Single(v => v.Name == "HOLLIN BANK")));
        Assert.True(host.IsShown("Vessels.Tags"));
        Assert.Equal("Dragging anchor.", host.Find<SelectableTextBlock>("Vessels.TagNote").Text);

        // The filter beside the search lists only Watch vessels.
        Assert.True(host.IsShown("Tags.Filter"));
        panel.TagFilter?.Options.Single(o => o.Definition?.Id == VesselTagSnapshot.Watch).ChooseCommand.Execute(null);
        host.Settle();
        Assert.Equal(["HOLLIN BANK"], panel.Vessels.Select(v => v.Name));
    }
}
