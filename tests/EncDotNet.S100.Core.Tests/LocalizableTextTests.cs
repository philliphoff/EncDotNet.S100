using System.Globalization;
using System.Resources;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Core.Tests;

public class LocalizableTextTests
{
    // A library's texts in English and, for two of them, in German.
    private static readonly ResourceManager Texts = new TextsWithGerman();

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    [Fact]
    public void A_text_is_English_until_a_language_is_asked_for()
    {
        var text = new LocalizableText(Texts, "Above", "+1.2", new LocalizableText(Texts, "Datum"));

        Assert.Equal("+1.2 m above an undeclared datum", text.ToString());
        Assert.Equal("+1.2 m über einem nicht angegebenen Bezug", text.GetText(German));
        Assert.Equal(text.ToString(), text.GetText(CultureInfo.GetCultureInfo("fr")));
    }

    [Fact]
    public void A_list_has_the_same_separator_in_every_language()
    {
        var list = LocalizableText.Join("; {", ["045°", new LocalizableText(Texts, "Datum")]);

        Assert.True(list.IsList);
        Assert.Equal("045°; {an undeclared datum", list.ToString());
        Assert.Equal("045°; {einem nicht angegebenen Bezug", list.GetText(German));
        Assert.Equal("3 {mm}", LocalizableText.Literal("3 {mm}").GetText(German));
    }

    [Fact]
    public void Texts_are_equal_when_their_name_and_values_are()
    {
        var text = new LocalizableText(Texts, "Above", "1", new LocalizableText(Texts, "Datum"));

        Assert.Equal(new LocalizableText(Texts, "Above", "1", new LocalizableText(Texts, "Datum")), text);
        Assert.NotEqual(new LocalizableText(Texts, "Above", "2", new LocalizableText(Texts, "Datum")), text);
        Assert.NotEqual(new LocalizableText(Texts, "Datum"), text);
    }

    [Fact]
    public void A_text_the_library_does_not_have_is_an_error()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new LocalizableText(Texts, "Missing").ToString());
        Assert.Contains("'Missing'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_gives_the_English_of_its_texts()
    {
        var row = new PickAttribute
        {
            Code = "waterLevel",
            NameText = new LocalizableText(Texts, "Datum"),
            RawValue = "1.2",
            ValueText = new LocalizableText(Texts, "Above", "+1.2", "MLLW"),
        };

        Assert.Equal("an undeclared datum", row.Name);
        Assert.Equal("+1.2 m above MLLW", row.DisplayValue);
    }

    [Fact]
    public void A_row_whose_raw_value_is_its_text_has_no_display_value()
    {
        var text = new LocalizableText(Texts, "Datum");
        var row = new PickAttribute { Code = "a", RawValue = text.ToString(), ValueText = text };

        Assert.Null(row.DisplayValue);
        Assert.Equal("an undeclared datum", row.DisplayText);
    }

    [Fact]
    public void A_radio_service_s_JSON_has_the_English_only()
    {
        var label = new LocalizableText(Texts, "Datum");

        var json = JsonSerializer.Serialize(new object[]
        {
            new RadioScheduleInfo(label.ToString(), "H24") { LocalizableLabel = label, LocalizableDetail = label },
            new RadioContactLine(label.ToString(), "1") { LocalizableService = label },
            new RadioContactInfo(label.ToString(), null, null, [], null) { LocalizableName = label },
        });

        Assert.Contains("an undeclared datum", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Localizable", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_vertical_datum_has_a_name()
    {
        foreach (var datum in Enum.GetValues<VerticalDatum>())
            Assert.False(string.IsNullOrWhiteSpace(VerticalDatums.GetText((int)datum)?.ToString()), datum.ToString());

        Assert.Equal("Mean Lower Low Water", VerticalDatums.GetText((int)VerticalDatum.MeanLowerLowWater)!.ToString());
        Assert.Null(VerticalDatums.GetText(42));
        Assert.Null(VerticalDatums.GetText(0));
    }

    private sealed class TextsWithGerman : ResourceManager
    {
        public override string BaseName => "Test";

        public override string? GetString(string name, CultureInfo? culture) => (name, culture?.Name) switch
        {
            ("Above", "de") => "{0} m über {1}",
            ("Above", _) => "{0} m above {1}",
            ("Datum", "de") => "einem nicht angegebenen Bezug",
            ("Datum", _) => "an undeclared datum",
            _ => null,
        };
    }
}
