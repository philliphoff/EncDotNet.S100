using System.Globalization;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.InputSets;

/// <summary>What the lists of inputs say while an <see cref="InputSet"/> is applied.</summary>
internal static class InputSetText
{
    /// <summary>What a set does to one kind of inputs.</summary>
    /// <param name="set">The applied set, or <see langword="null"/>.</param>
    /// <param name="sources">How many sources of the kind it has.</param>
    /// <returns>A line for the list, or <see langword="null"/> when the set leaves this kind alone.</returns>
    public static string? Banner(InputSet? set, int sources) => set switch
    {
        null => null,
        { Replaces: true } => Format(Strings.InputSet_ReplacesFormat, set.Name),
        _ => sources > 0 ? Format(Strings.InputSet_AddsFormat, set.Name) : null,
    };

    /// <summary>What a set does to the sonars.</summary>
    /// <param name="set">The applied set, or <see langword="null"/>.</param>
    /// <param name="holdsUsers">Whether a sonar that the user switched on is kept off.</param>
    /// <returns>A line for the list, or <see langword="null"/> when the set leaves the sonars alone.</returns>
    public static string? SonarBanner(InputSet? set, bool holdsUsers) =>
        set is { Replaces: false } && holdsUsers
            ? Format(Strings.InputSet_SonarAsideFormat, set.Name)
            : Banner(set, set?.Sonars.Count ?? 0);

    private static string Format(string format, string name) => string.Format(CultureInfo.CurrentCulture, format, name);
}
