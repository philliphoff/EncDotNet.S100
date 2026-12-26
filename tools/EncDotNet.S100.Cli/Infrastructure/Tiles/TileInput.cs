using EncDotNet.S100.Datasets.Pipelines.Catalog;

namespace EncDotNet.S100.Cli.Infrastructure.Tiles;

/// <summary>One dataset a <see cref="TileRenderSession"/> opens.</summary>
/// <param name="Path">Its path, which identifies it (<see cref="ResolvedExchangeSetLayer.Path"/> in an exchange set).</param>
/// <param name="Spec">The product it was detected as.</param>
/// <param name="ApplyUpdates">Whether its sibling update files are applied. Those of an exchange set aren't.</param>
/// <param name="SourceFile">Where to read it when it's in an exchange set; <see langword="null"/> to read the file at <paramref name="Path"/>.</param>
internal sealed record TileInput(string Path, string Spec, bool ApplyUpdates, DatasetSourceFile? SourceFile = null);
