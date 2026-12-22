using System.Text.Json;
using System.Text.Json.Serialization;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Declarative configuration option declared in <c>addin.json</c> so the host
/// can preview what an add-in asks for and validate/configure options before
/// launching its process.
/// </summary>
public sealed record AddinManifestOption
{
    /// <summary>Stable option key sent to the add-in in its configuration map.</summary>
    public required string Name { get; init; }

    /// <summary>Human-readable label shown in forms and review prompts.</summary>
    public string? Label { get; init; }

    /// <summary>Optional description explaining what the option controls.</summary>
    public string? Description { get; init; }

    /// <summary>Option value kind (defaults to <see cref="SourceOptionKind.Text"/>).</summary>
    public SourceOptionKind Kind { get; init; } = SourceOptionKind.Text;

    /// <summary>Whether the add-in requires a value for this option.</summary>
    public bool Required { get; init; }

    /// <summary>Allowed values when <see cref="Kind"/> is <see cref="SourceOptionKind.Choice"/>.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Optional non-secret default value used when the user does not set one.</summary>
    public string? DefaultValue { get; init; }
}

/// <summary>
/// Declarative drop-in manifest (<c>addin.json</c>) describing a local
/// out-of-process gRPC add-in discovered on disk. All identity, version,
/// capability, and option metadata required to identify and review an add-in
/// live here so the host never has to start untrusted or unneeded processes.
/// </summary>
public sealed class AddinManifestFile
{
    /// <summary>Stable dotted identifier of the add-in (for example <c>"acme.spire-ais"</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Version of the add-in (for example <c>"1.0.0"</c>).</summary>
    public required string Version { get; init; }

    /// <summary>Protocol major version supported by the add-in (currently <see cref="AddinCapabilities.CurrentProtocolVersion"/>).</summary>
    public uint ProtocolVersion { get; init; } = AddinCapabilities.CurrentProtocolVersion;

    /// <summary>Optional human-readable display name shown before the process starts.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Optional one-line description shown in review dialogs and add-in listings.</summary>
    public string? Description { get; init; }

    /// <summary>Optional self-declared publisher or author name (unverified until code signing is enabled).</summary>
    public string? Publisher { get; init; }

    /// <summary>
    /// Executable command or path relative to the manifest directory (for
    /// example <c>"dotnet"</c>, <c>"python3"</c>, or <c>"./my-addin"</c>).
    /// </summary>
    public required string Executable { get; init; }

    /// <summary>Optional arguments passed ahead of the host's <c>--uds &lt;path&gt;</c> flags.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Optional working directory relative to the manifest directory.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Non-empty list of capability service identifiers offered by this add-in
    /// (for example <c>"ais.provider.v1"</c>). Required so hosts know which
    /// add-ins provide a service without instantiating them.
    /// </summary>
    public required IReadOnlyList<string> Capabilities { get; init; }

    /// <summary>
    /// Host-context services the add-in reads from the host, such as
    /// <see cref="AddinHostServices.OwnShipV1"/>. Each one is a permission the
    /// user grants when allowing the add-in. Empty when it reads none.
    /// </summary>
    public IReadOnlyList<string> HostServices { get; init; } = [];

    /// <summary>Optional configuration options and secrets declared statically for pre-launch review and editing.</summary>
    public IReadOnlyList<AddinManifestOption> Options { get; init; } = [];

    /// <summary>Optional static environment variables to pass to the add-in process.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Directory containing the loaded <c>addin.json</c> file, populated by <see cref="Load"/>.</summary>
    [JsonIgnore]
    public string? ManifestDirectory { get; init; }

    /// <summary>Full path to the loaded <c>addin.json</c> file, populated by <see cref="Load"/>.</summary>
    [JsonIgnore]
    public string? ManifestPath { get; init; }

