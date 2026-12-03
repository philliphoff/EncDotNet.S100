namespace EncDotNet.S100.Datasets.S111.Writing;

// The S-100 / S-111 Edition 2.0.0 enumerations the writers store as HDF5
// enumerations (unsigned 8-bit). The numbers are the contract; the member
// names become the HDF5 labels.

/// <summary>S-100 Part 10c <c>dataCodingFormat</c> (S-111 Ed 2.0.0 Table 10-1, Table 12-9).</summary>
internal enum S111DataCodingFormat : byte
{
    RegularGrid = 2,
    UngeorectifiedGrid = 3,
    StationwiseFixed = 8,
}

/// <summary>
/// S-111 <c>typeOfCurrentData</c>, the S-111 Edition 1.x container
/// attribute that Edition 2.0.0 replaced with <see cref="S111DataDynamicity"/>.
/// </summary>
internal enum S111TypeOfCurrentData : byte
{
    History = 1,
    RealTime = 2,
    AstronomicalPrediction = 3,
    AnalysisOrHybrid = 4,
    HydrodynamicHindcast = 5,
    HydrodynamicForecast = 6,
}

/// <summary>
/// S-111 <c>dataDynamicity</c> (S-111 Ed 2.0.0 Table 12-3 row 10, Table 12-10
/// <c>S104_DataDynamicity</c>).
/// </summary>
internal enum S111DataDynamicity : byte
{
    Observation = 1,
    AstronomicalPrediction = 2,
    AnalysisOrHybrid = 3,
    HydrodynamicHindcast = 4,
    HydrodynamicForecast = 5,
    ObservedMinusPredicted = 6,
    ObservedMinusAnalysis = 7,
    ObservedMinusHindcast = 8,
    ObservedMinusForecast = 9,
    ForecastMinusPredicted = 10,
}

/// <summary>
/// S-111 <c>depthTypeIndex</c> (S-111 Ed 2.0.0 Table 12-11). Edition 1.x
/// numbered these differently (NOAA's Edition 1.0 files write 2 for a depth
/// below the sea surface).
/// </summary>
internal enum S111DepthTypeIndex : byte
{
    HeightOrDepth = 1,
    LayerAverage = 2,
}

/// <summary>
/// S-100 Part 10c <c>verticalCoordinateBase</c> (Table 10c-22); S-111
/// Ed 2.0.0 Table 12-1 row 30 allows only <c>verticalDatum</c>.
/// </summary>
internal enum S111VerticalCoordinateBase : byte
{
    VerticalDatum = 2,
}

/// <summary>S-111 <c>verticalDatumReference</c> (S-111 Ed 2.0.0 Table 12-6).</summary>
internal enum S111VerticalDatumReference : byte
{
    S100VerticalDatum = 1,
}

/// <summary>S-100 Part 10c <c>commonPointRule</c> (S-111 Ed 2.0.0 Table 12-2 row 3).</summary>
internal enum S111CommonPointRule : byte
{
    High = 3,
    All = 4,
}

/// <summary>S-100 Part 10c <c>interpolationType</c>; S-111 Ed 2.0.0 Table 12-2 row 13 requires 10.</summary>
internal enum S111InterpolationType : byte
{
    Discrete = 10,
}

/// <summary>ISO 19123 <c>CV_SequenceType</c> for <c>sequencingRule.type</c> (S-111 Ed 2.0.0 Table 12-2 row 11).</summary>
internal enum S111SequenceType : byte
{
    Linear = 1,
}
