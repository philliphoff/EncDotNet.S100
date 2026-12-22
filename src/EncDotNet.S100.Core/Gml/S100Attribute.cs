namespace EncDotNet.S100.Features;

/// <summary>
/// One attribute instance of a feature or information type: a simple
/// attribute with a value, or a complex attribute with its sub-attributes
/// (S-100 Part 3 §3-5.3: simple attributes §3-5.3.4, complex attributes §3-5.3.3).
/// </summary>
/// <remarks>
/// <para>
/// An attribute with multiplicity greater than one occurs once per value, so a
/// feature's <see cref="S100AttributeSet"/> may hold several instances with
/// the same <see cref="Code"/>. Complex attributes nest to any depth.
/// </para>
/// <para>
/// In GML (S-100 Part 10b §10b-8.2.3) a simple attribute is an element with
/// text content. An enumeration or code-list value is encoded with the code
/// and label of the listed value (§10b-8.2.4): the label as the element text
/// and the numeric code in a <c>code</c> XML attribute. The attribute's value
/// is then the code, as the feature catalogue and portrayal rules use it, and
/// <see cref="Label"/> keeps the text.
/// </para>
/// </remarks>
public sealed class S100Attribute
{
    private S100Attribute(string code, string? value, string? label, S100AttributeSet? subAttributes)
    {
        Code = code;
        Value = value;
        Label = label;
        SubAttributes = subAttributes ?? S100AttributeSet.Empty;
        IsComplex = subAttributes is not null;
    }

    /// <summary>
    /// Creates a simple attribute instance.
    /// </summary>
    /// <param name="code">The attribute code (the GML element local name).</param>
    /// <param name="value">
    /// The value as encoded; for an enumeration encoded with its code and
    /// label, the code. An empty string is an attribute that is present
    /// without a value.
    /// </param>
    /// <param name="label">
    /// The listed value's label when the encoding gives it next to the code
    /// (S-100 Part 10b §10b-8.2.4), otherwise <c>null</c>.
    /// </param>
    public static S100Attribute CreateSimple(string code, string value, string? label = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        ArgumentNullException.ThrowIfNull(value);
        return new S100Attribute(code, value, label, null);
    }

    /// <summary>
    /// Creates a complex attribute instance.
    /// </summary>
    /// <param name="code">The complex attribute code (the GML element local name).</param>
    /// <param name="subAttributes">Its sub-attributes, in encoded order.</param>
    public static S100Attribute CreateComplex(string code, S100AttributeSet subAttributes)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        ArgumentNullException.ThrowIfNull(subAttributes);
        return new S100Attribute(code, null, null, subAttributes);
    }

    /// <summary>The attribute code.</summary>
    public string Code { get; }

    /// <summary>
    /// <c>true</c> for a complex attribute, whose content is
    /// <see cref="SubAttributes"/>; <c>false</c> for a simple attribute, whose
    /// content is <see cref="Value"/>.
    /// </summary>
    public bool IsComplex { get; }

    /// <summary>
    /// The value of a simple attribute as encoded (not trimmed), or <c>null</c>
    /// for a complex attribute. Empty when the value is unknown. For an
    /// enumeration or code list encoded with its code and label (S-100 Part
    /// 10b §10b-8.2.4), the code.
    /// </summary>
    public string? Value { get; }

    /// <summary>
    /// The label of an enumeration or code-list value when the encoding gives
    /// it next to the code (the element text beside a GML <c>code</c> XML
    /// attribute, S-100 Part 10b §10b-8.2.4), otherwise <c>null</c>.
    /// </summary>
    public string? Label { get; }

    /// <summary>
    /// The sub-attributes of a complex attribute, in encoded order; empty for
    /// a simple attribute.
    /// </summary>
    public S100AttributeSet SubAttributes { get; }

    /// <inheritdoc/>
    public override string ToString() =>
        IsComplex ? $"{Code} {{{SubAttributes.Count}}}" : $"{Code}={Value}";
}
