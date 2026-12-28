using System.Reflection;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Secom;
using EncDotNet.S100.Viewer.Services.Updates;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Keys;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>SoundCharts' own service registrations, built as the app builds them.</summary>
/// <remarks>
/// Each test disposes its container. Its services have timers that post to the UI
/// thread every minute, and one that outlives the test fails the whole run.
/// </remarks>
public sealed class AppServicesTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("viewer-services-").FullName;

    public AppServicesTests() => App.StartupOptions = new ViewerCommandSettings { DataDir = _data };

    public void Dispose()
    {
        App.StartupOptions = null;
        try { Directory.Delete(_data, recursive: true); }
        catch (IOException) { }
    }

    // Factories that need each other don't throw: the container waits for ever,
    // and SoundCharts never starts (#2048).
    [AvaloniaFact]
    public async Task The_watch_services_can_be_built()
    {
        await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());

        var alerts = await Task.Run(services.GetRequiredService<ITrafficAlertService>, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.NotNull(alerts);
        Assert.NotNull(services.GetRequiredService<WatchPanelViewModel>());
    }

    // The app builds it as it starts, to end an applied set when it closes (#2237).
    [AvaloniaFact]
    public async Task An_input_set_can_be_applied_to_the_apps_own_inputs()
    {
        await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());
        var sets = services.GetRequiredService<InputSetService>();
        var set = new InputSet { Name = "Test", Mode = InputSetMode.Replace };

        await using (await sets.ApplyAsync(set, TestContext.Current.CancellationToken))
        {
            Assert.Same(set, services.GetRequiredService<AisInputService>().AppliedSet);
            Assert.Same(set, services.GetRequiredService<PositionInputService>().AppliedSet);
            Assert.Same(set, services.GetRequiredService<EncDotNet.S100.Viewer.Services.Sonar.SonarState>().AppliedSet);
        }

        Assert.Null(services.GetRequiredService<AisInputService>().AppliedSet);
    }

    // The MCP tool groups resolve the watch services too (#2051). The app
    // builds the host on the UI thread, before the main window.
    [AvaloniaFact]
    public async Task The_mcp_server_host_can_be_built_with_the_watch_tools()
    {
        await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());

        Assert.NotNull(services.GetRequiredService<Services.McpServerHost>());
    }

    // Moving the operational clock must never make an expired certificate look
    // valid, and own ship and the watch must follow it together (#2234).
    [AvaloniaFact]
    public async Task Each_service_keeps_the_right_kind_of_time()
    {
        await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());
        var operational = services.GetRequiredService<AdjustableTimeProvider>();

        Assert.True(operational.IsRealTime);
        Assert.Same(TimeProvider.System, services.GetRequiredService<TimeProvider>());
        Assert.All(
            new Type[]
            {
                typeof(SecomIdentityDirectory),
                typeof(KeysAndCertificatesViewModel),
                typeof(LibraryTreeViewModel), // it makes the certificate details of a SECOM source
                typeof(IUpdateService),
                typeof(FleetSyncService),
                typeof(INotificationService),
            },
            type => Assert.Same(TimeProvider.System, ClockOf(services.GetRequiredService(type))));
        Assert.All(
            new Type[]
            {
                typeof(SteerableOwnShipPositionProvider),
                typeof(AisInputService),
                typeof(PositionInputService),
                typeof(ITrafficAlertService),
                typeof(IFleetAlertService),
                typeof(WatchEncounterService),
                typeof(WatchReportingService),
                typeof(WatchAnchorService),
                typeof(NavigationalWarningsService),
            },
            type => Assert.Same(operational, ClockOf(services.GetRequiredService(type))));
    }

    private static object? ClockOf(object service) =>
        Assert.Single(
            service.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
            field => field.FieldType == typeof(TimeProvider)).GetValue(service);
}
