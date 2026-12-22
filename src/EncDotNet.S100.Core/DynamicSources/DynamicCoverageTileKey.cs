namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Identifies a fixed-size spatial tile within a tiled
/// <see cref="IDynamicCoverageSource"/> grid.
/// </summary>
/// <param name="TileX">
/// Column tile index along the grid's east–west axis. Tile <c>TileX</c>
/// contains global cell columns
/// <c>[TileX * TileSize, (TileX + 1) * TileSize)</c>.
/// </param>
/// <param name="TileY">
/// Row tile index along the grid's south–north axis. Tile <c>TileY</c>
/// contains global cell rows
/// <c>[TileY * TileSize, (TileY + 1) * TileSize)</c>.
/// </param>
public readonly record struct DynamicCoverageTileKey(long TileX, long TileY);