    /// <summary>Whether <paramref name="capability"/> is declared in <see cref="Capabilities"/>.</summary>
    /// <param name="capability">The capability identifier to check.</param>
    public bool SupportsCapability(string capability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        return Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase);
    }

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

        var id = parsed.Id.Trim();
        if (!AddinIdentifiers.IsValid(id))
        {
            throw new InvalidDataException(
                $"Add-in manifest '{fullPath}' has invalid id '{id}'. Use letters, digits, '.', '-', or '_'.");
        }

        if (string.IsNullOrWhiteSpace(parsed.Version))
        {
            throw new InvalidDataException($"Add-in manifest '{fullPath}' is missing required 'version'.");
        }

        var protocolVersion = parsed.ProtocolVersion ?? AddinCapabilities.CurrentProtocolVersion;
        if (protocolVersion != AddinCapabilities.CurrentProtocolVersion)
        {
            throw new InvalidDataException(
                $"Add-in manifest '{fullPath}' requires protocol version {protocolVersion}, but this host supports version {AddinCapabilities.CurrentProtocolVersion}.");
        }

        if (string.IsNullOrWhiteSpace(parsed.Executable))
        {
            throw new InvalidDataException($"Add-in manifest '{fullPath}' is missing required 'executable'.");
        }

        var capabilities = parsed.Capabilities?
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

        if (capabilities.Length == 0)
        {
            throw new InvalidDataException(
                $"Add-in manifest '{fullPath}' must declare at least one service in 'capabilities'.");
        }

        var hostServices = ParseHostServices(parsed.HostServices, fullPath);
        var options = ParseOptions(parsed.Options, fullPath);

        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parsed.Environment is { Count: > 0 })
        {
            foreach (var (key, value) in parsed.Environment)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue;
                }

                var trimmedKey = key.Trim();
                if (IsReservedHostEnvironmentVariable(trimmedKey))
                {
                    throw new InvalidDataException(
                        $"Add-in manifest '{fullPath}' cannot set reserved host environment variable '{trimmedKey}'.");
                }

                env[trimmedKey] = value ?? string.Empty;
            }
        }

        var directory = Path.GetDirectoryName(fullPath);
        return new AddinManifestFile
        {
            Id = id,
            Version = parsed.Version.Trim(),
            ProtocolVersion = protocolVersion,
            DisplayName = string.IsNullOrWhiteSpace(parsed.DisplayName) ? null : parsed.DisplayName.Trim(),
            Description = string.IsNullOrWhiteSpace(parsed.Description) ? null : parsed.Description.Trim(),
            Publisher = string.IsNullOrWhiteSpace(parsed.Publisher) ? null : parsed.Publisher.Trim(),
            Executable = parsed.Executable.Trim(),
            Arguments = parsed.Arguments is { Count: > 0 } args ? [.. args] : [],
            WorkingDirectory = string.IsNullOrWhiteSpace(parsed.WorkingDirectory) ? null : parsed.WorkingDirectory.Trim(),
            Capabilities = capabilities,
            HostServices = hostServices,
            Options = options,
            Environment = env,
            ManifestDirectory = directory,
            ManifestPath = fullPath,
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

    private static IReadOnlyList<string> ParseHostServices(List<string>? rawServices, string fullPath)
    {
        if (rawServices is not { Count: > 0 })
        {
            return [];
        }

        var result = new List<string>(rawServices.Count);
        foreach (var raw in rawServices)
        {
            var id = raw?.Trim();
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            if (id.Contains(AddinHostServices.ScopeSeparator, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Add-in manifest '{fullPath}' names host service '{id}' with a scope; scopes aren't supported yet, so list the service alone.");
            }

            if (!AddinHostServices.IsValidId(id))
            {
                throw new InvalidDataException(
                    $"Add-in manifest '{fullPath}' has invalid host service '{id}'. Use an identifier such as '{AddinHostServices.OwnShipV1}'.");
            }

            if (!result.Contains(id, StringComparer.Ordinal))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private static IReadOnlyList<AddinManifestOption> ParseOptions(List<AddinManifestOptionDto>? rawOptions, string fullPath)
    {
        if (rawOptions is not { Count: > 0 })
        {
            return [];
        }

        var result = new List<AddinManifestOption>(rawOptions.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dto in rawOptions)
        {
            if (string.IsNullOrWhiteSpace(dto.Name))
            {
                throw new InvalidDataException($"Add-in manifest '{fullPath}' contains an option with no 'name'.");
            }

            var name = dto.Name.Trim();
            if (!seen.Add(name))
            {
                throw new InvalidDataException($"Add-in manifest '{fullPath}' declares duplicate option '{name}'.");
            }

            var kind = ParseOptionKind(dto.Kind, fullPath, name);
            if (kind == SourceOptionKind.Secret && !string.IsNullOrWhiteSpace(dto.DefaultValue))
            {
                throw new InvalidDataException(
                    $"Add-in manifest '{fullPath}' option '{name}' is a secret and cannot specify 'defaultValue'.");
            }

            if (dto.DefaultValue is not null && SecretReference.IsReference(dto.DefaultValue))
            {
                throw new InvalidDataException(
                    $"Add-in manifest '{fullPath}' option '{name}' cannot use a secret reference as 'defaultValue'.");
            }

            result.Add(new AddinManifestOption
            {
                Name = name,
                Label = string.IsNullOrWhiteSpace(dto.Label) ? null : dto.Label.Trim(),
                Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                Kind = kind,
                Required = dto.Required,
                Choices = dto.Choices is { Count: > 0 } choices ? [.. choices] : [],
                DefaultValue = dto.DefaultValue,
            });
        }

        return result;
    }

    private static SourceOptionKind ParseOptionKind(string? kind, string fullPath, string optionName)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            return SourceOptionKind.Text;
        }

        return kind.Trim().ToLowerInvariant() switch
        {
            "text" or "string" => SourceOptionKind.Text,
            "secret" or "password" => SourceOptionKind.Secret,
            "boolean" or "bool" => SourceOptionKind.Boolean,
            "integer" or "int" => SourceOptionKind.Integer,
            "number" or "double" or "float" => SourceOptionKind.Number,
            "duration" => SourceOptionKind.Duration,
            "url" or "uri" => SourceOptionKind.Url,
            "choice" or "enum" => SourceOptionKind.Choice,
            _ => throw new InvalidDataException(
                $"Add-in manifest '{fullPath}' option '{optionName}' has unsupported kind '{kind}'."),
        };
    }

    internal static bool IsReservedHostEnvironmentVariable(string name) =>
        string.Equals(name, AddinCapabilities.UnixSocketEnvironmentVariable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, AddinCapabilities.DataDirectoryEnvironmentVariable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, AddinHostServices.UnixSocketEnvironmentVariable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, AddinHostServices.TokenEnvironmentVariable, StringComparison.OrdinalIgnoreCase);
}

internal sealed class AddinManifestOptionDto
{
    public string? Name { get; set; }
    public string? Label { get; set; }
    public string? Description { get; set; }
    public string? Kind { get; set; }
    public bool Required { get; set; }
    public List<string>? Choices { get; set; }
    public string? DefaultValue { get; set; }
}

internal sealed class AddinManifestDto
{
    public string? Id { get; set; }
    public string? Version { get; set; }
    public uint? ProtocolVersion { get; set; }
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public string? Publisher { get; set; }
    public string? Executable { get; set; }
    public List<string>? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public List<string>? Capabilities { get; set; }
    public List<string>? HostServices { get; set; }
    public List<AddinManifestOptionDto>? Options { get; set; }
    public Dictionary<string, string>? Environment { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AddinManifestDto))]
internal sealed partial class AddinManifestJsonContext : JsonSerializerContext;
