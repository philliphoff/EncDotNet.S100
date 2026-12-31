using System.Globalization;
using System.Reflection;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// The languages the UI can be shown in (#2248), and which one it uses. It is
/// separate from the preferred languages for chart text
/// (<see cref="ViewerSettingsService.PreferredLanguageCodes"/>).
/// </summary>
/// <remarks>
/// A language ships by having a <c>Resources/Strings.&lt;language&gt;.resx</c>
/// file: the project lists those files in the assembly's metadata, so there is
/// no second list to keep. The language is chosen once, before any string is
/// read, because XAML's <c>{x:Static}</c> values are read once: a change
/// applies when the viewer restarts.
/// </remarks>
internal sealed class UiLanguages
{
    /// <summary>The assembly metadata key the project writes a shipped language under.</summary>
    internal const string MetadataKey = "UiLanguage";

    /// <summary>The language of the strings in the main assembly, shown where a translation is missing.</summary>
    internal static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>
    /// The language to show when one isn't shipped and .NET knows no link
    /// between the two. Norwegian has two written forms, and readers of
    /// Nynorsk (<c>nn</c>) read Bokmål (<c>nb</c>); <c>no</c> is either.
    /// Readers of European Portuguese, or of Portuguese with no region, read
    /// Brazilian Portuguese (<c>pt-BR</c>).
    /// </summary>
    private static readonly Dictionary<string, string> ReadableInstead = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nn"] = "nb",
        ["no"] = "nb",
        ["pt"] = "pt-BR",
    };

    private static CultureInfo? _systemCulture;

    /// <summary>Creates the list of languages.</summary>
    /// <param name="translations">The languages with translated strings.</param>
    /// <param name="system">The operating system's UI language.</param>
    public UiLanguages(IEnumerable<CultureInfo> translations, CultureInfo system)
    {
        ArgumentNullException.ThrowIfNull(translations);
        ArgumentNullException.ThrowIfNull(system);
        Shipped = [English, .. translations.Where(c => c.Name != English.Name).DistinctBy(c => c.Name).OrderBy(NativeName, StringComparer.InvariantCultureIgnoreCase)];
        System = system;
    }

    /// <summary>The languages the UI can be shown in: English, then the translations by their own names.</summary>
    public IReadOnlyList<CultureInfo> Shipped { get; }

    /// <summary>The operating system's UI language.</summary>
    public CultureInfo System { get; }

    /// <summary>The operating system's UI language, whatever the UI is shown in.</summary>
    public static CultureInfo SystemCulture => _systemCulture ?? CultureInfo.CurrentUICulture;

    /// <summary>The languages this build ships.</summary>
    public static UiLanguages Installed { get; } = new(
        typeof(UiLanguages).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Key == MetadataKey && !string.IsNullOrEmpty(a.Value))
            .Select(a => CultureInfo.GetCultureInfo(a.Value ?? string.Empty)),
        SystemCulture);

    /// <summary>
    /// The shipped language for <paramref name="tag"/>: that language, or the
    /// one it is a regional form of (<c>fr-CA</c> is shown in <c>fr</c>), or
    /// one its readers also read (<c>nn</c> is shown in <c>nb</c>).
    /// </summary>
    /// <param name="tag">A language tag such as <c>fr</c> or <c>pt-BR</c>.</param>
    /// <returns>The language, or <see langword="null"/> when none is shipped for it.</returns>
    public CultureInfo? Find(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        try
        {
            return Find(CultureInfo.GetCultureInfo(tag.Trim()));
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The language the command line asks for with <paramref name="tag"/>: a
    /// shipped one, or the made-up one (<see cref="PseudoLanguage"/>), which
    /// isn't in <see cref="Shipped"/> and can't be saved as the setting.
    /// </summary>
    /// <param name="tag">A language tag such as <c>fr</c> or <c>qps-ploc</c>.</param>
    /// <returns>The language, or <see langword="null"/> when there is none for it.</returns>
    public CultureInfo? FindForRun(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return string.Equals(tag.Trim(), PseudoLanguage.CultureName, StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo(PseudoLanguage.CultureName)
            : Find(tag);
    }

    /// <summary>
    /// The language the UI is shown in for the setting <paramref name="tag"/>:
    /// the system's when it is null or no longer shipped, and English when the
    /// system's isn't shipped either.
    /// </summary>
    /// <param name="tag">The stored language, or <see langword="null"/> for the system's.</param>
    /// <returns>A shipped language.</returns>
    public CultureInfo Resolve(string? tag) => Find(tag) ?? Find(System) ?? English;

    /// <summary>A language's name in that language, such as "Français".</summary>
    /// <param name="culture">The language.</param>
    /// <returns>The name, starting with a capital as in a list.</returns>
    public static string NativeName(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var name = culture.NativeName;
        return name.Length == 0 ? name : culture.TextInfo.ToUpper(name[..1]) + name[1..];
    }

    /// <summary>
    /// Shows the UI's strings in <paramref name="culture"/>. Numbers and dates
    /// keep the user's own culture. Call it before anything reads a string.
    /// </summary>
    /// <param name="culture">The language.</param>
    public static void Use(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        _systemCulture ??= CultureInfo.CurrentUICulture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Strings.Culture = culture;
    }

    /// <summary>
    /// The language to switch to at startup for the setting <paramref name="tag"/>,
    /// or <see langword="null"/> to stay in the system's. .NET finds the strings
    /// of the system's own language and of the one it is a regional form of, so
    /// those need no switch.
    /// </summary>
    /// <param name="tag">The asked-for language, or <see langword="null"/> for the system's.</param>
    /// <returns>A shipped language, or <see langword="null"/>.</returns>
    public CultureInfo? SwitchFor(string? tag) => Find(tag) ?? (FindSelfOrParent(System) is null ? Find(System) : null);

    /// <summary>
    /// Shows the UI in the language this run asks for: the command line's, or
    /// the saved one. With neither, or one that isn't shipped, it is the
    /// system's.
    /// </summary>
    /// <param name="options">The command line.</param>
    public static void UseFor(ViewerCommandSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var culture = options.Language is { } tag
            ? Installed.FindForRun(tag)
            : Installed.SwitchFor(StartupSettingsFactory.Create(options).UiLanguage);
        if (culture is not null)
            Use(culture);
    }

    private CultureInfo? Find(CultureInfo culture)
        => FindSelfOrParent(culture)
            ?? (ReadableInstead.TryGetValue(culture.TwoLetterISOLanguageName, out var other)
                ? FindSelfOrParent(CultureInfo.GetCultureInfo(other))
                : null);

    private CultureInfo? FindSelfOrParent(CultureInfo culture)
    {
        for (var c = culture; c.Name.Length > 0; c = c.Parent)
        {
            if (Shipped.FirstOrDefault(s => string.Equals(s.Name, c.Name, StringComparison.OrdinalIgnoreCase)) is { } shipped)
                return shipped;
        }

        return null;
    }
}
