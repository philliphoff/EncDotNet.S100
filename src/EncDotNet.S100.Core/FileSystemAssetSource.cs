using System.Diagnostics;
using EncDotNet.S100.Diagnostics;

namespace EncDotNet.S100.Core;

/// <summary>
/// An asset source backed by a local file system directory.
/// </summary>
public sealed class FileSystemAssetSource : IAssetSource
{
    private readonly string _basePath;

    private FileSystemAssetSource(string basePath)
    {
        _basePath = basePath;
    }

    /// <summary>
    /// Creates a <see cref="FileSystemAssetSource"/> rooted at the given directory.
    /// </summary>
    /// <param name="directoryPath">The path to the root directory.</param>
    public static FileSystemAssetSource Create(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(directoryPath);
        return new FileSystemAssetSource(Path.GetFullPath(directoryPath));
    }

    /// <summary>The full path of the root directory relative paths resolve against.</summary>
    public string RootPath => _basePath;

    /// <inheritdoc />
    public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        using var activity = Telemetry.ActivitySource.StartActivity("s100.asset.read");
        activity?.SetTag(TelemetryTags.AssetKind, "file");
        var start = Stopwatch.GetTimestamp();

        string fullPath = Path.GetFullPath(Path.Combine(_basePath, relativePath));

        // Prevent path traversal
        if (!fullPath.StartsWith(_basePath, StringComparison.Ordinal))
        {
            throw new ArgumentException("Path must not navigate outside the base directory.", nameof(relativePath));
        }

        Stream stream = File.OpenRead(fullPath);

        AssetMetrics.ReadDuration.Record(
            (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency,
            new KeyValuePair<string, object?>(TelemetryTags.AssetKind, "file"));

        return Task.FromResult(stream);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Matches each path segment against the directory's entries, ignoring
    /// case; an exact match wins over a case-insensitive one.
    /// </remarks>
    public string? FindPathIgnoringCase(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        var current = _basePath;
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var found = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            if (segment is "." or ".." || !Directory.Exists(current))
                return null;

            string? match = null;
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                var name = Path.GetFileName(entry);
                if (string.Equals(name, segment, StringComparison.Ordinal))
                {
                    match = name;
                    break;
                }

                if (match is null && string.Equals(name, segment, StringComparison.OrdinalIgnoreCase))
                    match = name;
            }

            if (match is null)
                return null;
            found.Add(match);
            current = Path.Combine(current, match);
        }

        return found.Count == 0 ? null : string.Join('/', found);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // No unmanaged resources to release.
    }
}
