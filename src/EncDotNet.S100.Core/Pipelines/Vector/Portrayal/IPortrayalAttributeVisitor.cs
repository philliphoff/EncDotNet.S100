namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Receives the thematic attributes of one feature or information type from
/// <see cref="IPortrayalDataView.VisitAttributes"/>, in encoded order, as a
/// tree: each simple attribute value, and each complex attribute instance as a
/// begin and end call around its sub-attributes (S-100 Part 3 §3-5.3; the
/// Part 9 §9-7 input schema writes the same tree).
/// </summary>
public interface IPortrayalAttributeVisitor
{
    /// <summary>
    /// One value of a simple attribute. A multi-valued attribute calls this
    /// once per value, in encoded order.
    /// </summary>
    /// <param name="code">The attribute code (S-100 Part 5).</param>
    /// <param name="value">The value, as encoded; an enumeration is its numeric code (Part 10b §10b-8.2.4).</param>
    void SimpleAttribute(string code, string value);

    /// <summary>Starts one instance of a complex attribute.</summary>
    /// <param name="code">The complex attribute code (S-100 Part 5).</param>
    void BeginComplexAttribute(string code);

    /// <summary>Ends the complex attribute instance the last unmatched <see cref="BeginComplexAttribute"/> started.</summary>
    void EndComplexAttribute();
}
