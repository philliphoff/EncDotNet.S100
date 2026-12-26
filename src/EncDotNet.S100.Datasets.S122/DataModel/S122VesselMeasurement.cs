namespace EncDotNet.S100.Datasets.S122.DataModel;

/// <summary>
/// One <c>vesselMeasurementsSpecification</c> complex attribute on an S-122
/// <c>Applicability</c> information type (S-122 FC 2.0.0 §vesselMeasurementsSpecification).
/// </summary>
/// <param name="ComparisonOperator">
/// The <c>comparisonOperator</c> code, when present: 1 greater than, 2 greater
/// than or equal to, 3 less than, 4 less than or equal to, 5 equal to, 6 not
/// equal to.
/// </param>
/// <param name="VesselsCharacteristics">
/// The <c>vesselsCharacteristics</c> code, when present: 1 length overall,
/// 2 length at waterline, 3 breadth, 4 draught, 6–8 displacement tonnage,
/// 9 deadweight tonnage, 10 gross tonnage, 11 net tonnage, 12 Panama Canal/UMS
/// net tonnage, 13 Suez Canal net tonnage.
/// </param>
/// <param name="VesselsCharacteristicsValue">The numeric threshold (<c>vesselsCharacteristicsValue</c>), when present.</param>
/// <param name="VesselsCharacteristicsUnit">
/// The <c>vesselsCharacteristicsUnit</c> code, when present: 1 metres,
/// 3 metric ton, 4 ton, 5 short ton, 6 gross ton, 7 net ton, 9 Suez Canal net
/// tonnage.
/// </param>
public sealed record S122VesselMeasurement(
    int? ComparisonOperator,
    int? VesselsCharacteristics,
    double? VesselsCharacteristicsValue,
    int? VesselsCharacteristicsUnit);
