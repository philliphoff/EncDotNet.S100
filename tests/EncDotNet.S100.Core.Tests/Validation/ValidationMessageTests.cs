using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

public class ValidationMessageTests
{
    [Fact]
    public void The_sentence_and_its_values_are_kept_apart()
    {
        ValidationMessage message = $"{"Wreck 1"} has {2} depths, such as {3.14159:0.##} m.";

        Assert.Equal("{0} has {1} depths, such as {2:0.##} m.", message.Sentence);
        Assert.Equal(["Wreck 1", 2, 3.14159], message.Values);
        Assert.Equal("Wreck 1 has 2 depths, such as 3.14 m.", message.ToString());
    }

    [Fact]
    public void The_text_is_English_whatever_the_culture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            ValidationMessage message = $"It is {2.5} m, or {1234.5:0.0} m.";

            Assert.Equal("It is 2.5 m, or 1234.5 m.", message.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Braces_in_the_sentence_and_in_a_value_are_kept()
    {
        ValidationMessage message = $"{{x}} isn't {"{0}"}.";

        Assert.Equal("{x} isn't {0}.", message.ToString());
    }

    [Fact]
    public void A_value_that_could_change_is_kept_as_text_and_none_as_empty()
    {
        var list = new System.Text.StringBuilder("first");
        ValidationMessage message = $"It is {list} and {(string?)null}.";
        list.Append(" second");

        Assert.Equal(["first", string.Empty], message.Values);
        Assert.Equal("It is first and .", message.ToString());
    }

    [Fact]
    public void A_message_in_another_is_kept_as_a_message()
    {
        ValidationMessage name = $"Edge {5}";
        ValidationMessage message = $"{name} repeats vertex {2}.";

        Assert.Equal("{0} repeats vertex {1}.", message.Sentence);
        Assert.Equal([name, 2], message.Values);
        Assert.Equal("Edge 5 repeats vertex 2.", message.ToString());
        Assert.Throws<InvalidOperationException>(() => name.AppendLiteral("x"));
    }

    [Fact]
    public void Messages_with_the_same_sentence_and_values_are_equal()
    {
        static ValidationMessage Of(int n) => $"Curve {n} intersects itself.";

        Assert.Equal(Of(1), Of(1));
        Assert.Equal(Of(1).GetHashCode(), Of(1).GetHashCode());
        Assert.NotEqual(Of(1), Of(2));
        ValidationMessage other = $"Surface {1} intersects itself.";
        Assert.NotEqual(Of(1), other);
    }

    [Fact]
    public void Nothing_is_added_to_a_finished_message()
    {
        ValidationMessage message = $"Curve {1}.";
        _ = message.Sentence;

        Assert.Throws<InvalidOperationException>(() => message.AppendLiteral("x"));
    }

    [Fact]
    public void A_list_keeps_its_parts()
    {
        ValidationMessage first = $"has {2} positions";
        ValidationMessage second = $"isn't closed";
        var list = ValidationMessage.Join("; ", [first, second]);
        ValidationMessage message = $"The ring {list}.";

        Assert.Equal("; ", list.Separator);
        Assert.Equal([first, second], list.Values);
        Assert.Equal("The ring has 2 positions; isn't closed.", message.ToString());
        Assert.Null(message.Separator);
        Assert.Equal(string.Empty, ValidationMessage.Join("; ", []).ToString());
    }

    [Fact]
    public void Choices_are_joined_with_or()
    {
        static string Any(params int[] choices) => ValidationMessage.AnyOf(choices).ToString();

        Assert.Equal(string.Empty, Any());
        Assert.Equal("1", Any(1));
        Assert.Equal("1 or 2", Any(1, 2));
        Assert.Equal("1, 2 or 3", Any(1, 2, 3));
        ValidationMessage point = $"point";
        Assert.Equal("point or curve", ValidationMessage.AnyOf<ValidationMessage>([point, $"curve"]).ToString());
        Assert.Same(point, Assert.Single(ValidationMessage.AnyOf<ValidationMessage>([point]).Values));
    }

    [Fact]
    public void Text_that_is_the_same_in_every_language_is_kept_as_it_is()
    {
        var literal = ValidationMessage.Literal("{0} 2 × 3");

        Assert.Equal("{0} 2 × 3", literal.ToString());
        Assert.Equal(["{0} 2 × 3"], literal.Values);
    }

    [Fact]
    public void A_text_that_can_be_translated_is_kept_as_one()
    {
        var datum = VerticalDatums.GetText(3);
        Assert.NotNull(datum);

        ValidationMessage message = $"The datum is {datum}.";

        Assert.Same(datum, Assert.Single(message.Values));
        Assert.Equal($"The datum is {datum}.", message.ToString());
    }

    [Fact]
    public void A_finding_is_created_with_its_message_in_English_and_apart()
    {
        ValidationMessage message = $"Curve {1} intersects itself.";

        var finding = ValidationFinding.Create("MY-1", ValidationSeverity.Warning, message) with { RelatedFeatureId = "7" };

        Assert.Equal(("MY-1", ValidationSeverity.Warning, "7"), (finding.RuleId, finding.Severity, finding.RelatedFeatureId));
        Assert.Equal("Curve 1 intersects itself.", finding.Message);
        Assert.Same(message, finding.LocalizableMessage);
        Assert.Throws<ArgumentNullException>(() => ValidationFinding.Create("MY-1", ValidationSeverity.Warning, null!));
    }
}
