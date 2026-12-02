namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Where a converted dataset's issue time came from, in the order a
/// converter looks for one.
/// </summary>
public enum IssueTimeSource
{
    /// <summary>The issue time given in the conversion options.</summary>
    Options,

    /// <summary>The file's CF <c>forecast_reference_time</c> (a variable or a global attribute).</summary>
    ForecastReferenceTime,

    /// <summary>The file's ACDD <c>date_issued</c> global attribute.</summary>
    DateIssued,

    /// <summary>The file's ACDD <c>date_created</c> global attribute.</summary>
    DateCreated,

    /// <summary>The time of the conversion: the file gives none of the above.</summary>
    Now,
}
