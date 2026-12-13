using System.Security.Cryptography;
using System.Text;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Computes a deterministic SHA-256 content fingerprint over a local add-in's
/// install directory (and any external executable path referenced outside that
/// directory) so the host can detect file changes after user approval.
/// </summary>
public static class AddinFingerprint
{
    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "__pycache__",
        ".pytest_cache",
        ".mypy_cache",
        ".ruff_cache",
    };

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        "Thumbs.db",
        "desktop.ini",
    };

    /// <summary>
    /// Computes the lowercase hex SHA-256 fingerprint for <paramref name="manifest"/>.
    /// Covers every regular file in <see cref="AddinManifestFile.ManifestDirectory"/>
    /// (excluding well-known OS/runtime cache files) plus the resolved executable
    /// file when it lies outside the manifest directory.
    /// </summary>
    /// <param name="manifest">The loaded add-in manifest.</param>
    public static string Compute(AddinManifestFile manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(manifest.ManifestDirectory) || !Directory.Exists(manifest.ManifestDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Add-in '{manifest.Id}' does not have an existing manifest directory to fingerprint.");
        }

        var rootDir = Path.GetFullPath(manifest.ManifestDirectory);
        var entries = new List<(string LogicalPath, string FullPath)>();
        CollectDirectoryFiles(rootDir, rootDir, entries);

        var resolvedExe = manifest.ResolveExecutablePath();
        if (Path.IsPathRooted(resolvedExe)
            && File.Exists(resolvedExe)
            && !IsInsideDirectory(rootDir, resolvedExe))
        {
            entries.Add(($"__external_exe__/{Path.GetFullPath(resolvedExe).Replace('\\', '/')}", Path.GetFullPath(resolvedExe)));
        }

        // Also hash any rooted file paths explicitly passed as arguments (for example
        // `dotnet /path/to/MyAddin.dll`) so tampering with the launched assembly invalidates trust.
        for (var i = 0; i < manifest.Arguments.Count; i++)
        {
            var arg = manifest.Arguments[i];
            if (Path.IsPathRooted(arg)
                && File.Exists(arg)
                && !IsInsideDirectory(rootDir, arg))
            {
                var fullArg = Path.GetFullPath(arg);
                entries.Add(($"__external_arg_{i}__/{fullArg.Replace('\\', '/')}", fullArg));
            }
        }

        entries.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.LogicalPath, b.LogicalPath));

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        Span<byte> lengthBytes = stackalloc byte[sizeof(long)];

        foreach (var (logicalPath, fullPath) in entries)
        {
            var pathBytes = Encoding.UTF8.GetBytes(logicalPath);
            BitConverter.TryWriteBytes(lengthBytes, (long)pathBytes.Length);
            sha.AppendData(lengthBytes);
            sha.AppendData(pathBytes);

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            BitConverter.TryWriteBytes(lengthBytes, stream.Length);
            sha.AppendData(lengthBytes);

            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                sha.AppendData(buffer, 0, read);
            }
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static void CollectDirectoryFiles(string rootDir, string currentDir, List<(string LogicalPath, string FullPath)> entries)
    {
        foreach (var file in Directory.EnumerateFiles(currentDir))
        {
            var name = Path.GetFileName(file);
            if (ExcludedFileNames.Contains(name))
            {
                continue;
            }

            var relative = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            entries.Add((relative, Path.GetFullPath(file)));
        }

        foreach (var subDir in Directory.EnumerateDirectories(currentDir))
        {
            var name = Path.GetFileName(subDir);
            if (ExcludedDirectoryNames.Contains(name))
            {
                continue;
            }

            var info = new DirectoryInfo(subDir);
            // Do not recurse across directory symlinks/junctions to avoid loops or escaping the add-in root.
            if (info.LinkTarget is not null)
            {
                continue;
            }

            CollectDirectoryFiles(rootDir, subDir, entries);
        }
    }

    private static bool IsInsideDirectory(string rootDir, string candidatePath)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir)) + Path.DirectorySeparatorChar;
        var fullCandidate = Path.GetFullPath(candidatePath);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return fullCandidate.StartsWith(fullRoot, comparison);
    }
}
