using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for the <c>--chart-theme</c> CLI option validation and resolution.
/// </summary>
public sealed class ChartThemeOptionTests
{
    [Theory]
    [InlineData(null, ChartTheme.Ecdis)]
    [InlineData("ecdis", ChartTheme.Ecdis)]
    [InlineData("paper", ChartTheme.PaperChart)]
    [InlineData("paper-chart", ChartTheme.PaperChart)]
    [InlineData("PaperChart", ChartTheme.PaperChart)]
    public void ValidateAndResolve_ValidValues_Succeed(string? input, ChartTheme expected)
    {
        Assert.True(ChartThemeOption.Validate(input).Successful);
        Assert.Equal(expected, ChartThemeOption.Resolve(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("classic")]
    [InlineData("int2")]
    public void Validate_InvalidValues_Fails(string input)
    {
        var result = ChartThemeOption.Validate(input);
        Assert.False(result.Successful);
        Assert.Contains("--chart-theme", result.Message, StringComparison.Ordinal);
    }
}
