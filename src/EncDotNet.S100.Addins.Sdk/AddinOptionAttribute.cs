namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Marks a property of an <see cref="AddinOptionsAttribute"/> record as an
/// option the host shows in its settings form.
/// </summary>
/// <param name="label">The label the host shows for the option.</param>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class AddinOptionAttribute(string label) : Attribute
{
    /// <summary>The label the host shows for the option.</summary>
    public string Label { get; } = label;

    /// <summary>A longer description, shown as help text.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// The option's name in the configuration map, if not the property's name.
    /// It's also the last part of the host's secret name,
    /// <c>addin.&lt;id&gt;.&lt;name&gt;</c>, so changing it loses a saved secret.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Whether the option is a secret, such as an API key. The host keeps a
    /// secret in its secret store and never shows it. Only a
    /// <see cref="string"/> property can be a secret, and it can't have a default.
    /// </summary>
    public bool Secret { get; set; }

    /// <summary>
    /// An environment variable on the host's computer that the host may read the
    /// option's value from, such as <c>ACME_API_KEY</c>.
    /// </summary>
    public string? EnvironmentVariable { get; set; }
}
