using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Maps declarative option descriptors from static <see cref="AddinManifestFile"/>
/// or runtime protobuf <see cref="AddinManifest"/> objects into SoundCharts'
/// native <see cref="SourceOptionField"/> descriptors so add-ins get settings UI
/// and secret-store integration without compiled .NET options types.
/// </summary>
public static class AddinOptionSchemaMapper
{
    /// <summary>
    /// Maps all option descriptors declared in <paramref name="manifestFile"/>
    /// to <see cref="SourceOptionField"/>s. Secret options receive their
    /// deterministic host-scoped environment variable name (<c>S100_ADDIN_&lt;ID&gt;_&lt;OPTION&gt;</c>)
    /// rather than any arbitrary variable name.
    /// </summary>
    /// <param name="manifestFile">The static drop-in manifest.</param>
    public static IReadOnlyList<SourceOptionField> ToSourceOptionFields(AddinManifestFile manifestFile)
    {
        ArgumentNullException.ThrowIfNull(manifestFile);
        if (manifestFile.Options.Count == 0)
        {
            return [];
        }

        var fields = new SourceOptionField[manifestFile.Options.Count];
        for (var i = 0; i < manifestFile.Options.Count; i++)
        {
            fields[i] = ToSourceOptionField(manifestFile.Id, manifestFile.Options[i]);
        }

        return fields;
    }

    /// <summary>Maps a single static <see cref="AddinManifestOption"/> to a <see cref="SourceOptionField"/>.</summary>
    /// <param name="addinId">The owning add-in identifier.</param>
    /// <param name="option">The static option descriptor.</param>
    public static SourceOptionField ToSourceOptionField(string addinId, AddinManifestOption option)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(option);
        return new SourceOptionField(
            Name: option.Name,
            Label: string.IsNullOrWhiteSpace(option.Label) ? option.Name : option.Label,
            Description: string.IsNullOrWhiteSpace(option.Description) ? null : option.Description,
            Kind: option.Kind,
            Required: option.Required,
            EnvironmentVariable: option.Kind == SourceOptionKind.Secret
                ? AddinSecretScope.ScopedEnvironmentVariable(addinId, option.Name)
                : null,
            Choices: option.Choices.Count == 0 ? [] : [.. option.Choices]);
    }

    /// <summary>
    /// Returns the non-secret default option values declared in <paramref name="manifestFile"/>.
    /// </summary>
    /// <param name="manifestFile">The static drop-in manifest.</param>
    public static IReadOnlyDictionary<string, string> ToDefaultOptions(AddinManifestFile manifestFile)
    {
        ArgumentNullException.ThrowIfNull(manifestFile);
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in manifestFile.Options)
        {
            if (option.Kind != SourceOptionKind.Secret
                && option.DefaultValue is not null
                && !SecretReference.IsReference(option.DefaultValue))
            {
                defaults[option.Name] = option.DefaultValue;
            }
        }

        return defaults;
    }

    /// <summary>Maps all option descriptors in <paramref name="manifest"/> to <see cref="SourceOptionField"/>s.</summary>
    /// <param name="manifest">The add-in's runtime manifest.</param>
    /// <param name="allowManifestEnvironmentVariable">
    /// Whether to preserve <see cref="OptionFieldSchema.EnvironmentVariable"/> from
    /// the protobuf schema. Set to <see langword="false"/> (the default for untrusted
    /// or scoped add-ins) so manifests cannot name arbitrary host environment variables.
    /// </param>
    public static IReadOnlyList<SourceOptionField> ToSourceOptionFields(
        AddinManifest manifest,
        bool allowManifestEnvironmentVariable = false)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Options.Count == 0)
        {
            return [];
        }

        var fields = new SourceOptionField[manifest.Options.Count];
        for (var i = 0; i < manifest.Options.Count; i++)
        {
            fields[i] = ToSourceOptionField(manifest.Options[i], allowManifestEnvironmentVariable);
        }

        return fields;
    }

    /// <summary>Maps a single <see cref="OptionFieldSchema"/> to a <see cref="SourceOptionField"/>.</summary>
    /// <param name="schema">The protobuf field descriptor.</param>
    /// <param name="allowManifestEnvironmentVariable">
    /// Whether to preserve <see cref="OptionFieldSchema.EnvironmentVariable"/>.
    /// </param>
    public static SourceOptionField ToSourceOptionField(
        OptionFieldSchema schema,
        bool allowManifestEnvironmentVariable = false)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return new SourceOptionField(
            Name: schema.Name,
            Label: string.IsNullOrWhiteSpace(schema.Label) ? schema.Name : schema.Label,
            Description: string.IsNullOrWhiteSpace(schema.Description) ? null : schema.Description,
            Kind: MapKind(schema.Kind),
            Required: schema.Required,
            EnvironmentVariable: allowManifestEnvironmentVariable && !string.IsNullOrWhiteSpace(schema.EnvironmentVariable)
                ? schema.EnvironmentVariable
                : null,
            Choices: schema.Choices.Count == 0 ? [] : [.. schema.Choices]);
    }

    /// <summary>Maps a protobuf <see cref="OptionKind"/> to a <see cref="SourceOptionKind"/>.</summary>
    /// <param name="kind">The protobuf kind.</param>
    public static SourceOptionKind MapKind(OptionKind kind) => kind switch
    {
        OptionKind.Secret => SourceOptionKind.Secret,
        OptionKind.Boolean => SourceOptionKind.Boolean,
        OptionKind.Integer => SourceOptionKind.Integer,
        OptionKind.Number => SourceOptionKind.Number,
        OptionKind.Duration => SourceOptionKind.Duration,
        OptionKind.Url => SourceOptionKind.Url,
        OptionKind.Choice => SourceOptionKind.Choice,
        _ => SourceOptionKind.Text,
    };
}
