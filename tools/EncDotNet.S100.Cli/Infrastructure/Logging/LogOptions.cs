using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The logging options every command has (issue #2206):
/// <c>--log-level</c>, <c>--verbose</c> and <c>--log-format</c>, with the
/// <see cref="LevelVariable"/> and <see cref="FormatVariable"/> environment
/// variables behind them.
/// </summary>
/// <remarks>
/// A level applies to every category or, as <c>CATEGORY=LEVEL</c>, to one
/// category and those below it. The most specific category wins, so a general
/// level never overrides the rules for the categories in
/// <see cref="DefaultRules"/>.
/// </remarks>
internal sealed class LogOptions
{
    /// <summary>The <c>--log-level</c> option's template.</summary>
    public const string LevelTemplate = "--log-level <LEVEL>";

    /// <summary>The <c>--log-level</c> option's help text.</summary>
    public const string LevelDescription =
        "The least severe log entries to write (trace, debug, information, warning, error, critical or none), or CATEGORY=LEVEL for one category. Repeatable. Default: S100_LOG_LEVEL, or information for a server and warning for other commands.";

    /// <summary>The <c>--verbose</c> option's template.</summary>
    public const string VerboseTemplate = "--verbose";

    /// <summary>The <c>--verbose</c> option's help text.</summary>
    public const string VerboseDescription = "The same as --log-level debug.";

    /// <summary>The <c>--log-format</c> option's template.</summary>
    public const string FormatTemplate = "--log-format <FORMAT>";

    /// <summary>The <c>--log-format</c> option's help text.</summary>
    public const string FormatDescription =
        "How log entries are written: text, or json for one JSON object per line. Default: S100_LOG_FORMAT, or text.";

    /// <summary>The environment variable behind <c>--log-level</c>.</summary>
    public const string LevelVariable = "S100_LOG_LEVEL";

    /// <summary>The environment variable behind <c>--log-format</c>.</summary>
    public const string FormatVariable = "S100_LOG_FORMAT";

    /// <summary>The key of the level that applies to every category.</summary>
    private const string AnyCategory = "";

    /// <summary>
    /// The levels a command starts from, beside its general one. Client addresses can be personal
    /// data, so they're off until someone names their category. The
    /// frameworks' own information (listening addresses, a line for each
    /// protocol message) repeats the server's.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, LogLevel> DefaultRules = new Dictionary<string, LogLevel>
    {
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

    /// <summary>
    /// The options a command was given. The defaults come first, then the
    /// environment, then <paramref name="verbose"/>, then each
    /// <c>--log-level</c>; a later level for the same category replaces an
    /// earlier one.
    /// </summary>
    /// <param name="destination">Where the log goes: a server starts at information, any other command at warning.</param>
    /// <param name="levels">The <c>--log-level</c> values.</param>
    /// <param name="verbose">Whether <c>--verbose</c> or <c>--debug</c> was given.</param>
    /// <param name="format">The <c>--log-format</c> value.</param>
    /// <param name="environment">Reads an environment variable; <see langword="null"/> for the process's.</param>
    /// <returns>The options.</returns>
    /// <exception cref="FormatException">A value isn't valid. The message names the option or variable.</exception>
    public static LogOptions Create(
        LogDestination destination,
        IReadOnlyList<string> levels,
        bool verbose,
        string? format,
        Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(levels);
        environment ??= Environment.GetEnvironmentVariable;

        var rules = new Dictionary<string, LogLevel>(DefaultRules, StringComparer.OrdinalIgnoreCase)
        {
            [AnyCategory] = destination == LogDestination.Command ? LogLevel.Warning : LogLevel.Information,
        };
        var fromEnvironment = (environment(LevelVariable) ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Apply(rules, fromEnvironment, LevelVariable);
        if (verbose)
            rules[AnyCategory] = LogLevel.Debug;
        Apply(rules, levels, "--log-level");

        var formatVariable = environment(FormatVariable);
        var (name, value) = format is not null ? ("--log-format", format)
            : string.IsNullOrWhiteSpace(formatVariable) ? ("--log-format", "text")
            : (FormatVariable, formatVariable.Trim());
        var json = string.Equals(value, "json", StringComparison.OrdinalIgnoreCase);
        if (!json && !string.Equals(value, "text", StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"{name} must be text or json, not '{value}'.");

        return new LogOptions(rules, json);
    }

    private static void Apply(Dictionary<string, LogLevel> rules, IEnumerable<string> values, string source)
    {
        foreach (var value in values)
        {
            var separator = value.LastIndexOf('=');
            var category = separator < 0 ? AnyCategory : value[..separator].Trim();
            if ((separator >= 0 && category.Length == 0)
                || category.Count(c => c == '*') > 1
                || !TryParseLevel(value[(separator + 1)..].Trim(), out var level))
            {
                throw new FormatException(
                    $"{source}: '{value}' is not a level (trace, debug, information, warning, error, critical or none) or CATEGORY=LEVEL.");
            }

            rules[category] = level;
        }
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
