using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Keeps the viewer's text translatable (#2245): no literal text in views or
/// assigned to text properties in code, and every <see cref="Strings"/>
/// property backed by a resource that formats in any language.
/// </summary>
public sealed partial class LocalizationGuardTests
{
    /// <summary>Attributes a user reads or a screen reader announces.</summary>
    private static readonly HashSet<string> TextAttributes =
    [
        "Text", "Content", "Header", "Title", "Label", "Caption", "Description", "Message",
        "PlaceholderText", "Watermark", "OnContent", "OffContent", "CloseButtonToolTip",
        "ToolTip", "ToolTip.Tip", "AutomationProperties.Name", "AutomationProperties.HelpText",
    ];

    /// <summary>Elements whose own text is shown.</summary>
    private static readonly HashSet<string> TextElements =
        ["TextBlock", "SelectableTextBlock", "Run", "Span", "Bold", "Italic", "Label", "Button", "ComboBoxItem", "String"];

    /// <summary>Text that is the same in every language.</summary>
    private static readonly HashSet<string> SameInEveryLanguage =
    [
        // A file format.
        "JSON",
        // AML product codes (STANAG 7170).
        "CLB", "ESB", "LBO", "SBO", "MFF", "RAL",
    ];

    /// <summary>Text whose item before a counted word isn't its number.</summary>
    private static readonly HashSet<string> NotACount =
    [
        // {0} is a product.
        nameof(Strings.Catalogues_Toast_MatchFormat),
        nameof(Strings.DisplayCombination_Change_SubLayerFormat),
        nameof(Strings.DisplayCombination_Change_ViewingGroupsFormat),
        nameof(Strings.Pick_Depth_Source_SoundingFormat),
        nameof(Strings.Tooltip_Edition_TranslatedFormat),
        // {0} is a severity.
        nameof(Strings.Tooltip_ValidationSeverityToggleFormat),
        // "(s)" is the unit, seconds.
        nameof(Strings.SonarInputs_Label_Clock),
    ];

    [Fact]
    public void Views_have_no_literal_text()
    {
        var literals = ViewerFiles("*.axaml")
            .SelectMany(f => LiteralText(XDocument.Load(f, LoadOptions.SetLineInfo)).Select(t => $"{Relative(f)}:{t}"))
            .ToList();

        Assert.True(literals.Count == 0,
            "This text can't be translated; add it to Resources/Strings.resx and use {x:Static loc:Strings.Key}:\n"
            + string.Join('\n', literals));
    }

    [Theory]
    [InlineData("<TextBlock Text='Details' />")]
    [InlineData("<Button ToolTip.Tip='Show more' />")]
    [InlineData("<Button AutomationProperties.Name='Show more' />")]
    [InlineData("<TextBlock Text='{Binding Total, StringFormat=Total {0}}' />")]
    [InlineData("<TextBlock Text=\"{Binding Total, StringFormat='{}{0} total'}\" />")]
    [InlineData("<TextBlock>Details</TextBlock>")]
    [InlineData("<Setter Property='Content' Value='Details' />")]
    public void The_view_check_finds_literal_text(string xaml)
        => Assert.Single(LiteralText(XDocument.Parse(xaml)));

    [Theory]
    [InlineData("<TextBlock Text='{x:Static Strings.Details}' />")]
    [InlineData("<TextBlock Text='{Binding Count, StringFormat={x:Static Strings.Details}}' />")]
    [InlineData("<TextBlock Text='{Binding Value, StringFormat=N1}' />")]
    [InlineData("<TextBlock Text='{Binding At, StringFormat={}{0:HH:mm}}' />")]
    [InlineData("<Button AutomationProperties.AutomationId='{Binding Id, StringFormat=Dock.Tab.{0}}' />")]
    [InlineData("<TextBlock Text=' · ' Name='Separator' />")]
    [InlineData("<TextBlock Text='JSON' />")]
    public void The_view_check_accepts_text_that_is_not_literal(string xaml)
        => Assert.Empty(LiteralText(XDocument.Parse(xaml.Replace("x:Static", "Static", StringComparison.Ordinal))));

