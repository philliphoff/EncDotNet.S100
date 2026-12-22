namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// One attribute binding of a feature type, information type or complex
/// attribute, as the Part 13 type information functions return it
/// (S-100 Part 13 §13-8.2.2 <c>AttributeBinding</c>; Part 5 §5-4.2.5
/// <c>S100_FC_AttributeBinding</c>).
/// </summary>
/// <param name="AttributeCode">The code of the bound simple or complex attribute.</param>
/// <param name="LowerMultiplicity">The lower bound of the multiplicity.</param>
/// <param name="UpperMultiplicity">The upper bound of the multiplicity, or <c>null</c> when it is unbounded.</param>
/// <param name="Sequential">Whether the order of the values is meaningful.</param>
public readonly record struct AttributeBindingInformation(
    string AttributeCode,
    int LowerMultiplicity,
    int? UpperMultiplicity,
    bool Sequential);
