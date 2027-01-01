namespace EncDotNet.S100.Core;

/// <summary>No product recognises a dataset file (<see cref="FileErrors.TypeUnrecognized"/>).</summary>
public sealed class UnrecognizedDatasetException : NotSupportedException, ICodedException
{
    private readonly string _extension;

    /// <summary>Creates the exception.</summary>
    /// <param name="path">The file.</param>
    /// <param name="message">What's wrong, in English, without the code.</param>
    public UnrecognizedDatasetException(string path, string message)
        : base($"{FileErrors.TypeUnrecognized}: {message}")
    {
        ArgumentNullException.ThrowIfNull(path);
        _extension = Path.GetExtension(path);
    }

    /// <inheritdoc/>
    public ErrorCode ErrorCode => FileErrors.TypeUnrecognized;

    /// <inheritdoc/>
    public IReadOnlyList<object> ErrorValues => [_extension];
}
