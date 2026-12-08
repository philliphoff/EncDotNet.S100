using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

public sealed class VesselTrafficStateTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("s100-traffic-");

    public void Dispose() => _directory.Delete(recursive: true);

    private string SettingsPath => Path.Combine(_directory.FullName, "settings.json");

    [Fact]
    public void Changes_are_saved_and_read_back()
    {
        var state = new VesselTrafficState(new ViewerSettings { SettingsFilePath = SettingsPath });
        state.Update(s => s with { Preset = CloseApproachPreset.Harbour, CourseVectorMinutes = 12, PastTracks = PastTrackVessels.All });

        var loaded = new VesselTrafficState(ViewerSettings.Load(SettingsPath)).Current;

        Assert.Equal(state.Current, loaded);
        Assert.True(loaded.AlertsEnabled);
    }

    [Fact]
    public void A_settings_file_with_one_value_keeps_the_other_defaults()
    {
        File.WriteAllText(SettingsPath, """{ "VesselTraffic": { "Preset": "Coastal" } }""");

        var loaded = new VesselTrafficState(ViewerSettings.Load(SettingsPath)).Current;

        Assert.Equal(new VesselTrafficSettings { Preset = CloseApproachPreset.Coastal }, loaded);
    }

    [Fact]
    public void Custom_limits_are_kept_within_range()
    {
        var settings = new VesselTrafficSettings
        {
            Preset = CloseApproachPreset.Custom,
            CustomDistanceNauticalMiles = 400,
            CustomTimeMinutes = double.NaN,
        };

        Assert.Equal((VesselTrafficSettings.MaxDistanceNauticalMiles, 15), settings.Limits(CloseApproachPreset.Custom));
    }

    [Fact]
    public async Task The_loaded_layer_follows_the_settings()
    {
        var state = new VesselTrafficState(new ViewerSettings { SettingsFilePath = SettingsPath });
        state.Update(s => s with { Preset = CloseApproachPreset.Harbour });
        using var session = new AisLayerSession(state);
        await using var layer = new AggregatedAisFeatureSource("ais");

        session.Attach(layer);
        Assert.Equal(0.2, layer.TrafficOptions.Thresholds.MaxCpa.TotalNauticalMiles, 6);

        state.Update(s => s with { AlertsEnabled = false, CourseVectorMinutes = 0 });
        Assert.False(layer.TrafficOptions.AlertsEnabled);
        Assert.Equal(TimeSpan.Zero, layer.TrafficOptions.PredictionHorizon);

        session.Detach(layer);
        Assert.Null(session.Current);
    }

    [Fact]
    public async Task The_input_monitor_lists_the_highest_first_and_clears_on_unload()
    {
        var clock = new FakeTimeProvider();
        using var session = new AisLayerSession(new VesselTrafficState(new ViewerSettings { SettingsFilePath = SettingsPath }));
        using var monitor = new AisInputMonitor(session, clock);
        await using var layer = new AggregatedAisFeatureSource(
            "ais",
            [
                new AisProviderEntry { ProviderId = "low", MessageSource = new FailingSource(), Priority = 1 },
                new AisProviderEntry { ProviderId = "high", MessageSource = new FailingSource(), Priority = 2 },
            ],
            timeProvider: clock);
        session.Attach(layer);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["high", "low"], monitor.Inputs.Select(i => i.ProviderId));
        Assert.Equal("high", monitor.Failing?.ProviderId);
        Assert.Equal(0, monitor.ReceivingCount);

        session.Detach(layer);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(monitor.Inputs);
    }

    private sealed class FailingSource : IAisMessageSource
    {
        public AisSourceMetadata Metadata { get; } = new() { DisplayName = "Failing", Description = "Failing" };

        public IAisSubscription Subscribe(AisSubscriptionRequest request) => throw new InvalidOperationException("No route to host");
    }
}
