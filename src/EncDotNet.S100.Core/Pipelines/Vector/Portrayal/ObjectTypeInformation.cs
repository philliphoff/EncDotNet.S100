namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A feature type or information type, as the Part 13 functions
/// <c>HostGetFeatureTypeInfo</c> and <c>HostGetInformationTypeInfo</c>
/// return it (S-100 Part 13 §13-8.2.2; Part 5 §5-4.2.2 and §5-4.2.3).
/// </summary>
public sealed class ObjectTypeInformation
{
    /// <summary>The type code.</summary>
    public required string Code { get; init; }

    /// <summary>The type name.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the type is abstract.</summary>
    public bool IsAbstract { get; init; }

    /// <summary>
    /// The attribute bindings of the type, including those it inherits from
    /// its supertypes (S-100 Part 5 §5-4.2.1), nearest type first. A binding
    /// a subtype redefines is listed once, as the subtype binds it.
    /// </summary>
    public IReadOnlyList<AttributeBindingInformation> AttributeBindings { get; init; } = [];
}
