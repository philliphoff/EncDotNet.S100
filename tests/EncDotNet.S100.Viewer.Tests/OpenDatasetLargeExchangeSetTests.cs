using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Mutable;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.LazyLoading;
using EncDotNet.S100.Viewer.Services.McpCapabilities;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S57.ExchangeSets;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <c>open_dataset</c> on S-57 exchange sets above
/// <see cref="LazyLoadOptions.CellThreshold"/>, whose cells are registered and
/// read only when the map shows them, through the real open path.
/// </summary>
public sealed class OpenDatasetLargeExchangeSetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("s57-large-").FullName;
    private readonly FakeDatasetLoaderService _loader = new();
    private readonly FakeDatasetCatalog _catalog = new();
    private readonly DatasetsViewModel _datasets;
    private readonly ExchangeSetLazyLoadCoordinator _coordinator;
    private readonly ExchangeSetService _service;

    public OpenDatasetLargeExchangeSetTests()
    {
        _datasets = new DatasetsViewModel(_loader);
        _coordinator = new ExchangeSetLazyLoadCoordinator(
            new FakeViewportSet(), (_, _) => Task.CompletedTask, _ => { },
            options: null,
            marshal: null,
            hasVisibleTileWork: null,
            unloadMany: null,
            planners: null);
        _service = new ExchangeSetService(
            _datasets, Notifications.TestNotifications.Create(), _coordinator, metadataReader: null, s57CatalogCache: null);
    }

    public void Dispose()
    {
        _service.Dispose();
        _coordinator.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task A_set_above_the_threshold_opens_and_says_its_cells_are_read_on_demand()
    {
        var count = _coordinator.Options.CellThreshold + 1;
        WriteSet(count, writeCells: true);

        var value = Assert.IsType<ToolResult<OpenDatasetResult>.OkResult>(await OpenAsync()).Value;

        Assert.Equal("exchangeSet", value.Kind);
        Assert.Equal(0, value.Count);
        Assert.Equal(count, value.Deferred);
        Assert.Contains("read on demand", value.Note);
        Assert.False(value.TimedOut);
        Assert.Equal(count, _datasets.Entries.Count);
        Assert.All(_datasets.Entries, e => Assert.True(e.IsDeferred));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)] // listed in the catalogue, but none of the files is there
    public async Task A_set_with_no_cell_to_portray_fails(int listed)
    {
        WriteSet(listed, writeCells: false);

        var error = Assert.IsType<DatasetLoadFailed>(
            Assert.IsType<ToolResult<OpenDatasetResult>.ErrResult>(await OpenAsync()).Error);

        Assert.Contains("no datasets the host can portray", error.Reason);
        Assert.Contains("No renderable cells", error.Reason);
        Assert.Empty(_datasets.Entries);
    }

    private Task<ToolResult<OpenDatasetResult>> OpenAsync()
    {
        var gateway = new DatasetLoadGateway(_datasets, _loader, _service, work => work());
        var catalog = new ViewerMutableDatasetCatalog(_catalog, gateway, quietMs: 50, maxWaitMs: 1000);
        return new OpenDatasetTool(catalog).InvokeAsync(
            new OpenDatasetRequest(_root), TestContext.Current.CancellationToken);
    }

    /// <summary>Writes a <c>CATALOG.031</c> listing synthetic ENC cells and, optionally, the cells.</summary>
    private void WriteSet(int count, bool writeCells)
    {
        var entries = new List<S57CatalogEntry>();
        for (var i = 0; i < count; i++)
        {
            var name = $"GB5X{i:D4}";
            if (writeCells)
            {
                var directory = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
                SyntheticAmlCell.Write(directory, $"{name}.000", new SyntheticAmlCell.Options
                {
                    ProductSpecification = 1, // ENC
                    IntendedUsage = 5,
                });
            }

            entries.Add(new S57CatalogEntry
            {
                RecordName = "CD",
                RecordId = (uint)(i + 1),
                FileName = $"{name}\\{name}.000",
                Volume = "V01X01",
                Implementation = "BIN",
                SouthernmostLatitude = SyntheticAmlCell.South,
                WesternmostLongitude = SyntheticAmlCell.West,
                NorthernmostLatitude = SyntheticAmlCell.North,
                EasternmostLongitude = SyntheticAmlCell.East,
            });
        }

        S57CatalogWriter.WriteToFile(Path.Combine(_root, "CATALOG.031"), new S57Catalog { Entries = entries });
    }
}
