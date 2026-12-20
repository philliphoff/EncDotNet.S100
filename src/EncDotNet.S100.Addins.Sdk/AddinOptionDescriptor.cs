namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// One option of an add-in, as reported in <c>GetManifest</c>
/// (<c>OptionFieldSchema</c> and <c>default_options</c>).
/// </summary>
/// <param name="Name">The option's name in the configuration map.</param>
/// <param name="Label">The label the host shows.</param>
/// <param name="Kind">The option's kind.</param>
public sealed record AddinOptionDescriptor(string Name, string Label, AddinOptionKind Kind)
{
    /// <summary>A longer description, shown as help text.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the host must supply a value.</summary>
    public bool Required { get; init; }

    /// <summary>An environment variable on the host's computer that may supply the value.</summary>
    public string? EnvironmentVariable { get; init; }

    /// <summary>The allowed values of a <see cref="AddinOptionKind.Choice"/> option.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>The default value, formatted as the host sends values; <c>null</c> for none.</summary>
    public string? DefaultValue { get; init; }
}
