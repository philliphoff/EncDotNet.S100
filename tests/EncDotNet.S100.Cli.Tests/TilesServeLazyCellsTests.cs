using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using EncDotNet.S100.Rendering.Scene;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for <c>s100 tiles serve</c> opening chart cells on demand (issue
/// #1933): the cells are indexed and closed at start-up, a block opens only
/// the cells that reach it and draw at its zoom, the tiles are those an export
/// of every cell draws, and a block too heavy for the budget answers 503.
/// </summary>
public sealed class TilesServeLazyCellsTests : IDisposable
{
    // A coarse cell filled with land, a fine cell inside it that draws nothing
    // (so it hides the coarse land under its coverage while it draws), and a
    // cell far to the east.
    private static readonly SyntheticS101Cell.Box CoarseBox = new(10.0, 50.0, 10.2, 50.2);
    private static readonly SyntheticS101Cell.Box FineBox = new(10.05, 50.05, 10.15, 50.15);
    private static readonly SyntheticS101Cell.Box FarBox = new(12.0, 50.0, 12.2, 50.2);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "tiles-lazy-cells-" + Guid.NewGuid().ToString("N"));
    private readonly string _cells;

    public TilesServeLazyCellsTests()
    {
        _cells = Path.Combine(_root, "cells");
        Directory.CreateDirectory(_cells);
        SyntheticS101Cell.Write(_cells, "101AA00COARSE.000", CoarseBox, minimumDisplayScale: 90_000, land: CoarseBox);
        SyntheticS101Cell.Write(_cells, "101AA00FINE.000", FineBox, minimumDisplayScale: 45_000, land: null);
        SyntheticS101Cell.Write(_cells, "101AA00FAR.000", FarBox, minimumDisplayScale: 90_000, land: FarBox);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private RenderedTileSource OpenRendered()
    {
        var settings = new TilesServeCommand.Settings
        {
            Input = _cells,
            MinZoom = 12,
            MaxZoom = 13,
            Parallel = 2,
        };
        Assert.True(settings.Validate().Successful);
        Assert.Equal(0, TilesServeCommand.OpenRendered(settings, out var source));
        return source!;
    }

    private static (int X, int Y) TileAt(int zoom, double longitude, double latitude)
    {
        var (worldX, worldY) = WebMercator.FromLonLat(longitude, latitude);
        double size = XyzTileGrid.TileWorldSize(zoom);
        return ((int)Math.Floor((worldX + XyzTileGrid.Extent) / size), (int)Math.Floor((XyzTileGrid.Extent - worldY) / size));
    }

    [Fact]
    public void Chart_cells_are_indexed_and_closed_before_serving()
    {
        using var source = OpenRendered();

        Assert.Equal(3, source.Session.Datasets.Count);
        Assert.All(source.Session.Datasets, d => Assert.True(d.IsCell));
        Assert.Equal(0, source.Session.Cells.Count);
        Assert.Equal(0, source.Session.Cells.Loads);

        // The index carries what the portrayal would: the cell scales and coverage.
        var fine = source.Session.Datasets.Single(d => d.Name == "101AA00FINE.000");
        Assert.Equal(45_000, fine.Cell!.MinimumDisplayScale);
        Assert.Single(fine.Cell.CoverageAreas);
    }

    [Fact]
    public async Task A_block_opens_only_the_cells_that_reach_it()
    {
        using var source = OpenRendered();
        var (x, y) = TileAt(13, 12.1, 50.1);

        Assert.NotNull(await source.ReadAsync(13, x, y, null, null, TestContext.Current.CancellationToken));

        Assert.Equal(1, source.Session.Cells.Loads);
    }

    [Fact]
    public async Task A_cell_past_its_minimum_display_scale_is_not_opened()
    {
        using var source = OpenRendered();

        // Zoom 12 is about 1:88,000 here: past the fine cell's 1:45,000, so
        // only the coarse cell draws there, and only it is opened.
        var (x, y) = TileAt(12, 10.1, 50.1);
        Assert.NotNull(await source.ReadAsync(12, x, y, null, null, TestContext.Current.CancellationToken));
        Assert.Equal(1, source.Session.Cells.Loads);

        // At zoom 13 the fine cell draws too.
        (x, y) = TileAt(13, 10.1, 50.1);
        await source.ReadAsync(13, x, y, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(2, source.Session.Cells.Loads);
    }

    [Fact]
    public async Task Served_tiles_match_an_export_of_every_cell()
    {
        var exported = Path.Combine(_root, "export");
        Assert.Equal(0, CliApp.Build().Run(
            ["tiles", "export", _cells, "-o", exported, "--min-zoom", "12", "--max-zoom", "13", "--skip-empty"], TestContext.Current.CancellationToken));
        var files = Directory.GetFiles(exported, "*.png", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        using var source = OpenRendered();
        foreach (var file in files)
        {
            var parts = Path.GetRelativePath(exported, file).Split(Path.DirectorySeparatorChar);
            int zoom = int.Parse(parts[0], CultureInfo.InvariantCulture);
            int x = int.Parse(parts[1], CultureInfo.InvariantCulture);
            int y = int.Parse(Path.GetFileNameWithoutExtension(parts[2]), CultureInfo.InvariantCulture);
            Assert.Equal(File.ReadAllBytes(file), await source.ReadAsync(zoom, x, y, null, null, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void The_budget_must_be_at_least_one_megabyte()
    {
        var settings = new TilesServeCommand.Settings { Input = _cells, DatasetMemoryMegabytes = 0 };
        var result = settings.Validate();
        Assert.False(result.Successful);
        Assert.Contains("--dataset-memory-mb", result.Message, StringComparison.Ordinal);
    }

    /// <summary>A source whose blocks are too heavy for the budget.</summary>
    private sealed class OverBudgetSource : ITileSource
    {
        public string Path => "over budget";

        public TileImageFormat Format => TileImageFormat.Png;

        public ValueTask<byte[]?> ReadAsync(int zoom, int x, int y, string? palette, DateTime? time, CancellationToken cancellationToken) =>
            throw new DatasetMemoryBudgetException(900L * 1024 * 1024, 512L * 1024 * 1024, 9, "a block at zoom 12");

        public JsonObject ToTileJson(string? palette, DateTime? time = null) => new()
        {
            ["name"] = "Over budget",
            ["minzoom"] = 1,
            ["maxzoom"] = 14,
            ["bounds"] = new JsonArray(-10.0, -5.0, 10.0, 5.0),
            ["tileSize"] = 256,
        };
    }

    [Fact]
    public async Task A_block_too_heavy_for_the_budget_answers_503_naming_the_option()
    {
        var ct = TestContext.Current.CancellationToken;
        var errors = new ErrorLog();
        await using var server = await TileServer.StartAsync(new OverBudgetSource(), IPAddress.Loopback, 0, token: null, cancellationToken: ct, loggers: errors.Loggers);
        using var http = new HttpClient();

        using var response = await http.GetAsync(new Uri(server.BaseUri, "12/2/1.png"), ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.Contains("--dataset-memory-mb", body, StringComparison.Ordinal);
        Assert.Contains("900 MB", body, StringComparison.Ordinal);

        // The report is the message alone, not a stack trace.
        var report = errors.ToString();
        Assert.Contains("--dataset-memory-mb", report, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", report, StringComparison.Ordinal);
    }
}
