using System.Globalization;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines.Tests;

/// <summary>The built-in live sources' words as texts a host can translate (#2253).</summary>
public class SourceTextTests
{
    [Fact]
    public void Every_name_description_and_option_of_a_built_in_source_has_a_text()
    {
        SourceRegistration[] sources = [S100Sources.AisStream, S100Sources.OpenWaters, S100Sources.NdbcObservations, S100Sources.NmeaWeather];
        var texts = sources.SelectMany(s => new[] { s.DisplayName, s.Description }
                .Concat(s.OptionsType is null ? [] : SourceOptionsForm.Fields(s).SelectMany(f => new[] { f.Label, f.Description })))
            .OfType<string>()
            .ToArray();

        Assert.NotEmpty(texts);
        Assert.DoesNotContain(texts, t => SourceText.Of(t).IsList);
        Assert.All(texts, t => Assert.Equal(t, SourceText.Of(t).GetText(CultureInfo.GetCultureInfo("en"))));
        Assert.All(SourceRegistry.Default.Registrations, r => Assert.False(SourceText.Of(r.DisplayName).IsList, r.Id));
    }

    [Fact]
    public void Another_text_is_given_back_as_it_is() =>
        Assert.Equal(LocalizableText.Literal("My receiver {0}"), SourceText.Of("My receiver {0}"));
}
