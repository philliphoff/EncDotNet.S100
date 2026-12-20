namespace EncDotNet.S100.Addins.Protocol;

/// <summary>
/// The rule for an add-in identifier, shared by the host and the SDK. The host
/// uses the identifier to scope secrets (<c>addin.&lt;id&gt;.&lt;option&gt;</c>),
/// environment variables and the add-in's data folder, so it must be safe in
/// all three.
/// </summary>
public static class AddinIdentifiers
{
    /// <summary>The longest allowed identifier.</summary>
    public const int MaxLength = 128;

    /// <summary>
    /// Whether <paramref name="id"/> is a valid add-in identifier: 1 to
    /// <see cref="MaxLength"/> ASCII letters, digits, <c>.</c>, <c>-</c> and
    /// <c>_</c>, starting with a letter or digit, with no <c>..</c>.
    /// </summary>
    /// <param name="id">The candidate identifier.</param>
    /// <returns>Whether it's valid.</returns>
    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength || !char.IsAsciiLetterOrDigit(id[0]))
        {
            return false;
        }

        if (id.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var ch in id)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