    [Fact]
    public void Code_assigns_no_literal_text()
    {
        // Only plain assignments to text properties: text passed through
        // variables shows up with --language qps-ploc instead.
        var literals = ViewerFiles("*.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: f, Line: line, Number: i + 1)))
            .Where(l => LiteralAssignment().IsMatch(l.Line) && !l.Line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Select(l => $"{Relative(l.File)}:{l.Number}: {l.Line.Trim()}")
            .ToList();

        Assert.True(literals.Count == 0,
            "This text can't be translated; add it to Resources/Strings.resx and use Strings.Key:\n" + string.Join('\n', literals));
    }

    [Fact]
    public void Every_string_has_a_resource()
    {
        var missing = typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(string) && Strings.Find(p.Name, CultureInfo.InvariantCulture) is null)
            .Select(p => p.Name)
            .ToList();

        Assert.True(missing.Count == 0, "These Strings properties show their key; add them to Strings.resx:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void Every_plural_text_has_its_English_forms()
    {
        // Some of them are the Library's, which it shares with the s100 tool.
        var resources = Resources().Concat(LibraryResources()).ToDictionary(r => r.Key, r => r.Value);
        var bad = typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(PluralText))
            .Select(p => p.Name)
            .Where(name => !resources.TryGetValue(name + "_one", out var one)
                || !resources.TryGetValue(name + "_other", out var other)
                || CompositeFormat.Parse(one).MinimumArgumentCount > CompositeFormat.Parse(other).MinimumArgumentCount)
            .ToList();

        Assert.True(bad.Count == 0, "These need matching _one and _other entries in Strings.resx or LibraryText.resx:\n" + string.Join('\n', bad));
    }

    [Fact]
    public void Counted_things_are_plural_texts()
    {
        // The nouns that change with the number in the plural texts there are:
        // "{0} datasets" anywhere else has no singular, and no other forms.
        var all = Resources().Concat(LibraryResources()).ToList();
        var forms = all.ToDictionary(r => r.Key, r => r.Value);
        var counted = all.Where(r => r.Key.EndsWith("_other", StringComparison.Ordinal))
            .Select(r => (Other: r.Value, One: forms.GetValueOrDefault(r.Key[..^"other".Length] + "one")))
            .Where(f => f.One is not null)
            .SelectMany(f => Words(f.Other).Where(w => Words(f.One!).Any(one => IsPluralOf(w, one))))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var bad = all
            .Where(r => !r.Key.EndsWith("_one", StringComparison.Ordinal) && !r.Key.EndsWith("_other", StringComparison.Ordinal))
            .Where(r => r.Value.Contains("(s)", StringComparison.Ordinal)
                || CountedThing().Matches(r.Value).Any(m => Words(m.Groups["thing"].Value).Any(counted.Contains)))
            .Where(r => !NotACount.Contains(r.Key))
            .Select(r => $"{r.Key}: {r.Value}")
            .ToList();

        Assert.NotEmpty(counted);
        Assert.True(bad.Count == 0, "Make these a PluralText, with _one and _other entries:\n" + string.Join('\n', bad));
    }

    [Fact]
    public void Code_does_not_choose_the_singular_itself()
    {
        var bad = ViewerFiles("*.cs")
            .SelectMany(f => OwnSingular().Matches(File.ReadAllText(f)).Select(m => $"{Relative(f)}: {m.Value}"))
            .ToList();

        Assert.True(bad.Count == 0, "Other languages have more forms than two; use a PluralText:\n" + string.Join('\n', bad));
    }

    [Fact]
    public void Performance_profiles_have_names()
        => Assert.All(Enum.GetValues<PerformanceProfile>().Where(p => p != PerformanceProfile.Auto && p != PerformanceProfile.Balanced),
            p => Assert.NotEqual(p.ToString(), PerformanceProfileNameConverter.Name(p)));

    [Fact]
    public void Formats_are_valid_and_survive_the_pseudo_language()
    {
        var pseudo = CultureInfo.GetCultureInfo(PseudoLanguage.CultureName);
        var bad = new List<string>();
        foreach (var (key, english) in Resources())
        {
            var translated = Strings.Find(key, pseudo);
            Assert.NotNull(translated);
            if (!english.Contains('{', StringComparison.Ordinal))
                continue;
            try
            {
                if (CompositeFormat.Parse(english).MinimumArgumentCount != CompositeFormat.Parse(translated).MinimumArgumentCount)
                    bad.Add($"{key}: \"{english}\" became \"{translated}\"");
            }
            catch (FormatException e)
            {
                bad.Add($"{key}: \"{english}\": {e.Message}");
            }
        }

        Assert.True(bad.Count == 0, "These composite formats are broken:\n" + string.Join('\n', bad));
    }

    private static IEnumerable<string> LiteralText(XDocument document)
    {
        foreach (var element in document.Descendants())
        {
            var where = $"{((IXmlLineInfo)element).LineNumber} <{element.Name.LocalName}>";
            foreach (var attribute in element.Attributes())
            {
                var name = attribute.Name.LocalName;
                if (element.Name.LocalName == "Setter" && name == "Value")
                    name = ((string?)element.Attribute("Property") ?? "").Trim('(', ')');
                if (TextAttributes.Contains(name) && IsLiteral(attribute.Value))
                    yield return $"{where} {name}=\"{attribute.Value}\"";
            }

            if (TextElements.Contains(element.Name.LocalName))
            {
                foreach (var text in element.Nodes().OfType<XText>().Where(t => IsLiteral(t.Value.Trim())))
                    yield return $"{where} {text.Value.Trim()}";
            }
        }
    }

    private static bool IsLiteral(string value)
    {
        if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal))
        {
            // A markup extension: only a format written in it can hold text.
            // Without an item it is a format specifier such as N1.
            var format = StringFormat().Match(value).Groups["format"].Value;
            if (!format.Contains("{0", StringComparison.Ordinal))
                return false;
            value = format;
        }

        return !SameInEveryLanguage.Contains(value) && Word().IsMatch(FormatItem().Replace(value, " "));
    }

