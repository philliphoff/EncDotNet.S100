using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Watch › Areas counts the navigational warnings in force in each area and
/// opens Navigational warnings filtered to it (#2050, shore watch design note P2).
/// </summary>
public sealed class WatchAreaWarningsTests : IAsyncLifetime
{
    private readonly WatchRig _rig = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
    private readonly CountingWarnings _warnings = new();

    public ValueTask InitializeAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        CultureInfo.CurrentUICulture = _culture;
        return _rig.DisposeAsync();
    }

    private sealed class CountingWarnings : IWatchAreaWarnings
    {
        public Dictionary<string, int> Counts { get; } = [];

        public List<string> Shown { get; } = [];

        public int CountInForce(WatchArea area) => Counts.GetValueOrDefault(area.Id);

        public void ShowInArea(string areaId) => Shown.Add(areaId);

        public event EventHandler? InForceChanged;

        public void Change() => InForceChanged?.Invoke(this, EventArgs.Empty);
    }

    private WatchPanelViewModel Panel(IWatchAreaWarnings? warnings) =>
        new(_rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas), Warnings = warnings });

    [Fact]
    public void Each_area_says_how_many_warnings_are_in_force_in_it()
    {
        _warnings.Counts["harbour"] = 2;
        _rig.PutHarbour();
        var row = Assert.Single(Panel(_warnings).Areas);

        Assert.True(row.HasWarningsInForce);
        Assert.Equal("2 navigational warnings in force here", row.WarningsText);
        Assert.Equal("Show the navigational warnings in force in Harbour", row.ShowWarningsName);

        _warnings.Counts["harbour"] = 1;
        _warnings.Change();
        Assert.Equal("1 navigational warning in force here", row.WarningsText);

        _warnings.Counts["harbour"] = 0;
        _warnings.Change();
        Assert.False(row.HasWarningsInForce);
        Assert.True(row.HasNoWarningsInForce);
        Assert.Equal("No navigational warnings in force here", row.WarningsText);
    }

    [Fact]
    public void Without_navigational_warnings_the_line_is_hidden()
    {
        _rig.PutHarbour();
        var row = Assert.Single(Panel(warnings: null).Areas);

        Assert.False(row.AreWarningsCounted);
        Assert.False(row.HasWarningsInForce);
        Assert.False(row.HasNoWarningsInForce);
    }

    [AvaloniaFact]
    public void The_link_opens_the_warnings_filtered_to_the_area()
    {
        _warnings.Counts["harbour"] = 2;
        _rig.PutHarbour();
        var panel = Panel(_warnings);
        panel.SelectedTab = WatchPanelViewModel.AreasTab;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 324, height: 900);

        var link = host.Find<Button>("Watch.Area.Warnings");
        Assert.True(link.IsEffectivelyVisible);
        host.Click(link);

        Assert.Equal(["harbour"], _warnings.Shown);
    }
}
