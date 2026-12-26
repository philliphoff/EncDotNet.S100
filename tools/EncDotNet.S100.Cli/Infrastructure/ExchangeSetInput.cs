using System.IO.Compression;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Classifies a CLI path argument as an S-100 exchange set — a directory
/// containing a top-level <c>CATALOG.XML</c>, a <c>CATALOG.XML</c> file, or a
/// <c>.zip</c> archive whose root holds a <c>CATALOG.XML</c> — and opens the
/// appropriate <see cref="IAssetSource"/> for verification.
/// </summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 17. Mirrors the viewer's exchange-set detection so
/// the <c>s100 validate</c> command can integrity-check whole exchange sets in
/// addition to single datasets.
/// </remarks>
internal static class ExchangeSetInput
{
    /// <summary>The catalogue filename, matched case-insensitively.</summary>
    private const string CatalogueFileName = "CATALOG.XML";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> looks like an
    /// exchange set (without opening it), so a caller can route it away from the
    /// single-dataset path.
    /// </summary>
    public static bool LooksLikeExchangeSet(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        if (Directory.Exists(path))
            return FindCatalogueInDirectory(path) is not null;

        if (IsCatalogueFileName(Path.GetFileName(path)) && File.Exists(path))
            return true;

        return IsZipPath(path) && File.Exists(path) && ZipContainsRootCatalogue(path);
    }

    /// <summary>
    /// Opens the exchange set at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">A directory, <c>CATALOG.XML</c> file, or <c>.zip</c> archive.</param>
    /// <returns>
    /// The opened <see cref="IAssetSource"/>, the source-relative catalogue path,
    /// and a short human-readable kind (<c>folder</c>, <c>catalogue</c>, or
    /// <c>zip</c>). The caller owns disposing the returned source.
    /// </returns>
    /// <exception cref="FileNotFoundException">No catalogue was found.</exception>
    public static (IAssetSource Source, string CataloguePath, string Kind) Open(string path)
    {
        if (Directory.Exists(path))
        {
            var catalogue = FindCatalogueInDirectory(path)
                ?? throw new FileNotFoundException(
                    $"No {CatalogueFileName} found in folder: {path}");
            return (FileSystemAssetSource.Create(path), Path.GetFileName(catalogue), "folder");
        }

        if (IsCatalogueFileName(Path.GetFileName(path)) && File.Exists(path))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            return (FileSystemAssetSource.Create(directory), Path.GetFileName(path), "catalogue");
        }

