using System.Text.RegularExpressions;

namespace EncDotNet.S100.Viewer.Diagnostics;

/// <summary>
/// Removes what a feedback report must never carry from error and log text,
/// because the report is meant for a public page: folders, server addresses,
/// credentials, e-mail addresses, positions and MMSIs.
/// </summary>
/// <remarks>
/// <para>
/// A file's own name stays, since it says which file failed, and so does
/// the rest of the sentence. It works on patterns, so a bare host name or a
/// name in a message can get through: the dialog shows the text, and the user
/// can change it.
/// </para>
/// <para>
/// When in doubt it removes more. A folder name can hold spaces, so a path
/// runs to its last separator on the line.
/// </para>
/// </remarks>
internal static partial class FeedbackRedactor
{
    /// <summary><paramref name="text"/> without folders, addresses, credentials, positions and MMSIs.</summary>
    /// <param name="text">Text of an error or a log message.</param>
    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
            return text;

        // URLs before paths and credentials: one has slashes, and can hold both.
        text = Bearer().Replace(text, "$1 <removed>");
        text = FileUrl().Replace(text, m => FileName(Uri.UnescapeDataString(m.Value)));
        text = Url().Replace(text, "<address>");
        text = Credential().Replace(text, "$1<removed>");
        text = Email().Replace(text, "<email>");
        text = HostAndPort().Replace(text, "(<address>)");
        text = IPv6().Replace(text, "<address>");
        text = IPv4().Replace(text, "<address>");
        text = WindowsPath().Replace(text, m => FileName(m.Value));
        text = UnixPath().Replace(text, m => FileName(m.Value));
        text = Position().Replace(text, "<position>");
        text = NamedCoordinate().Replace(text, "$1<position>");
        return Mmsi().Replace(text, "<MMSI>");
    }

    /// <summary>The file name at the end of a path, or a stand-in when it ends in a folder.</summary>
    private static string FileName(string path)
    {
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return FileExtension().IsMatch(name) ? name : "<path>";
    }

    [GeneratedRegex(@"\.[A-Za-z0-9]{1,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex FileExtension();

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9+/_.~=-]{6,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex(
        """(\b(?:access[-_ ]?token|token|api[-_ ]?key|key|password|passwd|pwd|secret|user[-_ ]?permit|hw[-_ ]?id|m[-_ ]?key)["']?\s*[:=]\s*)(?:"[^"\n]*"|'[^'\n]*'|[^\s,;&"']+)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Credential();

    [GeneratedRegex("""\bfile://[^\s"'<>)\]]+""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileUrl();

    [GeneratedRegex("""\b[a-z][a-z0-9+.-]*://[^\s"'<>)\]]+""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    // How .NET's HttpClient ends a connection error: "(ais.example.com:443)".
    [GeneratedRegex(@"\([\w.-]+:\d{1,5}\)", RegexOptions.CultureInvariant)]
    private static partial Regex HostAndPort();

    [GeneratedRegex(@"\[?(?<![\w:.])(?:(?:[0-9a-f]{1,4}:){3,7}(?::?[0-9a-f]{1,4}|:)|(?:[0-9a-f]{1,4}:){1,6}(?::[0-9a-f]{1,4}){1,6}|::[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*)(?![\w:])(?:%\w+)?(?:\]:\d{1,5}|\])?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IPv6();

    // Not an assembly's version, as in "Version=10.0.0.0".
    [GeneratedRegex(@"(?<![\w.]|Version=)(?:\d{1,3}\.){3}\d{1,3}(?![\w.]*\w)(?::\d{1,5})?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IPv4();

    [GeneratedRegex("""(?:(?<![A-Za-z0-9])[A-Za-z]:[\\/]|(?<![\w\\])\\\\(?=\w))(?:[^\\/\n\r"'<>|:*?]+[\\/]+)*[^\s\\/"'<>|:*?,;)\]]*""", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPath();

    [GeneratedRegex("""(?<![\w./<>)\]])(?:~|\.{1,2})?/(?=[^\s/])(?:[^/\n\r"'<>|:*?]+/+)+[^\s/"'<>|:*?,;)\]]*""", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPath();

    [GeneratedRegex(@"-?\b\d{1,3}\.\d{2,}°?\s*[NSEW]?\s*[,;/ ]\s*-?\d{1,3}\.\d{2,}°?(?:\s*[NSEW]\b)?", RegexOptions.CultureInvariant)]
    private static partial Regex Position();

    [GeneratedRegex(@"\b((?:lat|lon|lng|latitude|longitude)[""']?\s*[:=]?\s*)-?\d{1,3}(?:\.\d+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedCoordinate();

    [GeneratedRegex(@"(?<![\w.-])[2-79]\d{8}(?![\w.-]*\w)", RegexOptions.CultureInvariant)]
    private static partial Regex Mmsi();
}
