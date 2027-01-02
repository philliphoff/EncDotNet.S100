using EncDotNet.S100.Core;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Browser URLs of the SoundCharts website.</summary>
internal static class ProductLinks
{
    /// <summary>The SoundCharts landing page.</summary>
    public const string WebsiteUrl = "https://soundcharts.app/";

    /// <summary>The EncDotNet.S100 / SoundCharts documentation.</summary>
    public const string DocumentationUrl = "https://soundcharts.app/docs/";

    /// <summary>What SoundCharts sends and keeps, and what happens to a feedback report.</summary>
    public const string PrivacyUrl = $"{DocumentationUrl}privacy.html";

    /// <summary>An error's entry on the documentation's error code page.</summary>
    /// <param name="code">The error's code.</param>
    public static string ErrorHelpUrl(ErrorCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return $"{DocumentationUrl}error-codes.html#{code.Id.ToLowerInvariant()}";
    }
}
