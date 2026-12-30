using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Pipelines.Vector;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia.Scene;

/// <summary>
/// Resolves the default <see cref="SKTypeface"/> used by the headless Skia
/// renderer for text labels.
/// </summary>
/// <remarks>
/// <para>The renderer normally uses <see cref="SKTypeface.Default"/>, which on
/// Linux is backed by <c>fontconfig</c>. When the self-contained
/// <c>SkiaSharp.NativeAssets.Linux.NoDependencies</c> native library is shipped
/// (issue #23), <c>libSkiaSharp.so</c> does not pull in <c>fontconfig</c>, so on
/// a host without <c>fontconfig</c> and a font package installed,
/// <see cref="SKTypeface.Default"/> resolves to an empty typeface
/// (<see cref="SKTypeface.GlyphCount"/> == 0) and labels would render blank.</para>
/// <para>To guarantee the headless render path produces real text without any
/// system font infrastructure, an Open Sans face is embedded and used as a
/// fallback <em>only</em> when the host default is unusable. Where the host does
/// expose fonts (every desktop, and CI runners with <c>fontconfig</c>) the host
/// default is returned unchanged, so existing visual-regression baselines are
/// unaffected.</para>
/// </remarks>
internal static class RendererFonts
{
    private const string EmbeddedFontResource =
        "EncDotNet.S100.Renderers.Skia.Assets.Fonts.OpenSans-Regular.ttf";

    private static readonly Lazy<SKTypeface> LazyDefault = new(ResolveDefault);

    /// <summary>
    /// The typeface to use for label text: the host default when it can render
    /// glyphs, otherwise the embedded Open Sans fallback.
    /// </summary>
    public static SKTypeface Default => LazyDefault.Value;

    // The real "host default unusable" branch (empty SKTypeface.Default on a
    // host without fontconfig) cannot be forced deterministically in a unit test,
    // so end-to-end engagement of the embedded fallback is covered by the arm64
    // Docker render proof (issue #23); Select() below is unit-tested directly.
    private static SKTypeface ResolveDefault() =>
        Select(SKTypeface.Default, LoadEmbeddedFallback) ?? SKTypeface.CreateDefault();

    private static readonly ConcurrentDictionary<(TextFontWeight, TextFontProportion, TextFontSlant), SKTypeface> Faces = new();

    /// <summary>
    /// The typeface for an S-100 Part 9 font weight, proportion and slant.
    /// Medium upright proportional text uses <see cref="Default"/>, so labels
    /// that set none of them are unchanged. Other combinations match an
    /// installed family (a monospaced stack for
    /// <see cref="TextFontProportion.MonoSpaced"/>). For
    /// <see cref="TextFontSlant.Italics"/>, only a slanted face
    /// (<see cref="IsSlanted"/>) is accepted; when none is installed, the
    /// matching upright face is returned so the caller can apply synthetic
    /// oblique instead.
    /// </summary>
    /// <param name="weight">The font weight.</param>
    /// <param name="proportion">The font proportion.</param>
    /// <param name="slant">The font slant.</param>
    public static SKTypeface For(
        TextFontWeight weight,
        TextFontProportion proportion,
        TextFontSlant slant = TextFontSlant.Upright) =>
        weight == TextFontWeight.Medium
        && proportion == TextFontProportion.Proportional
        && slant == TextFontSlant.Upright
            ? Default
            : Faces.GetOrAdd((weight, proportion, slant), static key => Match(key.Item1, key.Item2, key.Item3));

