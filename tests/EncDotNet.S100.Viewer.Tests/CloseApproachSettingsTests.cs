using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Settings › Vessels › Close approach alerts.</summary>
public sealed class CloseApproachSettingsTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("s100-close-approach-");
    private readonly VesselTrafficState _traffic;
    private readonly FakeTrafficAlerts _alerts = new();
    private readonly VesselsSettingsPageViewModel _page;

    public CloseApproachSettingsTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(_directory.FullName, "settings.json") };
        _traffic = new VesselTrafficState(settings);
        _page = new VesselsSettingsPageViewModel(new ViewerSettingsService(settings), _traffic, _alerts);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _directory.Delete(recursive: true);
    }

    [Fact]
    public void Choosing_a_preset_shows_its_numbers_and_keeps_custom()
    {
        _page.CloseApproachDistance = 0.8m;
        Assert.True(_page.IsCustomPreset);
        Assert.Equal(15m, _page.CloseApproachTime);

        _page.IsHarbourPreset = true;
        _page.IsCustomPreset = false;
        Assert.Equal(0.2m, _page.CloseApproachDistance);
        Assert.Equal(6m, _page.CloseApproachTime);

        _page.IsCustomPreset = true;
        Assert.Equal(0.8m, _page.CloseApproachDistance);
        Assert.Equal(15m, _page.CloseApproachTime);
    }

    [Fact]
    public void Editing_a_presets_number_takes_the_other_one_along()
    {
        _page.IsHarbourPreset = true;
        _page.CloseApproachTime = 8;

        Assert.Equal(CloseApproachPreset.Custom, _traffic.Current.Preset);
        Assert.Equal((0.2, 8), _traffic.Current.Limits(CloseApproachPreset.Custom));
    }

    [Fact]
    public void Writing_back_the_same_number_or_none_keeps_the_preset()
    {
        _page.IsCoastalPreset = true;
        _page.CloseApproachDistance = _page.CloseApproachDistance;
        _page.CloseApproachTime = null;

        Assert.True(_page.IsCoastalPreset);
    }

    [Fact]
    public void The_summary_gives_the_clearing_limits_and_the_alerts_now()
    {
        Assert.Equal(
            "An alert starts after 5 s within these limits and clears beyond 0.65 NM or 18 min. Current traffic gives no alerts.",
            _page.CloseApproachSummary);

        _alerts.Set(FakeTrafficAlerts.Petrel, FakeTrafficAlerts.Marrow);
        Assert.EndsWith("Current traffic gives 2 alerts.", _page.CloseApproachSummary, StringComparison.Ordinal);

        _alerts.Set(TrafficWatchState.OwnShipOff);
        _page.IsHarbourPreset = true;
        Assert.Equal("An alert starts after 5 s within these limits and clears beyond 0.26 NM or 7.2 min.", _page.CloseApproachSummary);
    }

    [AvaloniaFact]
    public void The_page_drives_the_settings()
    {
        using var host = ViewHost.Show(new VesselsSettingsPage { DataContext = _page }, width: 700, height: 1400);
        Assert.Equal(CloseApproachPreset.Standard, _traffic.Current.Preset);

        host.Click(host.Find<RadioButton>("Settings.CloseApproach.Coastal"));
        Assert.Equal(CloseApproachPreset.Coastal, _traffic.Current.Preset);
        Assert.Equal(1m, host.Find<NumericUpDown>("Settings.CloseApproach.Distance").Value);

        host.Find<NumericUpDown>("Settings.CloseApproach.Distance").Value = 1.2m;
        host.Settle();
        Assert.True(host.Find<RadioButton>("Settings.CloseApproach.Custom").IsChecked);
        Assert.Equal((1.2, 20), _traffic.Current.Limits(CloseApproachPreset.Custom));

        host.Click(host.Find<CheckBox>("Settings.CloseApproach.CrossingAhead"));
        host.Click(host.Find<CheckBox>("Settings.CloseApproach.Stationary"));
        Assert.False(_traffic.Current.IncludeCrossingAhead);
        Assert.True(_traffic.Current.IncludeStationary);

        host.Click(host.Find<ToggleSwitch>("Settings.CloseApproach.Enabled"));
        Assert.False(_traffic.Current.AlertsEnabled);
        Assert.False(host.Find<RadioButton>("Settings.CloseApproach.Coastal").IsEffectivelyEnabled);
    }
}
