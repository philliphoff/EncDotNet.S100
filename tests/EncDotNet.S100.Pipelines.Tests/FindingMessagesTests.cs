using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Tests;

/// <summary>
/// Every message the libraries' validation rules write as a
/// <see cref="ValidationMessage"/> is a text a host can translate (#2253).
/// </summary>
/// <remarks>
/// The sentences are read from the compiled code, so none can be missed. After
/// adding or changing one, update <c>FindingMessages.resx</c> with
/// <c>S100_UPDATE_FINDING_MESSAGES=1 dotnet test tests/EncDotNet.S100.Pipelines.Tests</c>
/// and say in the comment of a new entry what each value is.
/// </remarks>
public partial class FindingMessagesTests
{
    private const string UpdateVariable = "S100_UPDATE_FINDING_MESSAGES";

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    // Before Sentences, which needs it.
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static readonly IReadOnlySet<string> Sentences = FindSentences();

    [Fact]
    public void Every_message_has_a_text_that_can_be_translated()
    {
        // S-57, S-101 and the rest have over four hundred each, so few means they weren't found.
        Assert.True(Sentences.Count > 1300, $"Only {Sentences.Count} sentences were found.");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Update();
            return;
        }

        var texts = Load().Elements("data").Select(Value).ToHashSet(StringComparer.Ordinal);
        var different = Sentences.Except(texts).Select(s => $"missing: {s}").Concat(texts.Except(Sentences).Select(s => $"not used: {s}")).ToArray();
        Assert.True(different.Length == 0,
            $"FindingMessages.resx differs from the rules. Run this test with {UpdateVariable}=1 to update it.\n{string.Join("\n", different)}");
    }

    [Fact]
    public void Translators_are_told_what_every_value_is()
    {
        var missing = Load().Elements("data")
            .Where(d => Placeholder().Matches(Value(d)).Any(p => d.Element("comment")?.Value.Contains($"{{{p.Groups[1].Value}}}", StringComparison.Ordinal) != true))
            .Select(Name).ToArray();
        Assert.True(missing.Length == 0, $"Say in the comment of these entries what each value is: {string.Join(", ", missing)}");
    }

    [Fact]
    public void A_message_of_the_libraries_has_a_text_and_one_of_the_hosts_own_stays_in_English()
    {
        ValidationMessage own = $"{"Wreck A:1.1"} is {2.5} m too short for us.";
        Assert.Equal(LocalizableText.Literal("Wreck A:1.1 is 2.5 m too short for us."), FindingMessages.Of(Finding(own)));

        ValidationMessage ours = $"{"Wreck A:1.1"} has both valueOfSounding and height.";
        var text = FindingMessages.Of(Finding(ours));
        Assert.False(text.IsList);
        Assert.Equal("Wreck A:1.1 has both valueOfSounding and height.", text.GetText(English));
    }

    [Fact]
    public void A_name_in_a_message_is_translated_with_it()
    {
        ValidationMessage edge = $"Edge {5}";
        ValidationMessage ours = $"{edge} isn't referenced by any feature.";
        var text = FindingMessages.Of(Finding(ours));
        Assert.Equal("Edge 5 isn't referenced by any feature.", text.GetText(English));
        Assert.False(Assert.IsType<LocalizableText>(Assert.Single(text.Values)).IsList);

        ValidationMessage own = $"{{Our edge}} {5}";
        ValidationMessage withOwn = $"{own} isn't referenced by any feature.";
        Assert.Equal("{Our edge} 5 isn't referenced by any feature.", FindingMessages.Of(Finding(withOwn)).GetText(English));
    }

    [Fact]
    public void Each_part_of_a_list_in_a_message_is_translated()
    {
        ValidationMessage missing = $"no value for {"datasetTitle"}";
        ValidationMessage purpose = $"datasetPurpose '{"new"}' isn't base or update";
        ValidationMessage ours = $"The dataset identification header has {ValidationMessage.Join("; ", [missing, purpose])}.";

        var text = FindingMessages.Of(ours);

        Assert.Equal("The dataset identification header has no value for datasetTitle; datasetPurpose 'new' isn't base or update.", text.GetText(English));
        var list = Assert.IsType<LocalizableText>(Assert.Single(text.Values));
        Assert.True(list.IsList);
        Assert.All(list.Values, part => Assert.False(Assert.IsType<LocalizableText>(part).IsList));
    }

    [Fact]
    public void A_finding_without_a_localizable_message_keeps_its_message()
    {
        var finding = new ValidationFinding { RuleId = "MY-1", Severity = ValidationSeverity.Error, Message = "Names are {short}." };

        Assert.Equal("Names are {short}.", FindingMessages.Of(finding).GetText(English));
    }

    private static ValidationFinding Finding(ValidationMessage message) => new()
    {
        RuleId = "MY-1",
        Severity = ValidationSeverity.Error,
        Message = message.ToString(),
        LocalizableMessage = message,
    };

    private static HashSet<string> FindSentences()
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "EncDotNet.S100.*.dll")
            .Where(f => !f.EndsWith("Tests.dll", StringComparison.Ordinal)))
        {
            foreach (var type in Assembly.Load(AssemblyName.GetAssemblyName(file)).GetTypes())
            {
                const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var method in type.GetMembers(all).OfType<MethodBase>()
                    .Where(m => m.DeclaringType != typeof(ValidationMessage) || m.Name == nameof(ValidationMessage.AnyOf)))
                    found.UnionWith(SentencesIn(method));
            }
        }
        return found;
    }

    /// <summary>
    /// The interpolated strings a method makes into a <see cref="ValidationMessage"/>:
    /// the compiler writes each as a constructor call with the number of values,
    /// then a call for every literal and value in order.
    /// </summary>
    private static List<string> SentencesIn(MethodBase method)
    {
        var sentences = new List<string>();
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) return sentences;
        var module = method.Module;
        var open = new Stack<Writing>();
        string? text = null;
        var numbers = new Queue<int>();
        for (var at = 0; at < il.Length;)
        {
            var code = il[at] == 0xFE ? OpCodesByValue[(short)(0xFE00 | il[at + 1])] : OpCodesByValue[il[at]];
            at += code.Size;
            if (code == OpCodes.Ldstr)
            {
                text = module.ResolveString(BitConverter.ToInt32(il, at));
            }
            else if (Integer(code, il, at) is { } number)
            {
                numbers.Enqueue(number);
                if (numbers.Count > 2) numbers.Dequeue();
            }
            else if (code.OperandType == OperandType.InlineMethod
                && Called(method, BitConverter.ToInt32(il, at)) is { } called && called.DeclaringType == typeof(ValidationMessage))
            {
                if (called.IsConstructor)
                {
                    var size = numbers.ToArray();
                    open.Push(new Writing(size[0], size[1]));
                }
                else if (called.Name == nameof(ValidationMessage.AppendLiteral))
                {
                    Assert.NotNull(text);
                    open.Peek().Message.AppendLiteral(text);
                    open.Peek().Literals -= text.Length;
                }
                else if (called.Name == nameof(ValidationMessage.AppendFormatted))
                {
                    open.Peek().Message.AppendFormatted(string.Empty, called.GetParameters().Length == 2 ? text : null);
                    open.Peek().Values--;
                }
                while (open.TryPeek(out var writing) && writing is { Literals: 0, Values: 0 })
                    sentences.Add(open.Pop().Message.Sentence);
            }

            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
                _ => 4,
            };
        }
        Assert.True(open.Count == 0, $"A message of {method.DeclaringType}.{method.Name} couldn't be read.");
        return sentences;
    }

    private static MethodBase? Called(MethodBase caller, int token) =>
        caller.Module.ResolveMethod(token, caller.DeclaringType?.GetGenericArguments(), caller.IsGenericMethod ? caller.GetGenericArguments() : null);

    private static int? Integer(OpCode code, byte[] il, int at) =>
        code == OpCodes.Ldc_I4 ? BitConverter.ToInt32(il, at)
        : code == OpCodes.Ldc_I4_S ? (sbyte)il[at]
        : code.Value >= OpCodes.Ldc_I4_0.Value && code.Value <= OpCodes.Ldc_I4_8.Value ? code.Value - OpCodes.Ldc_I4_0.Value
        : null;

    private sealed class Writing(int literals, int values)
    {
        public int Literals { get; set; } = literals;

        public int Values { get; set; } = values;

        public ValidationMessage Message { get; } = new(literals, values);
    }

    [GeneratedRegex(@"(?<!\{)\{(\d+)[^{}]*\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{[^{}]*\}|[^A-Za-z0-9 -]")]
    private static partial Regex NotWords();

    private static void Update()
    {
        var root = Load();
        var entries = root.Elements("data").Where(d => Sentences.Contains(Value(d))).ToDictionary(Value, d => d, StringComparer.Ordinal);
        root.Elements("data").Remove();
        var names = entries.Values.Select(Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var sentence in Sentences.Except(entries.Keys).Order(StringComparer.Ordinal))
        {
            entries[sentence] = new XElement("data",
                new XAttribute("name", NewName(sentence, names)),
                new XAttribute(XNamespace.Xml + "space", "preserve"),
                new XElement("value", sentence));
        }
        root.Add(entries.Values.OrderBy(Name, StringComparer.Ordinal));
        File.WriteAllText(ResourcePath(), new XDeclaration("1.0", "utf-8", null) + "\n" + root.ToString().ReplaceLineEndings("\n") + "\n");
    }

    // A name from the sentence's first words. It stays when the sentence changes by hand in both places.
    private static string NewName(string sentence, HashSet<string> taken)
    {
        var words = NotWords().Replace(sentence, string.Empty).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var name = string.Concat(words.Take(10).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        if (name.Length == 0) name = "Values";
        var unique = name;
        for (var n = 2; !taken.Add(unique); n++)
            unique = string.Create(CultureInfo.InvariantCulture, $"{name}_{n}");
        return unique;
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
        return Path.Combine(directory.FullName, "src", "EncDotNet.S100.Datasets.Pipelines", "Validation", "FindingMessages.resx");
    }
}