    private static SKTypeface Match(TextFontWeight weight, TextFontProportion proportion, TextFontSlant slant)
    {
        var style = new SKFontStyle(
            weight switch
            {
                TextFontWeight.Light => SKFontStyleWeight.Light,
                TextFontWeight.Bold => SKFontStyleWeight.Bold,
                _ => SKFontStyleWeight.Normal,
            },
            SKFontStyleWidth.Normal,
            slant == TextFontSlant.Italics ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);

        string[] families = proportion == TextFontProportion.MonoSpaced
            ? ["JetBrains Mono", "Menlo", "Consolas", "DejaVu Sans Mono", "Courier New"]
            : [Default.FamilyName];
        var fallback = slant == TextFontSlant.Italics
            ? For(weight, proportion, TextFontSlant.Upright)
            : Default;

        List<SKTypeface>? candidates = null;
        SKTypeface? selected = null;
        try
        {
            selected = SelectMatch(
                families,
                style,
                (family, requestedStyle) =>
                {
                    var candidate = SKFontManager.Default.MatchFamily(family, requestedStyle);
                    if (candidate is not null)
                    {
                        candidates ??= [];
                        candidates.Add(candidate);
                    }
                    return candidate;
                },
                fallback);
            return selected;
        }
        finally
        {
            if (candidates is not null)
            {
                foreach (var candidate in candidates)
                {
                    if (!ReferenceEquals(candidate, selected) && !ReferenceEquals(candidate, fallback))
                        candidate.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Selects the first usable typeface matching <paramref name="style"/> from
    /// <paramref name="families"/>, requiring a slanted face
    /// (<see cref="IsSlanted"/>) when <see cref="SKFontStyle.Slant"/> is not
    /// upright. Returns <paramref name="fallback"/> when no family provides an
    /// acceptable face. Exposed for deterministic testing independent of the
    /// host font configuration.
    /// </summary>
    internal static SKTypeface SelectMatch(
        IEnumerable<string> families,
        SKFontStyle style,
        Func<string, SKFontStyle, SKTypeface?> matchFamily,
        SKTypeface fallback)
    {
        ArgumentNullException.ThrowIfNull(families);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(matchFamily);
        ArgumentNullException.ThrowIfNull(fallback);

        bool requireSlant = style.Slant != SKFontStyleSlant.Upright;
        foreach (var family in families)
        {
            var face = matchFamily(family, style);
            if (IsUsable(face) && (!requireSlant || IsSlanted(face)))
                return face;
        }

        return fallback;
    }

    /// <summary>
    /// Chooses the label typeface: <paramref name="hostDefault"/> when it can
    /// render glyphs, otherwise the embedded fallback produced by
    /// <paramref name="embeddedFactory"/> (only invoked when the host default is
    /// unusable). Falls back to <paramref name="hostDefault"/> if the factory
    /// yields nothing. Exposed for testing so the selection can be validated
    /// deterministically without depending on the host's font configuration.
    /// </summary>
    internal static SKTypeface? Select(SKTypeface? hostDefault, Func<SKTypeface?> embeddedFactory)
    {
        ArgumentNullException.ThrowIfNull(embeddedFactory);

        if (IsUsable(hostDefault))
            return hostDefault;

        return embeddedFactory() ?? hostDefault;
    }

    /// <summary>
    /// Whether the typeface can actually render text (has glyphs and a family
    /// name). An empty <see cref="SKTypeface.Default"/> on a host without
    /// <c>fontconfig</c> fails this check.
    /// </summary>
    internal static bool IsUsable([NotNullWhen(true)] SKTypeface? typeface) =>
        typeface is { GlyphCount: > 0 } && !string.IsNullOrEmpty(typeface.FamilyName);

    /// <summary>
    /// Whether the typeface is already slanted (italic or oblique), so callers
    /// should not apply synthetic <see cref="SKFont.SkewX"/> on top of it.
    /// </summary>
    internal static bool IsSlanted([NotNullWhen(true)] SKTypeface? typeface) =>
        typeface is not null && typeface.FontSlant != SKFontStyleSlant.Upright;

    /// <summary>
    /// Loads the embedded Open Sans fallback face, or <see langword="null"/> if
    /// the resource is missing or cannot be decoded. Exposed for testing so the
    /// fallback can be validated deterministically on hosts that already have a
    /// usable system font (where <see cref="Default"/> would not exercise it).
    /// </summary>
    internal static SKTypeface? LoadEmbeddedFallback()
    {
        try
        {
            using var stream = typeof(RendererFonts).Assembly
                .GetManifestResourceStream(EmbeddedFontResource);
            if (stream is null)
                return null;

            return SKTypeface.FromStream(stream);
        }
        catch
        {
            return null;
        }
    }
}
