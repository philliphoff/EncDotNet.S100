namespace EncDotNet.S100.Datasets.S57.Tests;

public class S101AllowedEnumValuesTests
{
    [Fact]
    public void TryGetLabel_ListedValue_ReturnsTheCatalogueLabel()
    {
        // S-101 FC verticalDatum 3 is "Mean Sea Level" (S-101 DCEG §3.9).
        Assert.True(S101AllowedEnumValues.Default.TryGetLabel("verticalDatum", "3", out var label));
        Assert.Equal("Mean Sea Level", label);
    }

    [Theory]
    [InlineData("verticalDatum", "250")]   // not listed
    [InlineData("valueOfSounding", "3")]   // not an enumeration
    [InlineData("", "3")]
    public void TryGetLabel_UnlistedValueOrAttribute_ReturnsFalse(string attribute, string value)
    {
        Assert.False(S101AllowedEnumValues.Default.TryGetLabel(attribute, value, out var label));
        Assert.Null(label);
    }
}
