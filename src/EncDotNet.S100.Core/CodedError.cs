using System.Collections.Immutable;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Xml;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Core;

/// <summary>
/// An error that happened: its <see cref="ErrorCode"/>, the values in the
/// code's text, and the technical detail.
/// </summary>
/// <remarks>
/// <see cref="From"/> gives any exception a code, so an app never has to show
/// its user a bare exception message. <see cref="ToString"/> is the English line
/// for logs and tools. An app that shows another language uses
/// <see cref="GetMessage"/>, and adds <see cref="Detail"/> where it helps.
/// </remarks>
public sealed class CodedError : IEquatable<CodedError>
{
    private readonly string? _line;

    /// <summary>Creates an error.</summary>
    /// <param name="code">What kind of error it is.</param>
    /// <param name="values">The values in the code's text, in order.</param>
    public CodedError(ErrorCode code, params IEnumerable<object> values)
        : this(code, values, detail: null, line: null)
    {
    }

    private CodedError(ErrorCode code, IEnumerable<object> values, string? detail, string? line)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(values);
        Code = code;
        Values = [.. values];
        Detail = detail;
        _line = line;
    }

    /// <summary>The same error with a technical reason.</summary>
    /// <param name="detail">The reason in English, or <see langword="null"/> or blank for none.</param>
    public CodedError WithDetail(string? detail) =>
        new(Code, Values, string.IsNullOrWhiteSpace(detail) ? null : Printable(detail.Trim()), line: null);

    /// <summary>What kind of error it is.</summary>
    public ErrorCode Code { get; }

    /// <summary>The values in the code's text, in order.</summary>
    public ImmutableArray<object> Values { get; }

    /// <summary>
    /// The technical reason, always in English, or <see langword="null"/> when
    /// the code's text already says everything.
    /// </summary>
    public string? Detail { get; }

    /// <summary>What's wrong, as an English sentence.</summary>
    public string Message => GetMessage(CultureInfo.InvariantCulture);

    /// <summary>What's wrong, in a language, or in English when it isn't translated.</summary>
    /// <param name="language">The language.</param>
    public string GetMessage(CultureInfo language) => string.Format(language, Code.GetMessage(language), [.. Values]);

    /// <summary>The English line for logs and tools, which starts with the code.</summary>
    public override string ToString() => _line
        ?? (Detail is null ? $"{Code}: {Message}"
            // A reader's reason for refusing bytes, or a socket's for failing, means little without the sentence.
            : Code == FileErrors.Damaged || Code.Id[3] == '3' ? $"{Code}: {Message} ({Detail})"
            : $"{Code}: {Detail}");

    /// <summary>
    /// Gives an exception a code. An <see cref="ICodedException"/> in the chain
    /// of inner exceptions, the innermost one, says what it is. Otherwise the
    /// kind of exception does, and one that isn't about a file or a connection
    /// is <see cref="FileErrors.Unexpected"/>. <see cref="ConnectionErrors.From"/>
    /// says more about a connection whose address is known.
    /// </summary>
    /// <param name="exception">The exception.</param>
    public static CodedError From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        ICodedException? coded = null;
        for (var current = exception; current is not null; current = current.InnerException)
            coded = current as ICodedException ?? coded;
        if (coded is not null)
            return new CodedError(coded.ErrorCode, coded.ErrorValues, coded.ErrorDetail is { } detail ? Printable(detail) : null, Printable(((Exception)coded).Message));

        // The exception around it, such as an InvalidOperationException, says less.
        for (var current = exception; current is not null && !IsAboutTheApp(current); current = current.InnerException)
        {
            if (CodeOf(current) is { } code)
                return new CodedError(code, [], Printable(current.Message), line: null);
        }
        return new CodedError(FileErrors.Unexpected, [], Printable(exception.Message), line: null);
    }

    /// <inheritdoc />
    public bool Equals(CodedError? other) =>
        other is not null && Code == other.Code && Detail == other.Detail && Values.SequenceEqual(other.Values) && ToString() == other.ToString();

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as CodedError);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Code, Detail, Values.Length);

    private static ErrorCode? CodeOf(Exception exception) => exception switch
    {
        FileNotFoundException or DirectoryNotFoundException => FileErrors.NotFound,
        UnauthorizedAccessException => FileErrors.AccessDenied,
        InvalidDataException or EndOfStreamException or FormatException or XmlException or JsonException => FileErrors.Damaged,
        IOException => FileErrors.ReadWriteFailed,
        NotSupportedException => FileErrors.NotSupported,
        HttpRequestException or SocketException or AuthenticationException => ConnectionErrors.Failed,
        _ => null,
    };

    // The portrayal catalogue that couldn't be read isn't the user's file.
    private static bool IsAboutTheApp(Exception exception) =>
        exception is PortrayalCatalogueLoadException or PortrayalAssetNotFoundException;

    /// <summary>
    /// Spells out control characters as <c>U+000B</c>, so a message that quotes
    /// a byte of a damaged file can't break a notification or a log line.
    /// </summary>
    private static string Printable(string message)
    {
        if (!message.Any(char.IsControl))
            return message;

        var text = new StringBuilder(message.Length + 8);
        foreach (var c in message)
        {
            if (char.IsControl(c))
                text.Append(CultureInfo.InvariantCulture, $"U+{(int)c:X4}");
            else
                text.Append(c);
        }
        return text.ToString();
    }
}
