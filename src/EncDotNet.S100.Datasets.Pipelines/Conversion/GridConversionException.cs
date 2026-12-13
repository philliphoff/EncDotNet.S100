using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Thrown when a gridded model output can't be converted to an S-100 product
/// as asked: the times or area chosen hold nothing, or the time steps can't
/// be written. The message says why and what to change.
/// </summary>
/// <remarks>
/// <para>
/// The message names what to change in terms of the conversion options (a
/// step, a time range, a bounding box). A host with its own names for those
/// options, such as a command line, can build its own message from
/// <see cref="Error"/>, <see cref="Detail"/>, <see cref="Bounds"/> and
/// <see cref="SuggestedStep"/>.
/// </para>
/// <para>
/// Grids the reader can't handle at all (curvilinear, unstructured,
/// projected) are reported earlier, by the reader, with
/// <see cref="EncDotNet.S100.Pipelines.Coverage.UnsupportedGridException"/>.
/// </para>
/// </remarks>
public sealed class GridConversionException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="error">Why the conversion failed.</param>
    /// <param name="message">The whole message, with what to change.</param>
    /// <param name="detail">The part of the message that states the problem and names no option.</param>
    /// <param name="suggestedStep">A step that may give an even subset, for <see cref="GridConversionError.UnevenSteps"/>.</param>
    /// <param name="bounds">The bounding box asked for, for <see cref="GridConversionError.NoNodeInBounds"/>.</param>
    public GridConversionException(
        GridConversionError error,
        string message,
        string detail,
        TimeSpan? suggestedStep = null,
        BoundingBox? bounds = null)
        : base(message)
    {
        Error = error;
        Detail = detail;
        SuggestedStep = suggestedStep;
        Bounds = bounds;
    }

    /// <summary>Why the conversion failed.</summary>
    public GridConversionError Error { get; }

    /// <summary>
    /// The statement of the problem without the advice on what to change,
    /// so a host can add advice in its own terms. For
    /// <see cref="GridConversionError.NoNodeInBounds"/> it describes the
    /// grid's extent, and the box is in <see cref="Bounds"/>. For errors whose
    /// message names no option it is the whole message.
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// For <see cref="GridConversionError.UnevenSteps"/>, the longest gap
    /// between the times kept: a step that is a multiple of every gap, if
    /// the file's steps are multiples of each other. Otherwise <see langword="null"/>.
    /// </summary>
    public TimeSpan? SuggestedStep { get; }

    /// <summary>
    /// For <see cref="GridConversionError.NoNodeInBounds"/>, the bounding box
    /// asked for. Otherwise <see langword="null"/>.
    /// </summary>
    public BoundingBox? Bounds { get; }
}
