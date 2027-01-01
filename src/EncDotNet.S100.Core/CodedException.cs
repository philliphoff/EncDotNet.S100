namespace EncDotNet.S100.Core;

/// <summary>An exception for a <see cref="CodedError"/>, where no other kind of exception says more.</summary>
public class CodedException : InvalidOperationException, ICodedException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="error">What's wrong. Its English line is the exception's message.</param>
    /// <param name="innerException">The cause, if there is one.</param>
    public CodedException(CodedError error, Exception? innerException = null)
        : base((error ?? throw new ArgumentNullException(nameof(error))).ToString(), innerException)
    {
        Error = error;
    }

    /// <summary>What's wrong.</summary>
    public CodedError Error { get; }

    /// <inheritdoc />
    public ErrorCode ErrorCode => Error.Code;

    /// <inheritdoc />
    public IReadOnlyList<object> ErrorValues => Error.Values;

    /// <inheritdoc />
    public string? ErrorDetail => Error.Detail;
}
