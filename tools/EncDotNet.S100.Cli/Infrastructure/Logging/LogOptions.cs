using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The logging options the serve commands share (issue #2206):
/// <c>--log-level</c>, <c>--verbose</c> and <c>--log-format</c>, with the
/// <see cref="LevelVariable"/> and <see cref="FormatVariable"/> environment
/// variables behind them.
/// </summary>
/// <remarks>
/// A level applies to every category or, as <c>CATEGORY=LEVEL</c>, to one
/// category and those below it. The most specific category wins, so a general
/// level never overrides the rules for the categories in
/// <see cref="ServerRules"/>.
/// </remarks>
internal sealed class LogOptions
{
    /// <summary>The <c>--log-level</c> option's template.</summary>
    public const string LevelTemplate = "--log-level <LEVEL>";

    /// <summary>The <c>--log-level</c> option's help text.</summary>
    public const string LevelDescription =
        "The least severe log entries to write: trace, debug, information (default), warning, error, critical or none. CATEGORY=LEVEL sets one category, such as S100.Http.Requests=none to leave out requests or S100.Http.ClientAddress=information to add client IP addresses to them. Repeatable. The S100_LOG_LEVEL environment variable takes the same values, comma-separated.";

    /// <summary>The <c>--verbose</c> option's template.</summary>
    public const string VerboseTemplate = "--verbose";

    /// <summary>The <c>--verbose</c> option's help text.</summary>
    public const string VerboseDescription = "The same as --log-level debug.";

    /// <summary>The <c>--log-format</c> option's template.</summary>
    public const string FormatTemplate = "--log-format <FORMAT>";

    /// <summary>The <c>--log-format</c> option's help text.</summary>
    public const string FormatDescription =
        "How log entries are written: text (default), or json for one JSON object per line. The S100_LOG_FORMAT environment variable takes the same values.";

    /// <summary>The environment variable behind <c>--log-level</c>.</summary>
    public const string LevelVariable = "S100_LOG_LEVEL";

    /// <summary>The environment variable behind <c>--log-format</c>.</summary>
    public const string FormatVariable = "S100_LOG_FORMAT";

    /// <summary>The key of the level that applies to every category.</summary>
    private const string AnyCategory = "";

    /// <summary>
    /// The levels a server starts from. Client addresses can be personal
    /// data, so they're off until someone names their category. The
    /// frameworks' own information (listening addresses, a line for each
    /// protocol message) repeats the server's.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, LogLevel> ServerRules = new Dictionary<string, LogLevel>
    {
        [AnyCategory] = LogLevel.Information,
        [LogCategories.ClientAddress] = LogLevel.None,
        ["Microsoft"] = LogLevel.Warning,
        ["System"] = LogLevel.Warning,
        ["ModelContextProtocol"] = LogLevel.Warning,
    };

    private LogOptions(IReadOnlyDictionary<string, LogLevel> levels, bool json)
    {
        Levels = levels;
        Json = json;
    }

    /// <summary>The minimum level of each category; the empty category is every other one.</summary>
    public IReadOnlyDictionary<string, LogLevel> Levels { get; }

    /// <summary>Whether entries are written as JSON.</summary>
    public bool Json { get; }

    /// <summary>Checks the option values and environment variables of a serve command.</summary>
    /// <param name="levels">The <c>--log-level</c> values.</param>
    /// <param name="format">The <c>--log-format</c> value.</param>
    /// <param name="environment">Reads an environment variable; <see langword="null"/> for the process's.</param>
    /// <returns>Success, or an error naming the option or variable at fault.</returns>
    public static ValidationResult Validate(
        IReadOnlyList<string> levels, string? format, Func<string, string?>? environment = null) =>
        TryCreate(levels, verbose: false, format, environment, out _, out var error)
            ? ValidationResult.Success()
            : ValidationResult.Error(error);

    /// <summary>
    /// The options of a serve command that <see cref="Validate"/> accepted.
    /// The server's defaults come first, then the environment, then
    /// <c>--verbose</c>, then each <c>--log-level</c>; a later level for the
    /// same category replaces an earlier one.
    /// </summary>
    /// <param name="levels">The <c>--log-level</c> values.</param>
    /// <param name="verbose">Whether <c>--verbose</c> was given.</param>
    /// <param name="format">The <c>--log-format</c> value.</param>
    /// <param name="environment">Reads an environment variable; <see langword="null"/> for the process's.</param>
    /// <returns>The options.</returns>
    /// <exception cref="ArgumentException">A value isn't valid.</exception>
    public static LogOptions ForServer(
        IReadOnlyList<string> levels, bool verbose, string? format, Func<string, string?>? environment = null) =>
        TryCreate(levels, verbose, format, environment, out var options, out var error)
            ? options
            : throw new ArgumentException(error);

    private static bool TryCreate(
        IReadOnlyList<string> levels,
        bool verbose,
        string? format,
        Func<string, string?>? environment,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LogOptions? options,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(levels);
        environment ??= Environment.GetEnvironmentVariable;
        options = null;

        var rules = new Dictionary<string, LogLevel>(ServerRules, StringComparer.OrdinalIgnoreCase);
        var fromEnvironment = (environment(LevelVariable) ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!TryApply(rules, fromEnvironment, LevelVariable, out error))
            return false;
        if (verbose)
            rules[AnyCategory] = LogLevel.Debug;
        if (!TryApply(rules, levels, "--log-level", out error))
            return false;

        var formatVariable = environment(FormatVariable);
        var (name, value) = format is not null ? ("--log-format", format)
            : string.IsNullOrWhiteSpace(formatVariable) ? ("--log-format", "text")
            : (FormatVariable, formatVariable.Trim());
        var json = string.Equals(value, "json", StringComparison.OrdinalIgnoreCase);
        if (!json && !string.Equals(value, "text", StringComparison.OrdinalIgnoreCase))
        {
            error = $"{name} must be text or json, not '{value}'.";
            return false;
        }

        options = new LogOptions(rules, json);
        return true;
    }

    private static bool TryApply(
        Dictionary<string, LogLevel> rules,
        IEnumerable<string> values,
        string source,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)
    {
        foreach (var value in values)
        {
            var separator = value.LastIndexOf('=');
            var category = separator < 0 ? AnyCategory : value[..separator].Trim();
            if ((separator >= 0 && category.Length == 0)
                || category.Count(c => c == '*') > 1
                || !TryParseLevel(value[(separator + 1)..].Trim(), out var level))
            {
                error = $"{source}: '{value}' is not a level (trace, debug, information, warning, error, critical or none) or CATEGORY=LEVEL.";
                return false;
            }

            rules[category] = level;
        }

        error = null;
        return true;
    }

    private static bool TryParseLevel(string text, out LogLevel level)
    {
        LogLevel? parsed = text.ToLowerInvariant() switch
        {
            "trace" => LogLevel.Trace,
            "debug" => LogLevel.Debug,
            "information" or "info" => LogLevel.Information,
            "warning" or "warn" => LogLevel.Warning,
            "error" => LogLevel.Error,
            "critical" => LogLevel.Critical,
            "none" => LogLevel.None,
            _ => null,
        };
        level = parsed ?? LogLevel.None;
        return parsed is not null;
    }
}
