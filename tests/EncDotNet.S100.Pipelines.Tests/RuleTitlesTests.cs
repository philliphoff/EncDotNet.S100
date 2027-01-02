using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Tests;

/// <summary>
/// Every validation rule of the libraries has a title, and a text a host can
/// translate (#2253).
/// </summary>
/// <remarks>
/// After adding a rule or changing a title, update <c>RuleTitles.resx</c> with
/// <c>S100_UPDATE_RULE_TITLES=1 dotnet test tests/EncDotNet.S100.Pipelines.Tests</c>.
/// </remarks>
public class RuleTitlesTests
{
    private const string UpdateVariable = "S100_UPDATE_RULE_TITLES";
    private const string Note = "Title of a validation rule: what should be true of the data.";

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static readonly IReadOnlyDictionary<string, Rule> Rules = FindRules();

    [Fact]
    public void Every_rule_has_a_title()
    {
        // S-57 and S-101 alone have about a thousand, so few rules means they weren't found.
        Assert.True(Rules.Count > 1200, $"Only {Rules.Count} rules were found.");
        var untitled = Rules.Where(r => string.IsNullOrWhiteSpace(r.Value.Title)).Select(r => r.Key).ToArray();
        Assert.True(untitled.Length == 0, $"Give these rules a title with WithDescription (S58RuleDescriptions for S-57): {string.Join(", ", untitled)}");
    }

    [Fact]
    public void Every_title_has_a_text_that_can_be_translated()
    {
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Update();
            return;
        }

        var texts = Load().Elements("data").ToDictionary(Name, Value);
        var different = Rules.Where(r => texts.GetValueOrDefault(r.Key) != r.Value.Title).Select(r => r.Key)
            .Concat(texts.Keys.Where(k => !Rules.ContainsKey(k))).Order(StringComparer.Ordinal).ToArray();
        Assert.True(different.Length == 0,
            $"RuleTitles.resx differs from the rules for: {string.Join(", ", different)}. Run this test with {UpdateVariable}=1 to update it.");
        Assert.All(Rules.Where(r => r.Key != RuleTitles.AxisOrderKey), r =>
        {
            var title = RuleTitles.Of(new ValidationRuleInfo(r.Key, r.Value.Title));
            Assert.False(title.IsList, r.Key);
            Assert.Equal(r.Value.Title, title.GetText(English));
        });
    }

    [Theory]
    [InlineData("S-104")]
    [InlineData("S-421")]
    public void The_axis_order_title_is_the_same_for_every_product(string product)
    {
        var title = RuleTitles.Of(new ValidationRuleInfo(AxisOrderFindings.RuleIdFor(product), AxisOrderFindings.Description));

        Assert.False(title.IsList);
        Assert.Equal(AxisOrderFindings.Description, title.GetText(English));
    }

    [Theory]
    [InlineData("MY-1")]
    [InlineData("S58-1")]
    public void A_rule_of_the_hosts_own_keeps_its_description(string id)
    {
        Assert.Equal(LocalizableText.Literal("Names are short"), RuleTitles.Of(new ValidationRuleInfo(id, "Names are short")));
    }

    private static Dictionary<string, Rule> FindRules()
    {
        var found = new Dictionary<string, Rule>(StringComparer.Ordinal)
        {
            [RuleTitles.AxisOrderKey] = new(AxisOrderFindings.Description, ValidationSeverity.Warning),
        };
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "EncDotNet.S100.*.dll")
            .Where(f => !f.EndsWith("Tests.dll", StringComparison.Ordinal)))
        {
            foreach (var property in Assembly.Load(AssemblyName.GetAssemblyName(file)).GetTypes()
                .Where(t => !t.ContainsGenericParameters)
                .SelectMany(t => t.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(p => p.GetIndexParameters().Length == 0 && Mentions(p.PropertyType)))
            {
                Add(property.GetValue(null));
            }
        }

        return found;

        static bool Mentions(Type type) =>
            IsRule(type) || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ValidationRuleSet<>) || type.GetGenericArguments().Any(Mentions)));

        void Add(object? value)
        {
            switch (value)
            {
                case null:
                    break;
                case var rule when rule.GetType().GetInterfaces().FirstOrDefault(IsRule) is { } contract:
                    found[(string)contract.GetProperty(nameof(IValidationRule<object>.RuleId))!.GetValue(rule)!] = new(
                        (string)contract.GetProperty(nameof(IValidationRule<object>.Description))!.GetValue(rule)!,
                        (ValidationSeverity)contract.GetProperty(nameof(IValidationRule<object>.DefaultSeverity))!.GetValue(rule)!);
                    break;
                case IEnumerable rules:
                    foreach (var rule in rules)
                        Add(rule);
                    break;
                default:
                    Add(value.GetType().GetProperty(nameof(ValidationRuleSet<object>.Rules))?.GetValue(value));
                    break;
            }
        }
    }

    private sealed record Rule(string Title, ValidationSeverity Severity);

    private static bool IsRule(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IValidationRule<>);

    private static void Update()
    {
        var root = Load();
        var comments = root.Elements("data").ToDictionary(Name, d => (string?)d.Element("comment"));
        root.Elements("data").Remove();
        root.Add(Rules.OrderBy(r => r.Key, StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering)).Select(r => new XElement("data",
            new XAttribute("name", r.Key),
            new XAttribute(XNamespace.Xml + "space", "preserve"),
            new XElement("value", r.Value.Title),
            new XElement("comment", comments.GetValueOrDefault(r.Key) ?? (r.Value.Severity == ValidationSeverity.Critical ? "Safety: " + Note : Note)))));
        File.WriteAllText(ResourcePath(), new XDeclaration("1.0", "utf-8", null) + "\n" + root.ToString().ReplaceLineEndings("\n") + "\n");
    }

    private static XElement Load() => XElement.Load(ResourcePath());

    private static string Name(XElement data) => (string)data.Attribute("name")!;

    private static string Value(XElement data) => (string)data.Element("value")!;

    private static string ResourcePath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EncDotNet.S100.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "src", "EncDotNet.S100.Datasets.Pipelines", "Validation", "RuleTitles.resx");
    }
}
