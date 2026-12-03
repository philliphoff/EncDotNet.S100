namespace EncDotNet.S100.Datasets.S102.Writing;

// The S-100 / S-102 Edition 3.0.0 enumerations the writer stores as HDF5
// enumerations (unsigned 8-bit). The numbers are the contract; the member
// names become the HDF5 labels.

/// <summary>S-100 Part 10c <c>dataCodingFormat</c> (S-102 Ed 3.0.0 Table 10-4).</summary>
internal enum S102DataCodingFormat : byte
{
    RegularGrid = 2,
}

/// <summary>S-100 Part 8 Table 11 <c>commonPointRule</c> (S-102 Ed 3.0.0 Table 10-4).</summary>
internal enum S102CommonPointRule : byte
{
    Low = 2,
}

/// <summary>S-100 Part 8 Table 12 <c>sequencingRule.type</c> (S-102 Ed 3.0.0 Table 10-4).</summary>
internal enum S102SequencingRuleType : byte
{
    Linear = 1,
}

/// <summary>S-100 Part 8 Table 13 <c>interpolationType</c> (S-102 Ed 3.0.0 Table 10-4).</summary>
internal enum S102InterpolationType : byte
{
    NearestNeighbor = 1,
}

/// <summary>S-100 Part 10c Table 10 <c>dataOffsetCode</c> (S-102 Ed 3.0.0 Table 10-4).</summary>
internal enum S102DataOffsetCode : byte
{
    CellCentre = 5,
}

/// <summary>S-100 Part 10c Table 22 <c>verticalCoordinateBase</c> (S-102 Ed 3.0.0 Table 10-2).</summary>
internal enum S102VerticalCoordinateBase : byte
{
    VerticalDatum = 2,
}

/// <summary>S-100 Part 10c Table 23 <c>verticalDatumReference</c> (S-102 Ed 3.0.0 Table 10-2).</summary>
internal enum S102VerticalDatumReference : byte
{
    S100VerticalDatum = 1,
}
