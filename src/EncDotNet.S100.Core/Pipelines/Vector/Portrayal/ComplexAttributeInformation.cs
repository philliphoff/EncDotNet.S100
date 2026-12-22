namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A complex attribute, as the Part 13 function
/// <c>HostGetComplexAttributeTypeInfo</c> returns it (S-100 Part 13
/// §13-8.2.2; Part 5 §5-4.2.8 <c>S100_FC_ComplexAttribute</c>).
/// </summary>
public sealed class ComplexAttributeInformation
{
    /// <summary>The attribute code.</summary>
    public required string Code { get; init; }

    /// <summary>The attribute name.</summary>
    public required string Name { get; init; }

    /// <summary>The bindings of its sub-attributes, in catalogue order.</summary>
    public IReadOnlyList<AttributeBindingInformation> SubAttributeBindings { get; init; } = [];
}
