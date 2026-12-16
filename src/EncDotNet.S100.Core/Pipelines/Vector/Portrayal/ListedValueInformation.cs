namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// One listed value of an enumeration attribute, as the Part 13 type
/// information functions return it (S-100 Part 13 §13-8.2.2
/// <c>ListedValue</c>; Part 5 §5-4.2.7 <c>S100_FC_ListedValue</c>).
/// </summary>
/// <param name="Label">The label of the value.</param>
/// <param name="Code">The numeric code of the value, as written in the catalogue.</param>
public readonly record struct ListedValueInformation(string Label, string Code);
