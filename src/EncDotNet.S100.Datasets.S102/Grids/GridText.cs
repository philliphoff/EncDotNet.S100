using System.Globalization;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>Tokenizing and number parsing shared by the text grid readers.</summary>
internal static class GridText
{
    /// <summary>
    /// Splits a line into tokens separated by whitespace and, when
    /// <paramref name="commas"/> is set, commas and semicolons. Returns the
    /// number of tokens, which may exceed <paramref name="tokens"/>'s length;
    /// only the first that many are stored.
    /// </summary>
    public static int Split(ReadOnlySpan<char> line, Span<Range> tokens, bool commas)
    {
        int count = 0;
        int index = 0;
        while (index < line.Length)
        {
            while (index < line.Length && IsSeparator(line[index], commas))
            {
                index++;
            }

            if (index == line.Length)
            {
                break;
            }

            int start = index;
            while (index < line.Length && !IsSeparator(line[index], commas))
            {
                index++;
            }

            if (count < tokens.Length)
            {
                tokens[count] = start..index;
            }

            count++;
        }

        return count;
    }

    /// <summary>Parses an invariant-culture number such as <c>-12.5</c>, <c>1e3</c> or <c>NaN</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool IsSeparator(char c, bool commas) => char.IsWhiteSpace(c) || (commas && c is ',' or ';');
}
