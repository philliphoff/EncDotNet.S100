namespace EncDotNet.S100.Datasets.Pipelines.Portrayal;

/// <summary>
/// What a dataset's portrayal holds, as facts a host can put into words in its
/// user's language: how much data there is, and why nothing is drawn when
/// nothing is. A fact that doesn't apply to the product is <see langword="null"/>.
/// </summary>
public sealed record PortrayalSummary
{
    /// <summary>The number of features in the dataset.</summary>
    public int? FeatureCount { get; init; }

    /// <summary>
    /// The number of features drawn, for a product that may leave some out
    /// (warnings not in force, object classes without a symbol).
    /// </summary>
    public int? DrawnFeatureCount { get; init; }

    /// <summary>The number of stations, for a station time series.</summary>
    public int? StationCount { get; init; }

    /// <summary>The number of points: the nodes of a mesh, or the positions of a storm forecast.</summary>
    public int? PointCount { get; init; }

    /// <summary>The number of columns of the dataset's grid.</summary>
    public int? GridColumns { get; init; }

    /// <summary>The number of rows of the dataset's grid.</summary>
    public int? GridRows { get; init; }

    /// <summary>The number of times the dataset has data for, when it has more than one.</summary>
    public int? TimeStepCount { get; init; }

    /// <summary>Whether the data drawn is old for its kind at the portrayed time, so newer data is likely.</summary>
    public bool IsStale { get; init; }

    /// <summary>Whether the product must not be used for navigation, whatever its provider says.</summary>
    public bool IsNotForNavigation { get; init; }

    /// <summary>Why the portrayal draws nothing, or <see langword="null"/> when it draws or the reason isn't known.</summary>
    public NothingDrawnReason? NothingDrawn { get; init; }
}

/// <summary>Why a dataset's portrayal draws nothing.</summary>
public enum NothingDrawnReason
{
    /// <summary>None of the dataset's warnings is in force at the portrayed time.</summary>
    NoWarningInForce,

    /// <summary>The host hides every warning in the dataset (<c>RenderContext.HiddenFeatures</c>).</summary>
    WarningsHidden,

    /// <summary>The dataset was issued after the portrayed time.</summary>
    NotYetIssued,

    /// <summary>The dataset has no data at the portrayed time.</summary>
    NoDataAtTime,

    /// <summary>The dataset holds nothing this library has a portrayal for.</summary>
    NothingToPortray,

    /// <summary>The display settings turn off everything the dataset would draw.</summary>
    HiddenByDisplaySettings,

    /// <summary>The product is recognised, but the host has no portrayal for it.</summary>
    ProductNotPortrayed,
}
