using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Discovers drop-in out-of-process add-in manifests (<c>addin.json</c>) under
/// one or more search directories.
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
    /// <param name="capabilityFilter">Optional capability identifier filter (e.g. <c>"ais.provider.v1"</c>).</param>
    /// <param name="logger">Optional logger for malformed manifests.</param>
    public static IReadOnlyList<AddinManifestFile> Discover(
        IEnumerable<string> searchDirectories,
        string? capabilityFilter = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(searchDirectories);
        logger ??= NullLogger.Instance;

        var discovered = new Dictionary<string, AddinManifestFile>(StringComparer.OrdinalIgnoreCase);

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
                candidateFiles.Add(direct);
            }

            foreach (var subDir in Directory.EnumerateDirectories(root))
            {
                var nested = Path.Combine(subDir, ManifestFileName);
                if (File.Exists(nested))
                {
                    candidateFiles.Add(nested);
                }
            }

            foreach (var file in candidateFiles)
            {
                try
                {
                    var manifest = AddinManifestFile.Load(file);
                    if (capabilityFilter is not null
                        && manifest.Capabilities.Count > 0
                        && !manifest.Capabilities.Contains(capabilityFilter, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    discovered.TryAdd(manifest.Id, manifest);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    logger.LogWarning(ex, "Skipping invalid add-in manifest at {Path}.", file);
                }
            }
        }

        return [.. discovered.Values.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)];
    }
}
