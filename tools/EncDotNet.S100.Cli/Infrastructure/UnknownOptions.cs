using Spectre.Console.Cli.Help;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Finds options on the command line that the command doesn't have, so that a
/// misspelt option is an error rather than ignored (issue #2271).
/// </summary>
/// <remarks>
/// Spectre.Console.Cli ignores unknown options unless its strict parsing is
/// on. Strict parsing isn't usable: with it, an option at the end of the line
/// whose value is missing gets the text <c>__default_command</c> as its value
/// instead of an error (0.57.2). A check inside a command would come after its
/// settings are validated, so a missing file would hide the misspelling.
/// </remarks>
internal static class UnknownOptions
{
    /// <summary>
    /// Describes each unknown option in <paramref name="args"/>, with the
    /// closest option the command has, if any is close.
    /// </summary>
    /// <param name="model">The command model.</param>
    /// <param name="args">The command line.</param>
    /// <returns>
    /// One message per unknown option. Empty when there are none, or when the
    /// arguments don't name a command, which Spectre.Console.Cli reports itself.
    /// </returns>
    public static IReadOnlyList<string> Find(ICommandModel model, IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(args);

        ICommandContainer container = model;
        ICommandInfo? command = null;
        var path = new List<string>();
        var options = new List<ICommandOption>();
        var given = new List<string>();

        foreach (var arg in args)
        {
            // What follows "--" isn't parsed as options.
            if (arg == "--")
                break;

            if (OptionName(arg) is { } name)
            {
                given.Add(name);
            }
            else if (command is null or { IsBranch: true })
            {
                command = container.Commands.FirstOrDefault(c => string.Equals(c.Name, arg, StringComparison.OrdinalIgnoreCase));
                if (command is null)
                    return [];
                container = command;
                path.Add(command.Name);
                options.AddRange(command.Parameters.OfType<ICommandOption>());
            }
        }

        if (command is null)
            return [];

        var longNames = options.SelectMany(o => o.LongNames).Append("help").ToHashSet(StringComparer.Ordinal);
        var shortNames = options.SelectMany(o => o.ShortNames).Append("h").ToHashSet(StringComparer.Ordinal);
        var visible = options.Where(o => !o.IsHidden).SelectMany(o => o.LongNames).Distinct(StringComparer.Ordinal).ToList();

        var messages = new List<string>();
        foreach (var name in given.Distinct(StringComparer.Ordinal))
        {
            if (name.StartsWith("--", StringComparison.Ordinal))
            {
                if (longNames.Contains(name[2..]))
                    continue;
                var hint = Closest(name[2..], visible) is { } closest ? $" Did you mean '--{closest}'?" : "";
                messages.Add($"Unknown option '{name}' for '{string.Join(' ', path)}'.{hint}");
            }
            else
            {
                // -abc is the short options a, b and c.
                foreach (var letter in name[1..].Select(c => c.ToString()).Where(c => !shortNames.Contains(c)))
                    messages.Add($"Unknown option '-{letter}' for '{string.Join(' ', path)}'.");
            }
        }

        return messages;
    }

    /// <summary>
    /// The option <paramref name="arg"/> names, with its dashes and without a
    /// value (<c>--name=value</c>), or <see langword="null"/> when it is a value,
    /// such as the negative coordinate <c>-70.3,42.1</c>.
    /// </summary>
    private static string? OptionName(string arg)
    {
        var dashes = arg.StartsWith("--", StringComparison.Ordinal) ? 2 : 1;
        if (arg.Length <= dashes || arg[0] != '-' || !char.IsAsciiLetter(arg[dashes]))
            return null;

        var end = arg.IndexOfAny(['=', ':']);
        return end < 0 ? arg : arg[..end];
    }

    /// <summary>
    /// The name nearest to <paramref name="name"/> by edit distance, when at
    /// most a third of its letters (and at least two) differ.
    /// </summary>
    private static string? Closest(string name, IEnumerable<string> candidates)
    {
        var nearest = candidates
            .Select(c => (Name: c, Distance: Distance(name.ToLowerInvariant(), c.ToLowerInvariant())))
            .OrderBy(c => c.Distance)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .FirstOrDefault();
        return nearest.Name is not null && nearest.Distance <= Math.Max(2, name.Length / 3) ? nearest.Name : null;
    }

    /// <summary>The Levenshtein distance between two strings.</summary>
    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j], current[j - 1]) + 1);
            }

            previous = current;
        }

        return previous[b.Length];
    }
}
