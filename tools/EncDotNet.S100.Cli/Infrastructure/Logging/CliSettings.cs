using System.ComponentModel;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The settings every command's derive from, with the logging options (issue
/// #2206). <see cref="LoggingInterceptor"/> reads them before the command
/// runs and makes its loggers available from <see cref="CliLog"/>.
/// </summary>
internal abstract class CliSettings : CommandSettings
{
    [CommandOption(LogOptions.LevelTemplate)]
    [Description(LogOptions.LevelDescription)]
    public string[] LogLevels { get; init; } = [];

    [CommandOption(LogOptions.VerboseTemplate)]
    [Description(LogOptions.VerboseDescription)]
    public bool Verbose { get; init; }

    [CommandOption(LogOptions.FormatTemplate)]
    [Description(LogOptions.FormatDescription)]
    public string? LogFormat { get; init; }

    /// <summary>Where the command's log goes; standard error unless it's a server.</summary>
    internal virtual LogDestination LogDestination => LogDestination.Command;
}

/// <summary>Settings with a <c>--debug</c> option, which also logs at debug, as <c>--verbose</c> does.</summary>
internal interface IDebugSettings
{
    /// <summary>Whether <c>--debug</c> was given.</summary>
    bool Debug { get; }
}

/// <summary>Where a command's log goes, and so how it's written.</summary>
internal enum LogDestination
{
    /// <summary>A command that ends: standard error, warnings and errors by default.</summary>
    Command,

    /// <summary>An HTTP server: standard output, with warnings and errors on standard error.</summary>
    Server,

    /// <summary>A server whose protocol uses standard output: standard error.</summary>
    ProtocolServer,
}