    private static bool IsPluralOf(string word, string one)
        => word.Equals(one + "s", StringComparison.OrdinalIgnoreCase)
            || word.Equals(one + "es", StringComparison.OrdinalIgnoreCase)
            || (one.EndsWith('y') && word.Equals(one[..^1] + "ies", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Words(string text) => Word().Matches(text).Select(m => m.Value);

    private static IEnumerable<(string Key, string Value)> Resources()
        => ResourcesOf(LibraryTestContext.RepoFile("src", "EncDotNet.S100.Viewer", "Resources", "Strings.resx"));

    private static IEnumerable<(string Key, string Value)> LibraryResources()
        => ResourcesOf(LibraryTestContext.RepoFile("src", "EncDotNet.S100.Collections", "Library", "LibraryText.resx"));

    private static IEnumerable<(string Key, string Value)> ResourcesOf(string file)
        => XDocument.Load(file)
            .Root!.Elements("data")
            .Select(d => ((string)d.Attribute("name")!, (string?)d.Element("value") ?? ""));

    private static string ViewerFolder
        => Path.GetDirectoryName(LibraryTestContext.RepoFile("src", "EncDotNet.S100.Viewer", "App.axaml"))!;

    private static string Relative(string file) => Path.GetRelativePath(ViewerFolder, file);

    private static IEnumerable<string> ViewerFiles(string pattern)
        => Directory.EnumerateFiles(ViewerFolder, pattern, SearchOption.AllDirectories)
            .Where(f => Relative(f).Split(Path.DirectorySeparatorChar)[0] is not ("obj" or "bin"));

    [GeneratedRegex(@"StringFormat=(?<format>.*)\}$", RegexOptions.CultureInvariant)]
    private static partial Regex StringFormat();

    [GeneratedRegex(@"\{[^{}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex FormatItem();

    // The number, then at most one more word before the thing: "{0} new runs".
    [GeneratedRegex(@"\{\d+[^{}]*\}(?<thing>( [\p{L}-]+){1,2})", RegexOptions.CultureInvariant)]
    private static partial Regex CountedThing();

    [GeneratedRegex(@"==\s*1\s*\?\s*(string\.Format\([^,]*,\s*)?Strings\.\w+", RegexOptions.CultureInvariant)]
    private static partial Regex OwnSingular();

    [GeneratedRegex(@"\p{L}{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"(\b(Text|Content|Header|Title|Watermark|PlaceholderText|ToolTip|Tooltip|HelpText|Caption)\s*=\s*|\b(SetTip|SetName|SetHelpText)\([^"",]*,\s*)\$?@?""[^""]*\p{L}{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralAssignment();
}
