using System.Text.RegularExpressions;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>Replaces known secrets in text with <see cref="Mask"/>.</summary>
/// <remarks>
/// Case is ignored, because ASP.NET Core matches the token in a URL without
/// regard to case. A short secret, which could be part of an ordinary word,
/// is replaced only where it stands alone.
/// </remarks>
internal sealed class SecretRedactor
{
    /// <summary>What a secret is replaced with.</summary>
    public const string Mask = "***";

    private const int ShortSecretLength = 8;

    private readonly Lock _gate = new();
    private volatile Regex[] _secrets = [];

    /// <summary>Adds a secret to replace; <see langword="null"/> or empty adds none.</summary>
    /// <param name="secret">The secret.</param>
    public void Add(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
            return;

        var pattern = Regex.Escape(secret);
        if (secret.Length < ShortSecretLength)
            pattern = "(?<![A-Za-z0-9_-])" + pattern + "(?![A-Za-z0-9_-])";
        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        lock (_gate)
            _secrets = [.. _secrets, regex];
    }

    /// <summary>Whether there is anything to replace.</summary>
    public bool HasSecrets => _secrets.Length > 0;

    /// <summary><paramref name="text"/> with every secret replaced; the same instance when it has none.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The masked text.</returns>
    public string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var secret in _secrets)
            text = secret.Replace(text, Mask);
        return text;
    }
}
