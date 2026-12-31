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
}
