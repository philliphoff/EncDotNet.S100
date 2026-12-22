using System.Globalization;
using System.Text;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

/// <summary>The wording the tab and the map share, so a width reads the same in both (D7).</summary>
internal static class CrossSectionText
{
    /// <summary>A time without its date, in the user's Local or UTC setting.</summary>
    public static string Clock(DateTimeOffset time, TimeFormat format) => format == TimeFormat.Utc
        ? time.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)
        : time.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);

    /// <summary>The stretches worth showing: one deep sample on its own has no width.</summary>
    public static IEnumerable<CrossSectionStretch> Shown(CrossSectionEvaluation evaluation) =>
        evaluation.Stretches.Where(s => s.Width.TotalMetres >= 1);

    /// <summary>The stretch the headline width is of, or <c>null</c> when none is deep enough.</summary>
    public static CrossSectionStretch? Widest(CrossSectionEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        return evaluation.Stretches.FirstOrDefault(s => s.Width == evaluation.NavigableWidth);
    }

    /// <summary>The headline: <c>141 m</c>, <c>≥ 80 m</c> (D16, D17) or <c>0 m</c>; <c>null</c> outside the water-level data (D19).</summary>
    public static string? Width(CrossSectionEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        if (evaluation.NavigableWidth is not { } width)
            return null;
        return Widest(evaluation) is { } stretch
            ? Width(stretch)
            : string.Format(CultureInfo.CurrentCulture, Strings.CrossSection_WidthFormat, Metres(width.TotalMetres));
    }

    /// <summary>One stretch's width.</summary>
    public static string Width(CrossSectionStretch stretch)
    {
        ArgumentNullException.ThrowIfNull(stretch);
        return string.Format(
            CultureInfo.CurrentCulture,
            stretch.IsAtLeast ? Strings.CrossSection_WidthAtLeastFormat : Strings.CrossSection_WidthFormat,
            Metres(stretch.Width.TotalMetres));
    }

    /// <summary>A distance along the line in whole metres, never rounded up.</summary>
    public static string Metres(double metres) => Math.Floor(metres + 1e-6).ToString("#,0", CultureInfo.CurrentCulture);

    /// <summary>A height relative to chart datum with its sign, in the depth unit.</summary>
    public static string Height(double metres, DepthUnit unit)
    {
        var text = PassageFormatting.Format(Math.Abs(metres), PassageQuantity.Depth, unit);
        var isZero = PassageFormatting.Number(Math.Abs(metres), PassageQuantity.Depth, unit)
            == PassageFormatting.Number(0, PassageQuantity.Depth, unit);
        return isZero ? text : (metres < 0 ? "−" : "+") + text;
    }

    /// <summary>A charted depth in the depth unit; a drying height is negative.</summary>
    public static string Depth(double metres, DepthUnit unit) => metres < 0
        ? "−" + PassageFormatting.Format(-metres, PassageQuantity.Depth, unit)
        : PassageFormatting.Format(metres, PassageQuantity.Depth, unit);

    /// <summary>The sample nearest a distance from A.</summary>
    public static CrossSectionSample SampleAt(CrossSection section, double metres)
    {
        ArgumentNullException.ThrowIfNull(section);
        var index = (int)Math.Round(metres / section.SampleSpacing.TotalMetres, MidpointRounding.AwayFromZero);
        return section.Samples[Math.Clamp(index, 0, section.Samples.Count - 1)];
    }

    /// <summary>A danger's charted class in words: <c>UnderwaterAwashRock</c> is "Underwater awash rock".</summary>
    public static string DangerName(string featureType)
    {
        var words = new StringBuilder(featureType.Length + 4);
        for (var i = 0; i < featureType.Length; i++)
        {
            var c = featureType[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(featureType[i - 1]))
                words.Append(' ').Append(char.ToLowerInvariant(c));
            else
                words.Append(c);
        }

        return words.ToString();
    }
}
