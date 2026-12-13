using System.Text.Json;
using System.Text.Json.Serialization;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Declarative drop-in manifest (<c>addin.json</c>) describing a local
/// out-of-process gRPC add-in executable discovered on disk.
/// </summary>
public sealed class AddinManifestFile
{
    /// <summary>Stable dotted identifier of the add-in (for example <c>"acme.spire-ais"</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Optional human-readable display name shown before the process starts.</summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Executable command or path relative to the manifest directory (for
    /// example <c>"dotnet"</c>, <c>"python3"</c>, or <c>"./my-addin"</c>).
    /// </summary>
    public required string Executable { get; init; }

    /// <summary>Optional arguments passed ahead of the host's <c>--uds &lt;path&gt;</c> flags.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Optional working directory relative to the manifest directory.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>Optional capability hints declared statically before process launch (e.g. <c>"ais.provider.v1"</c>).</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>Optional environment variables to pass to the add-in process.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Optional relative priority rank when multiple providers supply the same capability.</summary>
    public int Priority { get; init; }

    /// <summary>Directory containing the loaded <c>addin.json</c> file, populated by <see cref="Load"/>.</summary>
    [JsonIgnore]
    public string? ManifestDirectory { get; init; }

    /// <summary>Loads and validates an <c>addin.json</c> manifest file from disk.</summary>
    /// <param name="manifestPath">Full path to <c>addin.json</c>.</param>
    public static AddinManifestFile Load(string manifestPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        var fullPath = Path.GetFullPath(manifestPath);
        var json = File.ReadAllText(fullPath);
        var parsed = JsonSerializer.Deserialize(json, AddinManifestJsonContext.Default.AddinManifestDto)
            ?? throw new InvalidDataException($"Add-in manifest '{fullPath}' deserialized to null.");

        if (string.IsNullOrWhiteSpace(parsed.Id))
        {
            throw new InvalidDataException($"Add-in manifest '{fullPath}' is missing required 'id'.");
        }

        if (string.IsNullOrWhiteSpace(parsed.Executable))
        {
            throw new InvalidDataException($"Add-in manifest '{fullPath}' is missing required 'executable'.");
        }

        var directory = Path.GetDirectoryName(fullPath);
        return new AddinManifestFile
        {
            Id = parsed.Id.Trim(),
            DisplayName = parsed.DisplayName,
            Executable = parsed.Executable.Trim(),
            Arguments = parsed.Arguments is { Count: > 0 } args ? [.. args] : [],
            WorkingDirectory = parsed.WorkingDirectory,
            Capabilities = parsed.Capabilities is { Count: > 0 } caps ? [.. caps] : [],
            Environment = parsed.Environment is { Count: > 0 } env
                ? new Dictionary<string, string>(env, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal),
            Priority = parsed.Priority,
            ManifestDirectory = directory,
        };
    }

    /// <summary>Resolves <see cref="Executable"/> against <see cref="ManifestDirectory"/> when it is a relative path.</summary>
    public string ResolveExecutablePath()
    {
        if (Path.IsPathRooted(Executable) || ManifestDirectory is null)
        {
            return Executable;
        }

        // Only resolve relative paths containing directory separators (e.g. "./addin" or "bin/addin");
        // bare command names such as "dotnet" or "python3" stay resolved via PATH.
        if (Executable.Contains(Path.DirectorySeparatorChar) || Executable.Contains(Path.AltDirectorySeparatorChar))
        {
            return Path.GetFullPath(Path.Combine(ManifestDirectory, Executable));
        }

        var candidate = Path.Combine(ManifestDirectory, Executable);
        return File.Exists(candidate) ? Path.GetFullPath(candidate) : Executable;
    }

    /// <summary>Resolves the effective working directory for launching the add-in.</summary>
    public string ResolveWorkingDirectory()
    {
        if (string.IsNullOrWhiteSpace(WorkingDirectory))
        {
            return ManifestDirectory ?? Directory.GetCurrentDirectory();
        }

        if (Path.IsPathRooted(WorkingDirectory) || ManifestDirectory is null)
        {
            return WorkingDirectory;
        }

        return Path.GetFullPath(Path.Combine(ManifestDirectory, WorkingDirectory));
    }
}

internal sealed class AddinManifestDto
{
    public string? Id { get; set; }
    public string? DisplayName { get; set; }
    public string? Executable { get; set; }
    public List<string>? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public List<string>? Capabilities { get; set; }
    public Dictionary<string, string>? Environment { get; set; }
    public int Priority { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AddinManifestDto))]
internal sealed partial class AddinManifestJsonContext : JsonSerializerContext;
