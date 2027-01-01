using System.Globalization;
using System.Resources;

namespace EncDotNet.S100.Core.Tests;

public class ErrorCodeTests
{
    [Theory]
    [InlineData(999)]
    [InlineData(10000)]
    public void A_code_has_four_digits(int number) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorCode(number, new Texts()));

    [Fact]
    public void The_text_is_the_entry_named_by_the_code()
    {
        var code = new ErrorCode(1234, new Texts());

        Assert.Equal("SND1234", code.ToString());
        Assert.Equal("SND1234 in ", code.Message);
        Assert.Equal("SND1234 in fr", code.GetMessage(CultureInfo.GetCultureInfo("fr")));
    }

    [Fact]
    public void A_code_without_text_is_an_error()
    {
        var code = new ErrorCode(9999, new Texts());

        Assert.Contains("SND9999", Assert.Throws<InvalidOperationException>(() => code.Message).Message, StringComparison.Ordinal);
    }

    private sealed class Texts : ResourceManager
    {
        public override string? GetString(string name, CultureInfo? culture) =>
            name == "SND9999" ? null : $"{name} in {culture?.Name}";
    }
}
