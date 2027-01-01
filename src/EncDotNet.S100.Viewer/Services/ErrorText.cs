using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>The libraries' errors in the UI language. Elsewhere (logs, MCP, the CLI) they're in English.</summary>
internal static class ErrorText
{
    /// <summary>What's wrong, in the UI language, without the code.</summary>
    /// <param name="code">The error's code.</param>
    public static string Of(ErrorCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return PseudoLanguage.Localize(code.GetMessage(Strings.Culture), Strings.Culture);
    }

    /// <summary>What's wrong, in the UI language, without the code.</summary>
    /// <param name="error">The error.</param>
    public static string Of(CodedError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return string.Format(CultureInfo.CurrentCulture, Of(error.Code), [.. error.Values]);
    }

    /// <summary>
    /// What's wrong, in the UI language, with the technical reason in English
    /// when the sentence alone doesn't say enough.
    /// </summary>
    /// <param name="error">The error.</param>
    public static string WithDetail(CodedError error) =>
        error.Detail is not { } detail || error.Code == FileErrors.NotFound || error.Code == FileErrors.AccessDenied
            ? Of(error)
            : string.Format(CultureInfo.CurrentCulture, Strings.Error_WithDetailFormat, Of(error), detail);

    /// <summary><see cref="WithDetail"/> and the code, where there's no room for a line with a Help link.</summary>
    /// <param name="error">The error.</param>
    public static string WithCode(CodedError error) => WithCode(WithDetail(error), error.Code);

    /// <summary>A localized text with an error's code after it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="code">The error's code.</param>
    public static string WithCode(string text, ErrorCode code) => $"{text} ({code})";
}
