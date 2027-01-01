namespace EncDotNet.S100.Core;

/// <summary>
/// An exception with an <see cref="Core.ErrorCode"/>. Its own message is
/// English, starts with the code, and can say more than the code's text, such as
/// which file it's about.
/// </summary>
public interface ICodedException
{
    /// <summary>What kind of error it is.</summary>
    ErrorCode ErrorCode { get; }

    /// <summary>The values in the code's text, in order; none by default.</summary>
    IReadOnlyList<object> ErrorValues => [];

    /// <summary>
    /// The technical reason in English, when an app should show it after the
    /// code's text; <see langword="null"/> by default.
    /// </summary>
    string? ErrorDetail => null;
}
