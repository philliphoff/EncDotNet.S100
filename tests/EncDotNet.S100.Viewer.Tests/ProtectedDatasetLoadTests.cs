using EncDotNet.S100.Collections.Indexing;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Protected exchange sets (S-100 Edition 5.2.1 Part 15) opened through the
/// real <see cref="DatasetLoaderService"/>, which parses the decrypted datasets.
/// </summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed class ProtectedDatasetLoadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("protected-loader-").FullName;
    private readonly DatasetProcessorOwner _owner = new();
    private readonly TestTime _time = new();
    private readonly CollectionLibrary _library;
    private readonly DatasetLoaderService _loader;
    private readonly DatasetsViewModel _datasets;
    private readonly ViewerSettings _settings;
    private readonly MapViewsTests.FakeMapView _map = new("map-1");

    public ProtectedDatasetLoadTests()
    {
        _settings = new ViewerSettings { SettingsFilePath = Path.Combine(_dir, "settings.json") };
        var portrayals = new PortrayalCatalogueManager();
        _library = new CollectionLibrary(
            new CollectionIndexer([]),
            new CollectionLibraryOptions(Path.Combine(_dir, "collections.json"), Path.Combine(_dir, "index-cache")));
        _loader = new DatasetLoaderService(
            _settings,
            portrayals,
            TestCatalogues.Registry(_settings, portrayals),
            new DatasetPipelineFactory(
                portrayals,
                TestLuaEngine.Create(),
                new ProjNetCrsTransformFactory(),
                new FeatureCatalogueManager(),
                new DisplayPlaneAuthorityProvider()),
            new StubRecentFilesService(),
            _library,
            MapPresentationState.Default,
            _time,
            Notifications.TestNotifications.Create(),
            _owner,
            renderActivityMonitor: null,
            timeProgress: null,
            cellScenes: null);
        _time.Views.Add(_map);
        _loader.Initialize(_time.Views, options: null);
        _datasets = new DatasetsViewModel(_loader);
    }

    public void Dispose()
    {
        _owner.Dispose();
        _library.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task A_protected_cell_is_parsed_and_kept_in_memory()
    {
        using var service = Service("Protected-Basic", out var folder);

        var result = await service.OpenAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((2, 0), (result.Loaded, result.SkippedUnsupported));
        Assert.All(_datasets.Entries, e => Assert.True(e.IsLoaded, e.DisplayName));
        foreach (var entry in _datasets.Entries)
        {
            Assert.True(_owner.TryAcquire(entry.Id, out var lease));
            using (lease)
                Assert.Equal(entry.ProductSpec == "S-101", DatasetPersistence.IsMemoryOnly(lease.Processor));
        }
    }

    [Fact]
    public async Task A_wrong_system_id_leaves_only_the_readable_dataset()
    {
        using var service = Service("Protected-WrongHardwareId", out var folder);

        var result = await service.OpenAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

        var entry = Assert.Single(_datasets.Entries);
        Assert.Equal("S-102", entry.ProductSpec);
        Assert.True(entry.IsLoaded);
        Assert.Contains(Strings.ProtectedData_WrongKey, Assert.Single(result.SkipMessages), StringComparison.Ordinal);
    }

    private ExchangeSetService Service(string name, out string folder)
    {
        folder = LibraryTestContext.Datasets("ExchangeSets", name);
        var testOnly = Path.Combine(folder, "TEST-ONLY");
        var schemeAdministrators = new SchemeAdministratorStore(_settings);
        schemeAdministrators.Add(
            [.. SchemeAdministratorRoots.LoadFile(Path.Combine(testOnly, "scheme-administrator.crt"))], "Test SA", DateTimeOffset.UnixEpoch);
        var keyring = new ProtectedDataKeyring(_settings, new InMemorySecretStore(), schemeAdministrators, _ => null);
        keyring.Add(HardwareId.Parse(File.ReadAllText(Path.Combine(testOnly, "hardware-id.txt")).Trim()), "Test", DateTimeOffset.UnixEpoch);
        return new ExchangeSetService(_datasets, Notifications.TestNotifications.Create(),
            lazyCoordinator: null, metadataReader: null, s57CatalogCache: null,
            schemeAdministrators: schemeAdministrators, protectedData: keyring);
    }
}
