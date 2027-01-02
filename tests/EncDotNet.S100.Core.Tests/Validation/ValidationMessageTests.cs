using System.Globalization;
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
}