        if (IsZipPath(path) && File.Exists(path))
        {
            var entryName = FindRootCatalogueEntry(path)
                ?? throw new FileNotFoundException(
                    $"No root {CatalogueFileName} found in archive: {path}");
            // Shared for deletion, so the archive can be replaced (moved over) on
            // Windows while a server has it open.
            var archive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                return (ZipAssetSource.Create(archive), entryName, "zip");
            }
            catch
            {
                archive.Dispose();
                throw;
            }
        }

        throw new FileNotFoundException($"Not an S-100 exchange set: {path}");
    }

    /// <summary>
    /// Finds the exchange set at <paramref name="path"/> for
    /// <c>s100 validate</c>, or returns <see langword="null"/>. Unlike
    /// <see cref="LooksLikeExchangeSet"/> it also finds the catalogue in an
    /// <c>S100_ROOT</c> folder, where S-100 Part 17 §17-4.2 puts it
    /// (<see cref="ExchangeSetRoot"/>).
    /// </summary>
    /// <param name="path">A directory, catalogue file, or <c>.zip</c> archive.</param>
    public static ExchangeSetLocation? Locate(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        if (File.Exists(path) && ExchangeSetRoot.IsCatalogueName(Path.GetFileName(path)))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? Path.GetFullPath(".");
            return new(() => FileSystemAssetSource.Create(directory), Path.GetFileName(path), "catalogue", FolderNameOf(directory));
        }

        if (ExchangeSetRoot.FindInFolder(path) is { } folder)
            return new(() => FileSystemAssetSource.Create(folder.BasePath), folder.CatalogueName, "folder", FolderNameOf(folder.BasePath));

        return IsZipPath(path) && ExchangeSetRoot.FindInZip(path) is { } archive
            ? new(() => ZipAssetSource.Create(path, archive.BasePath), archive.CatalogueName, "zip", archive.BasePath.TrimEnd('/', '\\'))
            : null;
    }

    private static string FolderNameOf(string directory) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));

    private static bool IsCatalogueFileName(string? name) =>
        string.Equals(name, CatalogueFileName, StringComparison.OrdinalIgnoreCase);

    private static bool IsZipPath(string path) =>
        string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase);

    private static string? FindCatalogueInDirectory(string folderPath)
    {
        try
        {
            return Directory
                .EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => IsCatalogueFileName(Path.GetFileName(f)));
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static bool ZipContainsRootCatalogue(string zipPath) =>
        FindRootCatalogueEntry(zipPath) is not null;

    private static string? FindRootCatalogueEntry(string zipPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            return archive.Entries.FirstOrDefault(IsRootCatalogueEntry)?.FullName;
        }
        catch (InvalidDataException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static bool IsRootCatalogueEntry(ZipArchiveEntry entry)
    {
        var name = entry.FullName;
        if (name.Contains('/') || name.Contains('\\'))
            return false;
        return IsCatalogueFileName(name);
    }

    /// <summary>The S-57 / S-63 exchange-set catalogue filename, matched case-insensitively.</summary>
    private const string S57CatalogueFileName = "CATALOG.031";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> looks like an
    /// <em>S-57</em> exchange set — a directory containing a top-level
    /// <c>CATALOG.031</c>, or a <c>CATALOG.031</c> file itself. The S-57 verifier
    /// is directory-rooted, so (unlike the S-100 path) ZIP archives are not
    /// accepted here.
    /// </summary>
    public static bool LooksLikeS57ExchangeSet(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        if (Directory.Exists(path))
            return FindS57CatalogueInDirectory(path) is not null;

        return IsS57CatalogueFileName(Path.GetFileName(path)) && File.Exists(path);
    }

    /// <summary>
    /// Resolves the root directory of the S-57 exchange set at
    /// <paramref name="path"/> (the folder that contains <c>CATALOG.031</c>),
    /// which is what <see cref="EncDotNet.S100.Datasets.S57.S57ExchangeSetVerification"/>
    /// expects.
    /// </summary>
    /// <exception cref="FileNotFoundException">No <c>CATALOG.031</c> was found.</exception>
    public static string ResolveS57Root(string path)
    {
        if (Directory.Exists(path))
        {
            if (FindS57CatalogueInDirectory(path) is null)
                throw new FileNotFoundException(
                    $"No {S57CatalogueFileName} found in folder: {path}");
            return Path.GetFullPath(path);
        }

        if (IsS57CatalogueFileName(Path.GetFileName(path)) && File.Exists(path))
            return Path.GetDirectoryName(Path.GetFullPath(path))!;

        throw new FileNotFoundException($"Not an S-57 exchange set: {path}");
    }

    private static bool IsS57CatalogueFileName(string? name) =>
        string.Equals(name, S57CatalogueFileName, StringComparison.OrdinalIgnoreCase);

    private static string? FindS57CatalogueInDirectory(string folderPath)
    {
        try
        {
            return Directory
                .EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => IsS57CatalogueFileName(Path.GetFileName(f)));
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }
}

/// <summary>An exchange set found by <see cref="ExchangeSetInput.Locate"/>.</summary>
/// <param name="Open">Opens the folder or archive that holds the catalogue. The caller owns the source.</param>
/// <param name="CatalogueName">The catalogue's file name in that source.</param>
/// <param name="Kind">A short name for reports: <c>folder</c>, <c>catalogue</c> or <c>zip</c>.</param>
/// <param name="FolderName">The name of the folder that holds the catalogue, or empty at the top of an archive.</param>
internal sealed record ExchangeSetLocation(Func<IAssetSource> Open, string CatalogueName, string Kind, string FolderName);
