using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Maps declarative protobuf <see cref="OptionFieldSchema"/> descriptors from
/// an out-of-process add-in manifest into SoundCharts' native
/// <see cref="SourceOptionField"/> descriptors so add-ins get settings UI and
/// secret-store integration without compiled .NET options types.
/// </summary>
public static class AddinOptionSchemaMapper
{
    /// <summary>Maps all option descriptors in <paramref name="manifest"/> to <see cref="SourceOptionField"/>s.</summary>
    /// <param name="manifest">The add-in's runtime manifest.</param>
    public static IReadOnlyList<SourceOptionField> ToSourceOptionFields(AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Options.Count == 0)
        {
            return [];
        }

        var fields = new SourceOptionField[manifest.Options.Count];
        for (var i = 0; i < manifest.Options.Count; i++)
        {
            fields[i] = ToSourceOptionField(manifest.Options[i]);
        }

        return fields;
    }

    /// <summary>Maps a single <see cref="OptionFieldSchema"/> to a <see cref="SourceOptionField"/>.</summary>
    /// <param name="schema">The protobuf field descriptor.</param>
    public static SourceOptionField ToSourceOptionField(OptionFieldSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return new SourceOptionField(
            Name: schema.Name,
            Label: string.IsNullOrWhiteSpace(schema.Label) ? schema.Name : schema.Label,
            Description: string.IsNullOrWhiteSpace(schema.Description) ? null : schema.Description,
            Kind: MapKind(schema.Kind),
            Required: schema.Required,
            EnvironmentVariable: string.IsNullOrWhiteSpace(schema.EnvironmentVariable) ? null : schema.EnvironmentVariable,
            Choices: schema.Choices.Count == 0 ? [] : [.. schema.Choices]);
    }

    private static SourceOptionKind MapKind(OptionKind kind) => kind switch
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
