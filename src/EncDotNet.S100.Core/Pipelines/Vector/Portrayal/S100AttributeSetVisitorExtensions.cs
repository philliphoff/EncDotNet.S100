using EncDotNet.S100.Features;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Walks an <see cref="S100AttributeSet"/> for an <see cref="IPortrayalAttributeVisitor"/>,
/// for the data views over the shared GML attribute tree.
/// </summary>
public static class S100AttributeSetVisitorExtensions
{
    /// <summary>
    /// Visits every attribute of <paramref name="attributes"/> in encoded
    /// order: each non-empty simple value, and each complex attribute instance
    /// around its sub-attributes. Simple attributes without a value are left
    /// out, as <see cref="IPortrayalDataView.GetSimpleAttribute"/> leaves them out.
    /// </summary>
    /// <param name="attributes">The attribute tree.</param>
    /// <param name="visitor">The visitor.</param>
    public static void Accept(this S100AttributeSet attributes, IPortrayalAttributeVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(visitor);
        for (var i = 0; i < attributes.Count; i++)
        {
            var attribute = attributes[i];
            if (attribute.IsComplex)
            {
                visitor.BeginComplexAttribute(attribute.Code);
                attribute.SubAttributes.Accept(visitor);
                visitor.EndComplexAttribute();
            }
            else if (!string.IsNullOrEmpty(attribute.Value))
            {
                visitor.SimpleAttribute(attribute.Code, attribute.Value);
            }
        }
    }
}
