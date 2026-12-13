namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Thrown when an ESRI ASCII grid, an XYZ file or a GeoTIFF is malformed: a
/// missing or unknown header key, a value that isn't a number, a line with
/// the wrong number of columns, too few or too many grid values, or a
/// corrupt or ungeoreferenced TIFF.
/// </summary>
public sealed class GridFileFormatException : FormatException
{
    /// <summary>Initializes a new <see cref="GridFileFormatException"/>.</summary>
    /// <param name="format">The format being read, such as <c>ESRI ASCII grid</c> or <c>XYZ</c>.</param>
    /// <param name="lineNumber">The 1-based line the problem is on, or <c>null</c> when it isn't on one line.</param>
    /// <param name="message">What is wrong.</param>
    public GridFileFormatException(string format, long? lineNumber, string message)
        : base(lineNumber is { } line ? $"{format}, line {line}: {message}" : $"{format}: {message}")
    {
        ArgumentNullException.ThrowIfNull(format);
        Format = format;
        LineNumber = lineNumber;
    }

    /// <summary>The format being read, such as <c>ESRI ASCII grid</c> or <c>XYZ</c>.</summary>
    public string Format { get; }

    /// <summary>The 1-based line the problem is on, or <c>null</c> when it isn't on one line.</summary>
    public long? LineNumber { get; }
}
