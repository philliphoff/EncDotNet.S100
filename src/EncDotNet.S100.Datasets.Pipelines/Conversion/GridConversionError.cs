namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Why a gridded model output can't be converted as asked
/// (<see cref="GridConversionException.Error"/>).
/// </summary>
public enum GridConversionError
{
    /// <summary>No time in the file lies in the requested time range.</summary>
    NoTimeInRange,

    /// <summary>The file's times don't increase.</summary>
    TimesNotIncreasing,

    /// <summary>
    /// The requested step isn't a multiple of the file's time step, or the
    /// file skips a time the step picks.
    /// </summary>
    StepNotInFile,

    /// <summary>
    /// The times kept are unevenly spaced and no step was asked for; the
    /// product needs a uniform step.
    /// <see cref="GridConversionException.SuggestedStep"/> gives one that may work.
    /// </summary>
    UnevenSteps,

    /// <summary>
    /// The time step isn't a whole number of seconds, or is longer than the
    /// product's time record interval can hold (65,535 s).
    /// </summary>
    StepNotEncodable,

    /// <summary>The requested bounding box holds no grid node.</summary>
    NoNodeInBounds,

    /// <summary>Every value in the selected times and area is missing (land or fill values).</summary>
    NoValues,

    /// <summary>
    /// The file doesn't say at what depth its values are, and the product
    /// must declare it (S-111 <c>surfaceCurrentDepth</c>).
    /// </summary>
    UnknownDepth,

    /// <summary>
    /// A node written with a value lies outside the datum offset grid, or
    /// interpolates from a missing offset
    /// (<see cref="S104ConversionOptions.DatumOffsetGrid"/>).
    /// </summary>
    DatumOffsetUnavailable,

    /// <summary>
    /// An offset sampled from the datum offset grid at a node written is over
    /// <see cref="S104ConversionOptions.MaxDatumOffset"/> either way.
    /// </summary>
    DatumOffsetOutOfRange,
}
