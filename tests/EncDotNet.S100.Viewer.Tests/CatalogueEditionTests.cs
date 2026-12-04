using EncDotNet.S100.Core;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Which bundled catalogue edition draws a product's charts (design note
/// <c>catalogue-versions-ux.md</c>): the registry's saved policy and the
/// command-line lock, the Catalogues activity's Edition group, tags, toast and
/// Undo, and the Datasets row's edition text.
/// </summary>
public sealed class CatalogueEditionTests : IDisposable
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    private readonly CatalogueFixtures _files = new();
    private readonly ViewerSettings _settings;
    private readonly FeatureCatalogueManager _features = new();
    private readonly PortrayalCatalogueManager _portrayals = new();
    private readonly NotificationService _notifications = Notifications.TestNotifications.Create();
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new();

    public CatalogueEditionTests()
    {
        _settings = new ViewerSettings { SettingsFilePath = Path.Combine(_files.Root, "settings.json") };
    }

    public void Dispose()
    {
        _features.Dispose();
        _portrayals.Dispose();
        _files.Dispose();
    }

    private CatalogueRegistry Registry(CatalogueEditionPolicy? commandLine = null)
    {
        var registry = new CatalogueRegistry(_settings, _features, _portrayals);
        registry.Initialize(null, null, commandLine);
        return registry;
    }

    private static CatalogueEditionState Edition(CatalogueRegistry registry) =>
        registry.Find("S-101")?.Edition ?? throw new InvalidOperationException("S-101 has no edition state.");

    // ── Registry ──────────────────────────────────────────────────────────

    [Fact]
    public void S101_starts_on_latest_and_a_product_bundled_at_one_edition_has_no_edition()
    {
        var registry = Registry();

        var edition = Edition(registry);
        Assert.Equal(CatalogueEditionPolicy.Latest, edition.Policy);
        Assert.Equal([V210, V200], edition.Bundled);
        Assert.False(registry.Find("S-101")?.IsChanged);
        Assert.Null(registry.Find("S-102")?.Edition);
        Assert.False(registry.SetEditionPolicy("S-102", CatalogueEditionPolicy.MatchChart));
    }

    [Fact]
    public void A_pin_is_saved_shows_the_pinned_catalogues_and_comes_back_after_restart()
    {
        var registry = Registry();
        var raised = new List<string>();
        registry.CataloguesChanged += (_, e) => raised.Add(e.Spec.Name);
        var identity = registry.Identity;

        Assert.True(registry.SetEditionPolicy("S101", CatalogueEditionPolicy.Pin(V200)));

        Assert.Equal(["S-101"], raised);
        Assert.Equal("2.0.0", _settings.CatalogueEditions["S-101"]);
        Assert.Equal(CatalogueEditionPolicy.Pin(V200), registry.Editions.GetPolicy("S-101"));
        var product = registry.Find("S-101");
        Assert.True(product?.IsChanged);
        Assert.Equal("2.0.0", product?.Feature.Source?.Metadata?.Version);
        Assert.Equal("2.0.0", product?.Portrayal.Source?.Metadata?.Version);
        Assert.NotEqual(identity, registry.Identity);
        Assert.Contains("S-101:edition=2.0.0", registry.Identity, StringComparison.Ordinal);

        using var features = new FeatureCatalogueManager();
        using var portrayals = new PortrayalCatalogueManager();
        var restarted = new CatalogueRegistry(_settings, features, portrayals);
        Assert.Equal(CatalogueEditionPolicy.Pin(V200), restarted.Editions.GetPolicy("S-101"));
    }

    [Fact]
    public void Latest_forgets_the_saved_policy_and_setting_the_current_one_changes_nothing()
    {
        var registry = Registry();
        registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.MatchChart);
        Assert.Equal("match", _settings.CatalogueEditions["S-101"]);
        Assert.False(registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.MatchChart));

        Assert.True(registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.Latest));

        Assert.Empty(_settings.CatalogueEditions);
        Assert.Equal(V210.ToString(), registry.Find("S-101")?.Feature.Source?.Metadata?.Version);
    }

    [Fact]
    public void The_command_line_locks_the_policy_for_the_session_without_saving_it()
    {
        var registry = Registry(CatalogueEditionPolicy.Pin(V200));

        var edition = Edition(registry);
        Assert.True(edition.FromCommandLine);
        Assert.Equal(CatalogueEditionPolicy.Pin(V200), registry.Editions.GetPolicy("S-101"));
        Assert.False(registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.Latest));
        Assert.Empty(_settings.CatalogueEditions);
        Assert.True(registry.Find("S-101")?.IsChanged);
    }

    [Fact]
    public void A_saved_pin_that_is_not_bundled_is_kept_and_counts_as_a_problem()
    {
        _settings.CatalogueEditions["S-101"] = "1.2.0";
        var registry = Registry();

        var edition = Edition(registry);
        Assert.True(edition.IsPinUnavailable);
        Assert.Equal(V210, edition.DrawsAll);
        Assert.True(registry.Find("S-101")?.HasProblem);
        Assert.Equal("1.2.0", _settings.CatalogueEditions["S-101"]);
    }

    // ── Catalogues activity ───────────────────────────────────────────────

    private CataloguesViewModel ViewModel(CatalogueRegistry registry, int loaded = 0, IReadOnlyList<CatalogueEditionChoice>? inUse = null) =>
        TestCatalogues.ViewModel(
            registry,
            _settings,
            notifications: _notifications,
            loaded: new Dictionary<string, int> { ["S-101"] = loaded },
            editionsInUse: _ => inUse ?? [],
            timeProvider: _clock);

    private static CatalogueProductRowViewModel S101(CataloguesViewModel vm) =>
        vm.AllRows.Single(r => r.Spec == "S-101");

    private static CatalogueEditionGroupViewModel Group(CataloguesViewModel vm) =>
        S101(vm).Edition ?? throw new InvalidOperationException("S-101 has no Edition group.");

    [Fact]
    public void The_edition_group_lists_latest_match_and_each_bundled_version_under_always_use()
    {
        var inUse = new[]
        {
            new CatalogueEditionChoice(V210, V210, CatalogueEditionReason.Latest),
            new CatalogueEditionChoice(V210, V210, CatalogueEditionReason.Latest),
            new CatalogueEditionChoice(V210, V200, CatalogueEditionReason.Latest),
        };
        var vm = ViewModel(Registry(), loaded: 3, inUse);

        var group = Group(vm);
        Assert.Equal(["Latest (2.1.0)", Strings.Catalogues_Edition_Match, Strings.Catalogues_Edition_AlwaysUse, "2.1.0", "2.0.0"], group.Items.Select(i => i.Text));
        Assert.False(group.Items[2].IsSelectable);
        Assert.Equal("Always 2.0.0", group.Items[4].ClosedText);
        Assert.Same(group.Items[0], group.SelectedItem);
        Assert.True(group.CanChoose);
        Assert.Equal("Every S-101 chart is drawn with 2.1.0. Charts made for 2.0.0 are converted when they load.", group.HelpText);
        Assert.Equal("2.1.0, 2.0.0", group.IncludedText);
        Assert.Equal("2.1.0 for 3 datasets, 1 converted from 2.0.0", group.InUseText);
        Assert.Null(vm.AllRows.Single(r => r.Spec == "S-102").Edition);
        Assert.DoesNotContain(S101(vm).Tags, t => t.Text == Strings.Catalogues_Tag_Pinned);
    }

    [Fact]
    public void Choosing_a_version_pins_it_tags_the_row_and_undo_goes_back()
    {
        var registry = Registry();
        var vm = ViewModel(registry, loaded: 3);

        Group(vm).SelectedItem = Group(vm).Items.Single(i => i.Text == "2.0.0");
        _clock.Advance(CataloguesViewModel.EditionDebounce);

        Assert.Equal(CatalogueEditionPolicy.Pin(V200), registry.Editions.GetPolicy("S-101"));
        var row = S101(vm);
        Assert.Contains(row.Tags, t => t.Text == Strings.Catalogues_Tag_Pinned);
        Assert.Equal("Feature 2.0.0 · Portrayal 2.0.0", row.CataloguesText);
        Assert.Equal("3 datasets loaded · pinned to 2.0.0", row.DetailsSummary);
        Assert.True(row.CanUseLatest);
        Assert.True(row.IsChanged);
        Assert.Equal("Always 2.0.0", Group(vm).SelectedItem?.ClosedText);
        Assert.StartsWith(
            "Every S-101 chart is drawn with 2.0.0, whatever edition it was made for. Charts made for 2.1.0 may be missing features.",
            Group(vm).HelpText,
            StringComparison.Ordinal);

        var toast = Assert.Single(_notifications.Active);
        Assert.Equal("S-101 is now drawn with 2.0.0. 3 datasets redrawn.", toast.Message);
        toast.Actions.Single(a => a.Label == Strings.Catalogues_Undo).Command.Execute(null);

        Assert.Equal(CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.False(S101(vm).CanUseLatest);
    }

    [Fact]
    public void Arrowing_through_the_chooser_applies_only_the_last_pick_once_it_settles()
    {
        var registry = Registry();
        var redraws = 0;
        registry.CataloguesChanged += (_, _) => redraws++;
        var vm = ViewModel(registry, loaded: 3);
        var group = Group(vm);

        group.SelectedItem = group.Items.Single(i => i.Text == Strings.Catalogues_Edition_Match);
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        group.SelectedItem = group.Items.Single(i => i.Text == "2.1.0");
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        group.SelectedItem = group.Items.Single(i => i.Text == "2.0.0");

        // Nothing applies while picks keep coming, and a refresh meanwhile
        // keeps showing the last pick.
        Assert.Equal(CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.True(vm.HasPendingEdition("S-101"));
        vm.Refresh();
        Assert.Equal("2.0.0", Group(vm).SelectedItem?.Text);

        _clock.Advance(CataloguesViewModel.EditionDebounce);

        Assert.Equal(CatalogueEditionPolicy.Pin(V200), registry.Editions.GetPolicy("S-101"));
        Assert.Equal(1, redraws);
        Assert.Single(_notifications.Active);
        Assert.False(vm.HasPendingEdition("S-101"));
    }

    [Fact]
    public void Picking_the_policy_in_effect_again_before_it_settles_changes_nothing()
    {
        var registry = Registry();
        var vm = ViewModel(registry);
        var group = Group(vm);

        group.SelectedItem = group.Items.Single(i => i.Text == "2.0.0");
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        group.SelectedItem = group.Items[0];
        _clock.Advance(CataloguesViewModel.EditionDebounce);

        Assert.Equal(CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.Empty(_notifications.Active);
        Assert.Same(Group(vm).Items[0], Group(vm).SelectedItem);
    }

    [Fact]
    public void Use_latest_drops_a_pick_that_has_not_applied()
    {
        var registry = Registry();
        registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.Pin(V200));
        var vm = ViewModel(registry);

        Group(vm).SelectedItem = Group(vm).Items.Single(i => i.Text == Strings.Catalogues_Edition_Match);
        vm.UseLatestCommand.Execute(S101(vm));
        _clock.Advance(CataloguesViewModel.EditionDebounce);

        Assert.Equal(CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.False(vm.HasPendingEdition("S-101"));
        Assert.Same(Group(vm).Items[0], Group(vm).SelectedItem);
    }

    [Fact]
    public void Use_latest_unpins_and_match_tags_the_row_and_lists_the_editions_in_use()
    {
        var registry = Registry();
        registry.SetEditionPolicy("S-101", CatalogueEditionPolicy.Pin(V200));
        var vm = ViewModel(registry, loaded: 2);

        vm.UseLatestCommand.Execute(S101(vm));

        Assert.Equal(CatalogueEditionPolicy.Latest, registry.Editions.GetPolicy("S-101"));
        Assert.Contains(_notifications.Active, t => t.Message == "S-101 is now drawn with the latest, 2.1.0. 2 datasets redrawn.");

        var mixed = new[]
        {
            new CatalogueEditionChoice(V200, V200, CatalogueEditionReason.MatchedChart),
            new CatalogueEditionChoice(V210, V210, CatalogueEditionReason.MatchedChart),
        };
        var matching = ViewModel(registry, loaded: 2, mixed);
        matching.SetEdition("S-101", CatalogueEditionPolicy.MatchChart);

        var row = S101(matching);
        Assert.Contains(row.Tags, t => t.Text == Strings.Catalogues_Tag_Matches);
        Assert.Equal("Matches each chart · 2.0.0, 2.1.0", row.CataloguesText);
        Assert.Equal("2.1.0 for 1 dataset; 2.0.0 for 1 dataset", Group(matching).InUseText);
        Assert.Contains(_notifications.Active, t => t.Message == "S-101 charts are now drawn with the edition each was made for. 2 datasets redrawn.");
    }

    [Fact]
    public void The_command_line_disables_the_chooser_and_tags_the_row()
    {
        var vm = ViewModel(Registry(CatalogueEditionPolicy.MatchChart));

        var group = Group(vm);
        Assert.False(group.CanChoose);
        Assert.Equal(Strings.Catalogues_Edition_CommandLineHelp, group.HelpText);
        Assert.Contains(S101(vm).Tags, t => t.Text == Strings.Catalogues_Tag_CommandLine);
        Assert.False(S101(vm).CanUseLatest);
    }

    [Fact]
    public void An_unavailable_pin_warns_in_the_tag_and_the_help_line()
    {
        _settings.CatalogueEditions["S-101"] = "1.2.0";
        var vm = ViewModel(Registry());

        var group = Group(vm);
        Assert.True(group.IsHelpWarning);
        Assert.Equal(
            "1.2.0 isn't included in this version of SoundCharts. Your pin is kept, but charts are drawn with the latest, 2.1.0, until you choose again.",
            group.HelpText);
        Assert.Equal("1.2.0", group.SelectedItem?.Text);
        var tag = Assert.Single(S101(vm).Tags, t => t.Text == Strings.Catalogues_Tag_PinUnavailable);
        Assert.True(tag.IsWarning);
        Assert.True(S101(vm).HasProblem);
    }

    // ── Datasets row and inspector ────────────────────────────────────────

    [Theory]
    [InlineData("2.1.0", "2.1.0", CatalogueEditionReason.Latest, "S-101 · 2.1.0", "Made for S-101 2.1.0 and drawn with 2.1.0.", false)]
    [InlineData("2.0.0", "2.1.0", CatalogueEditionReason.Latest, "S-101 · 2.0.0 chart, drawn with 2.1.0", "Made for S-101 2.0.0. Converted to 2.1.0 when it loaded, so it draws like your other charts.", false)]
    [InlineData("2.1.0", "2.0.0", CatalogueEditionReason.Pinned, "S-101 · 2.1.0 chart, drawn with 2.0.0", "Made for S-101 2.1.0 but drawn with 2.0.0, as set in Catalogues. Features new in 2.1.0 are drawn with the default symbol, and values new in 2.1.0 aren't shown.", true)]
    [InlineData(null, "2.1.0", CatalogueEditionReason.NoDeclaredEdition, "S-101 · drawn with 2.1.0", "This chart doesn't say which S-101 edition it was made for, so it's drawn with the latest, 2.1.0.", false)]
    public void A_dataset_row_names_the_edition_it_was_made_for_and_drawn_with(
        string? declared, string edition, CatalogueEditionReason reason, string subtitle, string tooltip, bool attention)
    {
        var entry = new DatasetEntry("/charts/101AA00DS0001.000", "S-101");

        entry.SetCatalogueEdition(new(SpecVersion.Parse(edition), declared is null ? null : SpecVersion.Parse(declared), reason));

        Assert.Equal(subtitle, entry.Subtitle);
        Assert.Equal(tooltip, entry.SubtitleTooltip);
        Assert.Equal(attention, entry.NeedsAttention);
        Assert.Equal(declared, entry.Edition);
    }

    [Fact]
    public void A_converted_dataset_says_so_under_drawn_with_and_a_product_at_one_edition_shows_no_edition()
    {
        var entry = new DatasetEntry("/charts/101AA00DS0001.000", "S-101");
        entry.SetCatalogueEdition(new(V210, V200, CatalogueEditionReason.Latest));
        Assert.Equal("Converted from 2.0.0 when it loaded.", entry.DrawnWithConversion);

        var bathymetry = new DatasetEntry("/charts/102.h5", "S-102");
        bathymetry.SetCatalogueEdition(new(null, null, CatalogueEditionReason.NotVersioned));
        Assert.Equal("S-102", bathymetry.Subtitle);
        Assert.Null(bathymetry.CatalogueEdition);
        Assert.False(bathymetry.HasDrawnWithConversion);
    }

    [Theory]
    [InlineData(1, "1 value that 2.1.0 no longer has is left out.")]
    [InlineData(3, "3 values that 2.1.0 no longer has are left out.")]
    public void A_converted_dataset_counts_the_values_its_drawing_edition_leaves_out(int count, string dropped)
    {
        var entry = new DatasetEntry("/charts/101AA00DS0001.000", "S-101");
        entry.SetCatalogueEdition(new(V210, V200, CatalogueEditionReason.Latest), count);

        Assert.Equal(count, entry.ValuesNotInEdition);
        Assert.Equal("Converted from 2.0.0 when it loaded. " + dropped, entry.DrawnWithConversion);
        Assert.Equal("Made for S-101 2.0.0. Converted to 2.1.0 when it loaded, so it draws like your other charts. " + dropped, entry.SubtitleTooltip);
    }

    [Fact]
    public void A_dataset_drawn_with_its_own_edition_counts_no_values_left_out()
    {
        var entry = new DatasetEntry("/charts/101AA00DS0001.000", "S-101");
        entry.SetCatalogueEdition(new(V210, V210, CatalogueEditionReason.Latest), 2);

        Assert.Equal(0, entry.ValuesNotInEdition);
        Assert.Equal("Made for S-101 2.1.0 and drawn with 2.1.0.", entry.SubtitleTooltip);
    }

    [Fact]
    public void An_s57_cell_names_the_s101_edition_that_draws_it()
    {
        var entry = new DatasetEntry("/charts/US5MA1BO.000", "S-57");
        entry.SetPortrayalSpec("S-101");
        entry.SetTranslatedEdition(V210);

        Assert.Equal("S-57 · drawn with S-101 2.1.0", entry.Subtitle);
        Assert.Equal(
            "Translated to S-101 when it loaded and drawn with S-101 2.1.0, the latest edition. The Edition setting in Catalogues doesn't change S-57 charts.",
            entry.SubtitleTooltip);

        // S-401, bundled at one edition, names none.
        var inland = new DatasetEntry("/charts/1R5AA001.000", "S-57");
        inland.SetPortrayalSpec("S-401");
        inland.SetTranslatedEdition(null);
        Assert.Equal("S-57", inland.Subtitle);
    }
}
