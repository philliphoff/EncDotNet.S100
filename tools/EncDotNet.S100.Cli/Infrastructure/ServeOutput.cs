namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Where a long-running serve command (<c>mcp serve</c>, <c>feed serve</c>)
/// writes its messages. Information, such as the startup banner, goes to
/// standard output unless standard output carries a protocol (the stdio MCP
/// transport); warnings and errors always go to standard error. Container
/// platforms such as Azure Container Apps log standard error as errors, so a
/// healthy start must not write its banner there (#1942).
/// </summary>
internal sealed class ServeOutput
{
    /// <summary>Creates an output over the given writers.</summary>
    /// <param name="information">Where informational lines go.</param>
    /// <param name="problems">Where warnings and errors go.</param>
    public ServeOutput(TextWriter information, TextWriter problems)
    {
        ArgumentNullException.ThrowIfNull(information);
        ArgumentNullException.ThrowIfNull(problems);
        Information = information;
        Problems = problems;
    }

    /// <summary>The writer for informational lines.</summary>
    public TextWriter Information { get; }

    /// <summary>The writer for warnings and errors.</summary>
    public TextWriter Problems { get; }

    /// <summary>
    /// The output of a server whose clients talk over HTTP: information on
    /// standard output, problems on standard error.
    /// </summary>
    /// <returns>The output over the process's current console writers.</returns>
    public static ServeOutput ForHttp() => new(Console.Out, Console.Error);

    /// <summary>
    /// The output of a server whose protocol uses standard output (the stdio
    /// MCP transport): everything on standard error, so standard output
    /// carries only the protocol.
    /// </summary>
    /// <returns>The output over the process's current standard error.</returns>
    public static ServeOutput ForStdioProtocol() => new(Console.Error, Console.Error);

    /// <summary>Writes an informational line.</summary>
    /// <param name="message">The line.</param>
    public void Info(string message) => Information.WriteLine(message);

    /// <summary>Writes a warning or error line.</summary>
    /// <param name="message">The line.</param>
    public void Problem(string message) => Problems.WriteLine(message);
}
