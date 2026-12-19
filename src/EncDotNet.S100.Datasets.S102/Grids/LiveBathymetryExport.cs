using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>How <see cref="LiveBathymetryRecorder.Export"/> turns a recording into S-102.</summary>
/// <remarks>
/// Say what the depths are measured from: either <see cref="VerticalDatum"/>,
/// which exports only depths the source reduced to that datum, or
/// <see cref="AllowUnreducedDepths"/>, which exports depths below the
/// waterline. An S-102 file holds one or the other, never both.
/// </remarks>
public sealed class LiveBathymetryExportOptions
{
    /// <summary>
    /// The S-100 vertical datum code to export on (S-102 Ed 3.0.0 Table 10-2).
    /// Only depths reduced to it are exported; nothing is relabelled.
    /// </summary>
    public int? VerticalDatum { get; init; }

    /// <summary>
    /// Export the depths below the waterline that were never reduced to a
    /// datum. They include the tide and aren't comparable with a chart. S-102
    /// has no code for the water surface, so the file declares
    /// <c>localDatum</c> (<see cref="LiveBathymetryRecorder.UnreducedVerticalDatum"/>)
    /// and <see cref="LiveBathymetryProvenance.VerticalReference"/> says so.
    /// </summary>
    public bool AllowUnreducedDepths { get; init; }

    /// <summary>
    /// The EPSG code of the WGS 84 UTM zone or UPS to export in, or
    /// <c>null</c> for the one the recording's centre lies in. Web Mercator,
    /// which live grids use, isn't allowed in S-102 (Ed 3.0.0 Table 5-1).
    /// </summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>The cell size in metres, or <c>null</c> for the recorded grid's.</summary>
    public double? CellSize { get; init; }

    /// <summary>The issue date and time, or <c>null</c> for the last observation's.</summary>
    public DateTimeOffset? IssuedAt { get; init; }
}

/// <summary>Where an exported surface came from, and what was left out of it.</summary>
/// <param name="SourceId">The live source's id.</param>
/// <param name="SourceName">The live source's name.</param>
/// <param name="FirstObservedUtc">
/// The earliest time among the exported cells, each taken at its last observation.
/// </param>
/// <param name="LastObservedUtc">The time of the last observation exported.</param>
/// <param name="VerticalReference">What the depths are measured from.</param>
/// <param name="VerticalDatum">The vertical datum code the dataset declares.</param>
/// <param name="ExportedCells">The recorded cells exported.</param>
/// <param name="OmittedCells">
/// The recorded cells left out because their depth was on another vertical
/// reference than the one exported.
/// </param>
public sealed record LiveBathymetryProvenance(
    string SourceId,
    string SourceName,
    DateTimeOffset FirstObservedUtc,
    DateTimeOffset LastObservedUtc,
    DynamicCoverageVerticalReferenceKind VerticalReference,
    int VerticalDatum,
    long ExportedCells,
    long OmittedCells);

/// <summary>A recording as an S-102 dataset.</summary>
public sealed class LiveBathymetryExport
{
    internal LiveBathymetryExport(S102Dataset dataset, SurveyGrid grid, LiveBathymetryProvenance provenance)
    {
        Dataset = dataset;
        Grid = grid;
        Provenance = provenance;
    }

    /// <summary>The dataset, ready for <see cref="Writing.S102DatasetWriter.Encode"/>.</summary>
    public S102Dataset Dataset { get; }

    /// <summary>The same depths as a grid, with <see cref="float.NaN"/> where nothing was observed.</summary>
    public SurveyGrid Grid { get; }

    /// <summary>Where the depths came from, and what was left out.</summary>
    public LiveBathymetryProvenance Provenance { get; }
}
