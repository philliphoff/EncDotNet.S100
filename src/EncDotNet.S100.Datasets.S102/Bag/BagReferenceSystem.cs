namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// A reference system as a BAG's XML metadata states it: the
/// <c>gmd:RS_Identifier</c> of a <c>gmd:referenceSystemInfo</c>, whose
/// code is a definition (WKT, a PROJ string or an EPSG code) and whose code
/// space says which.
/// </summary>
/// <param name="Type">The code space, such as <c>WKT</c> or <c>EPSG</c>, or <c>null</c> when there's none.</param>
/// <param name="Definition">The code: the definition itself.</param>
public sealed record BagReferenceSystem(string? Type, string Definition);
