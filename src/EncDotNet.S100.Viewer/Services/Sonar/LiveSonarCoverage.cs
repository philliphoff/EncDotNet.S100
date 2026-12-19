using System.Collections.Concurrent;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Pipelines;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>
/// The live swath the maps draw. It stays the same object while the sonar
/// behind it is replaced, so each map registers it once, and it works out the
/// charted depths a difference map needs before the map asks for them, away
/// from the UI thread.
/// </summary>
internal sealed class LiveSonarCoverage : IDynamicCoverageSource
{
    /// <summary>The side of a cell, in Web Mercator metres.</summary>
    public const double CellSize = 4;

    private static readonly DynamicCoverageMetadata NoSource = new ForwardSonarSource(Options()).CoverageMetadata;

    private readonly ConcurrentDictionary<(long X, long Y), float> _references = new();
    private volatile ForwardSonarSource? _source;
    private volatile Func<GeoPosition, float?>? _readReference;
    private volatile bool _needsReferences;

    /// <inheritdoc />
    public string Id => ForwardSonarSourceOptionsId;

    /// <inheritdoc />
    public DynamicCoverageMetadata Metadata => _source?.CoverageMetadata ?? NoSource;

    /// <inheritdoc />
    public IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys => _source?.ActiveTileKeys ?? [];

    /// <inheritdoc />
    public BoundingBox? GeographicExtent => _source?.GeographicExtent;

    private static string ForwardSonarSourceOptionsId { get; } = Options().Id;

    /// <summary>The options every sonar source here starts from.</summary>
    /// <returns>The options.</returns>
    public static ForwardSonarSourceOptions Options() => new()
    {
        GridOptions = new EncDotNet.S100.Datasets.S102.Grids.LiveBathymetryGridOptions { CellSize = CellSize },
    };

    /// <inheritdoc />
    public event EventHandler<DynamicCoverageChangedEventArgs>? Changed;

    /// <inheritdoc />
    public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key) => _source?.GetTileSnapshot(key);

    /// <inheritdoc />
    public DynamicCoverageCellSample? Sample(GeoPosition position) => _source?.Sample(position);

    /// <summary>The charted depth of a cell already worked out, on the sonar's reference; safe and quick on the UI thread.</summary>
    /// <param name="position">The cell's position.</param>
    /// <returns>The depth in metres, or <see langword="null"/> where there's nothing to compare with.</returns>
    public float? ReferenceAt(GeoPosition position) =>
        _references.TryGetValue(KeyOf(position), out var depth) && float.IsFinite(depth) ? depth : null;

    /// <summary>Replaces the sonar behind the swath, and repaints it.</summary>
    /// <param name="source">The sonar, or <see langword="null"/> for none.</param>
    public void SetSource(ForwardSonarSource? source)
    {
        if (ReferenceEquals(_source, source))
            return;
        if (_source is { } old)
            old.CoverageChanged -= OnSourceChanged;
        _source = source;
        _references.Clear();
        if (source is not null)
            source.CoverageChanged += OnSourceChanged;
        Repaint();
    }

    /// <summary>Sets where charted depths come from, after the charts or the water level change.</summary>
    /// <param name="read">Reads the charted depth at a place on the sonar's reference.</param>
    /// <param name="needed">Whether a map shows differences.</param>
    public void SetReferences(Func<GeoPosition, float?>? read, bool needed)
    {
        _readReference = read;
        _needsReferences = needed;
        _references.Clear();
        if (needed)
            Fill(ActiveTileKeys);
        Repaint();
    }

    private void Repaint() => Changed?.Invoke(this, new DynamicCoverageChangedEventArgs(DynamicSourceChangeKind.Reset));

    private void OnSourceChanged(object? sender, DynamicCoverageChangedEventArgs e)
    {
        if (_needsReferences)
            Fill(e.DirtyTiles);
        Changed?.Invoke(this, e);
    }

    // Reads the charted depth of each observed cell not read before.
    private void Fill(IReadOnlyList<DynamicCoverageTileKey> tiles)
    {
        if (_readReference is not { } read)
            return;
        foreach (var key in tiles)
        {
            if (GetTileSnapshot(key) is not { } tile)
                continue;
            var depths = tile.DepthSpan;
            for (var i = 0; i < depths.Length; i++)
            {
                if (float.IsNaN(depths[i]))
                    continue;
                var x = tile.OriginX + (i % tile.TileSize * tile.CellSize);
                var y = tile.OriginY + (i / tile.TileSize * tile.CellSize);
                var cell = KeyOf(x, y);
                if (_references.ContainsKey(cell))
                    continue;
                var (longitude, latitude) = SphericalMercator.ToLonLat(x, y);
                _references[cell] = read(new GeoPosition(latitude, longitude)) ?? float.NaN;
            }
        }
    }

    private static (long X, long Y) KeyOf(GeoPosition position)
    {
        var (x, y) = SphericalMercator.FromLonLat(position.Longitude, position.Latitude);
        return KeyOf(x, y);
    }

    // Cell origins are whole multiples of a cell apart; half a cell of slack absorbs the projection's rounding.
    private static (long X, long Y) KeyOf(double x, double y) =>
        ((long)Math.Floor((x / CellSize) + 0.25), (long)Math.Floor((y / CellSize) + 0.25));
}
