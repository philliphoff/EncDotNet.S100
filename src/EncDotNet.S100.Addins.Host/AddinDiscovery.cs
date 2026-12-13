using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// One <c>addin.json</c> file encountered during discovery, either parsed into
/// an <see cref="AddinManifestFile"/> or recorded with its validation error so
/// callers and UIs can report invalid manifests instead of silently ignoring them.
/// </summary>
public sealed record DiscoveredAddinManifest
{
    /// <summary>Canonical full path to the <c>addin.json</c> file.</summary>
    public required string ManifestPath { get; init; }

    /// <summary>The parsed manifest, or <see langword="null"/> when <see cref="Error"/> is set.</summary>
    public AddinManifestFile? Manifest { get; init; }

    /// <summary>Why the manifest could not be loaded or validated, or <see langword="null"/> when valid.</summary>
    public string? Error { get; init; }

    /// <summary>Whether the manifest is valid.</summary>
    public bool IsValid => Manifest is not null && Error is null;
}

/// <summary>
/// Discovers drop-in out-of-process add-in manifests (<c>addin.json</c>) under
/// one or more search directories without launching any processes.
/// </summary>
public static class AddinDiscovery
{
    /// <summary>Conventional manifest file name inside each add-in directory.</summary>
    public const string ManifestFileName = "addin.json";

    /// <summary>
    /// Scans <paramref name="searchDirectories"/> for immediate child
    /// subdirectories containing <c>addin.json</c> (as well as an
    /// <c>addin.json</c> directly in a search directory). Invalid manifests
    /// are logged and skipped rather than aborting discovery.
    /// </summary>
    /// <param name="searchDirectories">Directories to scan.</param>
    /// <param name="capabilityFilter">
    /// Optional capability identifier filter (for example <c>"ais.provider.v1"</c>).
    /// Only manifests that explicitly declare this capability are returned.
    /// </param>
    /// <param name="logger">Optional logger for malformed manifests.</param>
    public static IReadOnlyList<AddinManifestFile> Discover(
        IEnumerable<string> searchDirectories,
        string? capabilityFilter = null,
        ILogger? logger = null)
    {
        var all = DiscoverAll(searchDirectories, logger);
        var valid = new List<AddinManifestFile>();
        foreach (var item in all)
        {
            if (item.Manifest is not { } manifest)
            {
                continue;
            }

            if (capabilityFilter is not null && !manifest.SupportsCapability(capabilityFilter))
            {
                continue;
            }

            valid.Add(manifest);
        }

        return valid;
    }

    /// <summary>
    /// Scans <paramref name="searchDirectories"/> and returns both valid and
    /// invalid <c>addin.json</c> files found, deduplicating valid manifests by
    /// <see cref="AddinManifestFile.Id"/> (first search directory wins).
    /// </summary>
    /// <param name="searchDirectories">Directories to scan.</param>
    /// <param name="logger">Optional logger for malformed or duplicate manifests.</param>
    public static IReadOnlyList<DiscoveredAddinManifest> DiscoverAll(
        IEnumerable<string> searchDirectories,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(searchDirectories);
        logger ??= NullLogger.Instance;

        var seenPaths = new HashSet<string>(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<DiscoveredAddinManifest>();

        foreach (var root in searchDirectories)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            var candidateFiles = new List<string>();
            var direct = Path.Combine(root, ManifestFileName);
            if (File.Exists(direct))
            {
                candidateFiles.Add(Path.GetFullPath(direct));
            }

            try
            {
                foreach (var subDir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    var nested = Path.Combine(subDir, ManifestFileName);
                    if (File.Exists(nested))
                    {
                        candidateFiles.Add(Path.GetFullPath(nested));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not enumerate add-in directory {Directory}.", root);
            }

            foreach (var file in candidateFiles)
            {
                if (!seenPaths.Add(file))
                {
                    continue;
                }

                try
                {
                    var manifest = AddinManifestFile.Load(file);
                    if (!seenIds.Add(manifest.Id))
                    {
                        logger.LogWarning(
                            "Ignoring duplicate add-in id '{Id}' at {Path}; an earlier search directory already provides it.",
                            manifest.Id,
                            file);
                        continue;
                    }

                    results.Add(new DiscoveredAddinManifest
                    {
                        ManifestPath = file,
                        Manifest = manifest,
                    });
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    logger.LogWarning(ex, "Skipping invalid add-in manifest at {Path}.", file);
                    results.Add(new DiscoveredAddinManifest
                    {
                        ManifestPath = file,
                        Error = ex.Message,
                    });
                }
            }
        }

        return [.. results.OrderBy(r => r.Manifest?.Id ?? r.ManifestPath, StringComparer.OrdinalIgnoreCase)];
    }
}
