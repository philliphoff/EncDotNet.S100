using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>SoundCharts' own service registrations, built as the app builds them.</summary>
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
        var services = App.ConfigureServices();

        var alerts = await Task.Run(services.GetRequiredService<ITrafficAlertService>, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.NotNull(alerts);
        Assert.NotNull(services.GetRequiredService<WatchPanelViewModel>());
    }
}
