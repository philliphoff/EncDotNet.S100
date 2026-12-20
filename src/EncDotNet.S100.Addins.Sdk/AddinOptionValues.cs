using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Reads and writes option values in the form the host sends them: invariant
/// culture, <see cref="TimeSpan"/> in the <c>c</c> format and enum member
/// names, matched without regard to case. The code the options generator
/// writes calls these methods.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class AddinOptionValues
{
    /// <summary>Gets the value of <paramref name="name"/>, if the map has one that isn't blank.</summary>
    /// <param name="config">The configuration map.</param>
    /// <param name="name">The option name.</param>
    /// <param name="text">The value, trimmed.</param>
    /// <returns>Whether there's a value.</returns>
    public static bool TryGetText(IReadOnlyDictionary<string, string> config, string name, out string text)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            text = value.Trim();
            return true;
        }

        text = string.Empty;
        return false;
    }

    /// <summary>Parses <c>true</c> or <c>false</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseBoolean(string text, out bool value) => bool.TryParse(text, out value);

    /// <summary>Parses a 32-bit whole number.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseInt32(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>Parses a 64-bit whole number.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseInt64(string text, out long value) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>Parses a finite number.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseDouble(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>Parses a non-negative duration.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseDuration(string text, out TimeSpan value) =>
        TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out value) && value >= TimeSpan.Zero;

    /// <summary>Parses an absolute URL.</summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text is valid.</returns>
    public static bool TryParseUrl(string text, [NotNullWhen(true)] out Uri? value) =>
        Uri.TryCreate(text, UriKind.Absolute, out value);

    /// <summary>Parses an enum member's name, without regard to case. Numbers aren't accepted.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the text names a member.</returns>
    public static bool TryParseChoice<TEnum>(string text, out TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var name in Enum.GetNames<TEnum>())
        {
            if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
            {
                value = Enum.Parse<TEnum>(name);
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(bool value) => value ? "true" : "false";

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(TimeSpan value) => value.ToString("c", CultureInfo.InvariantCulture);

    /// <summary>Formats a value as the host sends it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Format(Uri value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.OriginalString;
    }

    /// <summary>Formats an enum value as its member name.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string FormatChoice<TEnum>(TEnum value)
        where TEnum : struct, Enum => value.ToString();

    /// <summary>The message for a required option with no value.</summary>
    /// <param name="name">The option name.</param>
    /// <returns>The message.</returns>
    public static string RequiredMessage(string name) => $"{name} is required.";

    /// <summary>The message for a value that isn't valid for its kind.</summary>
    /// <param name="name">The option name.</param>
    /// <param name="kind">The option's kind.</param>
    /// <returns>The message.</returns>
    public static string InvalidMessage(string name, AddinOptionKind kind) => kind switch
    {
        AddinOptionKind.Boolean => $"{name} must be true or false.",
        AddinOptionKind.Integer => $"{name} must be a whole number.",
        AddinOptionKind.Number => $"{name} must be a number.",
        AddinOptionKind.Duration => $"{name} must be a duration, such as 00:00:10.",
        AddinOptionKind.Url => $"{name} must be an absolute URL.",
        AddinOptionKind.Choice => $"{name} must be one of the listed choices.",
        _ => $"{name} isn't valid.",
    };

    /// <summary>The message for a value outside its <c>[Range]</c>.</summary>
    /// <param name="name">The option name.</param>
    /// <param name="minimum">The smallest allowed value, formatted.</param>
    /// <param name="maximum">The largest allowed value, formatted.</param>
    /// <returns>The message.</returns>
    public static string RangeMessage(string name, string minimum, string maximum) =>
        $"{name} must be between {minimum} and {maximum}.";
}
