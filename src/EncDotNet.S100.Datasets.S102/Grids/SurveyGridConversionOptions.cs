namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// What <see cref="SurveyGrid.ToS102Dataset"/> needs that an ESRI ASCII grid
/// or an XYZ file doesn't state.
/// </summary>
public sealed class SurveyGridConversionOptions
{
    /// <summary>
    /// The EPSG code of the grid's horizontal CRS, overriding
    /// <see cref="SurveyGrid.HorizontalCrs"/>. Needed when no sidecar
    /// <c>.prj</c> file identified one.
    /// </summary>
    public int? HorizontalCrs { get; init; }

    /// <summary>The S-100 vertical datum code of the depths. Required: these formats don't state one.</summary>
    public int? VerticalDatum { get; init; }

    /// <summary>The issue date (<c>yyyyMMdd</c>). Required: these formats don't state one.</summary>
    public string? IssueDate { get; init; }

    /// <summary>The issue time (<c>HHmmssZ</c>), or <c>null</c> to leave it out.</summary>
    public string? IssueTime { get; init; }
}
