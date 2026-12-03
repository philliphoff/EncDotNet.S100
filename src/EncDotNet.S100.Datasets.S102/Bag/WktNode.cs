using System.Text;

namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// One element of a well-known text (WKT 1 or WKT 2) CRS definition:
/// a keyword and its bracketed values, which are text, numbers (kept as
/// text) or nested elements. Enough to read names, parameters and
/// authority codes; it doesn't check the WKT grammar.
/// </summary>
internal sealed class WktNode
{
    private WktNode(string keyword, IReadOnlyList<object> values)
    {
        Keyword = keyword;
        Values = values;
    }

    /// <summary>The keyword, upper case (<c>PROJCS</c>, <c>DATUM</c>, …).</summary>
    public string Keyword { get; }

    /// <summary>The values: <see cref="string"/> or <see cref="WktNode"/>.</summary>
    public IReadOnlyList<object> Values { get; }

    /// <summary>The first value when it's text: an element's name.</summary>
    public string? Name => Values.Count > 0 && Values[0] is string name ? name : null;

    /// <summary>The nested elements.</summary>
    public IEnumerable<WktNode> Children => Values.OfType<WktNode>();

    /// <summary>The nested elements at any depth, in document order.</summary>
    public IEnumerable<WktNode> Descendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var descendant in child.Descendants())
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Parses WKT, or returns <c>null</c> when the text isn't a bracketed WKT element.</summary>
    public static WktNode? TryParse(string text)
    {
        int position = 0;
        var node = ParseNode(text, ref position);
        SkipSpace(text, ref position);
        return node is not null && position == text.Length ? node : null;
    }

    private static WktNode? ParseNode(string text, ref int position)
    {
        SkipSpace(text, ref position);
        int start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
        {
            position++;
        }

        if (position == start || position >= text.Length || text[position] is not ('[' or '('))
        {
            return null;
        }

        var keyword = text[start..position].ToUpperInvariant();
        char close = text[position] == '[' ? ']' : ')';
        position++;
        var values = new List<object>();
        while (true)
        {
            SkipSpace(text, ref position);
            if (position >= text.Length)
            {
                return null;
            }

            if (text[position] == close)
            {
                position++;
                return new WktNode(keyword, values);
            }

            if (values.Count > 0)
            {
                if (text[position] != ',')
                {
                    return null;
                }

                position++;
                SkipSpace(text, ref position);
            }

            if (position >= text.Length)
            {
                return null;
            }

            if (text[position] == '"')
            {
                if (ParseQuoted(text, ref position) is not { } quoted)
                {
                    return null;
                }

                values.Add(quoted);
            }
            else if (char.IsLetter(text[position]) && Lookahead(text, position) is '[' or '(')
            {
                if (ParseNode(text, ref position) is not { } child)
                {
                    return null;
                }

                values.Add(child);
            }
            else
            {
                int tokenStart = position;
                while (position < text.Length && text[position] is not (',' or ']' or ')') && !char.IsWhiteSpace(text[position]))
                {
                    position++;
                }

                if (position == tokenStart)
                {
                    return null;
                }

                values.Add(text[tokenStart..position]);
            }
        }
    }

    private static char Lookahead(string text, int position)
    {
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
        {
            position++;
        }

        return position < text.Length ? text[position] : '\0';
    }

    private static string? ParseQuoted(string text, ref int position)
    {
        var builder = new StringBuilder();
        position++;
        while (position < text.Length)
        {
            char c = text[position++];
            if (c == '"')
            {
                // A doubled quote is a literal quote (WKT 2).
                if (position < text.Length && text[position] == '"')
                {
                    builder.Append('"');
                    position++;
                    continue;
                }

                return builder.ToString();
            }

            builder.Append(c);
        }

        return null;
    }

    private static void SkipSpace(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
        {
            position++;
        }
    }
}
