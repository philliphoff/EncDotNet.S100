using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EncDotNet.S100.Translations;

/// <summary>Who is behind a translation.</summary>
internal enum TranslationStatus
{
    /// <summary>A machine translated it and nobody has checked it.</summary>
    Machine,

    /// <summary>A person wrote it or approved it.</summary>
    Reviewed,
}

/// <summary>
/// What is known about a translated entry: who is behind it, and which English
/// text it was made from. It is the entry's <c>&lt;comment&gt;</c>, such as
/// <c>reviewed 1a2b3c4d</c>, so the text and its state change together.
/// </summary>
/// <param name="Status">Who is behind it.</param>
/// <param name="SourceHash">The <see cref="Hash"/> of the English text it was made from.</param>
internal sealed record TranslationState(TranslationStatus Status, string SourceHash)
{
    private const int HashLength = 8;

    /// <summary>The first 8 hexadecimal digits of the SHA-256 of <paramref name="english"/>.</summary>
    /// <param name="english">The English text.</param>
    public static string Hash(string english)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(english)))[..HashLength];

    /// <summary>Reads a comment; <see langword="null"/> when it isn't a state.</summary>
    /// <param name="comment">The entry's comment.</param>
    public static TranslationState? Parse(string? comment)
    {
        var parts = (comment ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts is not [var word, { Length: HashLength } hash] || !hash.All(char.IsAsciiHexDigitLower))
            return null;
        return word switch
        {
            "machine" => new(TranslationStatus.Machine, hash),
            "reviewed" => new(TranslationStatus.Reviewed, hash),
            _ => null,
        };
    }

    /// <summary>The comment to store.</summary>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{(Status == TranslationStatus.Reviewed ? "reviewed" : "machine")} {SourceHash}");
}
