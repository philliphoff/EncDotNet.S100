using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// A dataset file inside an <see cref="IAssetSource"/>: a file of an exchange
/// set (S-100 Part 17), read from its folder or ZIP archive, or through a
/// decorator such as one that decrypts it.
/// </summary>
/// <param name="Source">
/// The source holding the file. It is borrowed: the owner keeps it open while
/// the dataset is in use.
/// </param>
/// <param name="RelativePath">The file's path relative to <paramref name="Source"/>.</param>
public sealed record DatasetSourceFile(IAssetSource Source, string RelativePath);
