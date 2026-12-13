namespace EncDotNet.S100.Datasets.S104.Writing;

// The S-100 / S-104 Edition 2.0.0 enumerations the writer stores as HDF5
// enumerations (unsigned 8-bit). The numbers are the contract; the member
// names become the HDF5 labels, PascalCase as NOAA's own S-104 files
// already label waterLevelTrend.

/// <summary>S-100 Part 10c <c>dataCodingFormat</c> (S-100 Part 10c §10c-10.1; S-104 Ed 2.0.0 Table 10-1).</summary>
internal enum S104DataCodingFormat : byte
{
    RegularGrid = 2,
    StationwiseFixed = 8,
}

/// <summary>S-104 <c>dataDynamicity</c> (Edition 2.0.0 Table 12-10).</summary>
internal enum S104DataDynamicity : byte
{
    Observation = 1,
    AstronomicalPrediction = 2,
    AnalysisOrHybrid = 3,

    /// <summary>
    /// Defined by earlier editions and dropped from Edition 2.0.0 Table 12-10.
    /// Kept so the value can be named; the writers refuse it.
    /// </summary>
    HydrodynamicHindcast = 4,
    HydrodynamicForecast = 5,
}

/// <summary>S-104 Edition 2.0.0 <c>waterLevelTrend</c>; 0 is the fill value.</summary>
internal enum S104WaterLevelTrend : byte
{
    Decreasing = 1,
    Increasing = 2,
    Steady = 3,
}

/// <summary>S-100 Part 10c <c>commonPointRule</c>.</summary>
internal enum S104CommonPointRule : byte
{
    All = 4,
}

/// <summary>
/// S-100 Part 10c <c>interpolationType</c>, from S-100 Part 8
/// <c>S100_CV_InterpolationMethod</c> (S-100 Table 8-13). S-104 Ed 2.0.0
/// Table 12-2 allows only nearest neighbour for regular grids.
/// </summary>
internal enum S104InterpolationType : byte
{
    NearestNeighbor = 1,
    Discrete = 10,
}

/// <summary>
/// <c>sequencingRule.type</c>, from ISO 19123 <c>CV_SequenceType</c>
/// (S-100 Part 8 Table 8-12); S-104 Ed 2.0.0 Table 12-2 requires linear.
/// </summary>
internal enum S104SequenceType : byte
{
    Linear = 1,
}

/// <summary>S-100 Part 10c <c>verticalCoordinateBase</c>.</summary>
internal enum S104VerticalCoordinateBase : byte
{
    VerticalDatum = 2,
}

/// <summary>S-100 Part 10c <c>verticalDatumReference</c>.</summary>
internal enum S104VerticalDatumReference : byte
{
    S100VerticalDatum = 1,
}
