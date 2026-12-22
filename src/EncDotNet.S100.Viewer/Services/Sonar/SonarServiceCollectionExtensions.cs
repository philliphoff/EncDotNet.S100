using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>Registers the forward-looking sonar (#2139): its set-up, the sonar itself, its alerts and its panel.</summary>
internal static class SonarServiceCollectionExtensions
{
    /// <summary>The Sonar activity tab's id.</summary>
    public const string PanelId = "Sonar";

    /// <summary>Registers the sonar's services and the Sonar panel's view model.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddSonar(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(sp => new SonarState(sp.GetRequiredService<ViewerSettings>()));
        services.AddSingleton(sp => new SonarAddins(
            sp.GetRequiredService<SonarState>(),
            sp.GetRequiredService<AddinHostManager>(),
            sp.GetService<ISecretStore>(),
            sp.GetRequiredService<ViewerDataPaths>().AddinsDirectory,
            UiThread.Post,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton(sp =>
        {
            var addins = sp.GetRequiredService<SonarAddins>();
            var ownShip = sp.GetRequiredService<OwnShipSource>();
            var catalog = sp.GetRequiredService<ViewerDatasetCatalog>();
            var sources = sp.GetRequiredService<RouteCheckSourceCache>();
            var waterLevel = sp.GetRequiredService<IWaterLevelAdjustmentSettings>();
            var time = sp.GetRequiredService<TimeProvider>();
            return new SonarService(
                sp.GetRequiredService<SonarState>(),
                new SonarEnvironment
                {
                    Position = sp.GetRequiredService<IOwnShipPositionProvider>(),
                    Geometry = sp.GetRequiredService<IOwnShipVesselGeometryProvider>(),
                    IsOwnShipOn = () => ownShip.IsEnabled,
                    Charts = () => sources.Get(catalog.Datasets),
                    ApplyUndeclaredDatum = () => waterLevel.WaterLevelApplyUndeclaredDatum,
                    SourceVersion = addins.Version,
                    OpenSource = input => Open(input, addins, sp.GetRequiredService<NmeaLineHub>(), time, sp.GetRequiredService<ILoggerFactory>()),
                    Time = time,
                    Logger = sp.GetRequiredService<ILogger<SonarService>>(),
                });
        });
        services.AddSingleton<ISonarDepths>(sp => sp.GetRequiredService<SonarService>());
        services.AddSingleton(sp => new SonarAlertService(
            sp.GetRequiredService<SonarService>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            position => CentreOn(sp, position),
            UiThread.Post,
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new SonarInputsViewModel(
            sp.GetRequiredService<SonarState>(),
            sp.GetRequiredService<SonarService>(),
            sp.GetRequiredService<SonarAddins>(),
            sp.GetRequiredService<IAddinReviewShell>(),
            () => sp.GetRequiredService<IFileDialogService>().OpenSonarRecordingAsync(MainTopLevel()),
            () => ShowInputs(sp),
            UiThread.Post));
        services.AddSingleton(sp => new SonarPanelViewModel(
            sp.GetRequiredService<SonarState>(),
            sp.GetRequiredService<SonarService>(),
            sp.GetRequiredService<IMarinerSettingsProvider>(),
            sp.GetRequiredService<SonarInputsViewModel>(),
            position => CentreOn(sp, position),
            UiThread.Post));
        return services;
    }

    /// <summary>Makes the source of a live input.</summary>
    /// <param name="input">The input.</param>
    /// <param name="addins">The add-ins and remote endpoints.</param>
    /// <param name="lines">The NMEA 0183 connections, shared with AIS and position.</param>
    /// <param name="time">The clock.</param>
    /// <param name="loggers">Makes the loggers.</param>
    /// <returns>The source, or <see langword="null"/> when its address isn't understood.</returns>
    /// <exception cref="InvalidOperationException">An add-in can't be used as it is; the message is for the user.</exception>
    internal static ISonarSource? Open(SonarInput input, SonarAddins addins, NmeaLineHub lines, TimeProvider time, ILoggerFactory loggers)
    {
        if (SonarInput.AddressError(input.Kind, input.Address) is not null)
            return null;
        return input.Kind switch
        {
            SonarInputKind.PingFrames => PacketSonarSource.ForPingFrames(
                input.Id, input.DisplayName, input.Address, time, logger: loggers.CreateLogger<PacketSonarSource>()),
            SonarInputKind.Nmea when lines.GetOrCreate(input.Address) is { } source => new NmeaDepthSonarSource(
                input.Id, input.DisplayName, source, time, logger: loggers.CreateLogger<NmeaDepthSonarSource>()),
            SonarInputKind.Addin or SonarInputKind.Remote => addins.Open(input),
            _ => null,
        };
    }

    // Opens Settings > Vessels at the list.
    private static void ShowInputs(IServiceProvider services)
    {
        services.GetRequiredService<ShellLayoutViewModel>().SelectTab("Settings");
        services.GetRequiredService<SettingsViewModel>().ShowSetting(SettingsCategory.Vessels, "SonarInputs");
    }

    private static TopLevel? MainTopLevel() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ? window : null;

    private static void CentreOn(IServiceProvider services, DataModel.GeoPosition position) =>
        services.GetRequiredService<ICapabilityAccessor<IMapViewportController>>().Current
            ?.CenterOn(position.Latitude, position.Longitude);
}
