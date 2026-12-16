namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A simple attribute, as the Part 13 function
/// <c>HostGetSimpleAttributeTypeInfo</c> returns it (S-100 Part 13
/// §13-8.2.2; Part 5 §5-4.2.6 <c>S100_FC_SimpleAttribute</c>).
/// </summary>
public sealed class SimpleAttributeInformation
{
    /// <summary>The attribute code.</summary>
    public required string Code { get; init; }

    /// <summary>The attribute name.</summary>
    public required string Name { get; init; }

    /// <summary>The value type, such as <c>enumeration</c> or <c>real</c> (S-100 Part 1 §1-4.5.2).</summary>
    public required string ValueType { get; init; }

    /// <summary>The listed values of an enumeration, in catalogue order; empty for other value types.</summary>
    public IReadOnlyList<ListedValueInformation> ListedValues { get; init; } = [];
}
