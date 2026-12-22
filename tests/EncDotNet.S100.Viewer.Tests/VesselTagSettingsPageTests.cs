using Avalonia.Controls;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Settings › Vessels › Tags: which tags are automatic, deep draught and the shift change.</summary>
public sealed class VesselTagSettingsPageTests
{
    [AvaloniaFact]
    public void The_tags_section_drives_the_tag_settings()
    {
        var settings = new ViewerSettings { IsReadOnly = true };
        var tags = new VesselTagState(settings);
        var page = new VesselsSettingsPageViewModel(new ViewerSettingsService(settings), new VesselTrafficState(settings), tags: tags);
        using var host = ViewHost.Show(new VesselsSettingsPage { DataContext = page }, width: 700, height: 1800);
        Assert.True(host.IsShown("Settings.Tags.AutomaticDangerousCargo"));

        host.Click(host.Find<CheckBox>("Settings.Tags.AutomaticDangerousCargo"));
        host.Click(host.Find<CheckBox>("Settings.Tags.AutomaticTow"));
        host.Find<NumericUpDown>("Settings.Tags.DeepDraught").Value = 15.5m;
        host.Find<NumericUpDown>("Settings.Tags.ShiftChange").Value = 7m;
        host.Settle();

        var current = tags.Current.Settings;
        Assert.False(current.AutomaticDangerousCargo);
        Assert.False(current.AutomaticTow);
        Assert.True(current.AutomaticDeepDraught);
        Assert.Equal(15.5, current.DeepDraughtMetres);
        Assert.Equal(7, current.ShiftChangeHour);
        Assert.Same(current, settings.VesselTags);
    }

    [AvaloniaFact]
    public void Without_tags_the_section_is_hidden()
    {
        var settings = new ViewerSettings { IsReadOnly = true };
        var page = new VesselsSettingsPageViewModel(new ViewerSettingsService(settings), new VesselTrafficState(settings));
        using var host = ViewHost.Show(new VesselsSettingsPage { DataContext = page }, width: 700, height: 1800);

        Assert.False(host.IsShown("Settings.Tags.AutomaticDangerousCargo"));
    }
}
