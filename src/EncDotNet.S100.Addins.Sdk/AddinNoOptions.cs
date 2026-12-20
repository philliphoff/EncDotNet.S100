using System.ComponentModel;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>The options type of an add-in that has no options.</summary>
public sealed record AddinNoOptions : IAddinOptions<AddinNoOptions>
{
    /// <summary>The one instance.</summary>
    public static AddinNoOptions Instance { get; } = new();

    /// <inheritdoc />
    public static IReadOnlyList<AddinOptionDescriptor> Descriptors { get; } = [];

    /// <inheritdoc />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static AddinNoOptions? Bind(IReadOnlyDictionary<string, string> config, ICollection<string> errors) => Instance;
}
