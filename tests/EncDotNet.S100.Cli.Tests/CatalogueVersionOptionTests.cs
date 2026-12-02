using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Core;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// The <c>--catalogue-version</c> option of <c>render</c>, <c>tiles</c>,
/// <c>info</c> and <c>validate</c>: which bundled S-101 catalogue edition draws
/// a chart (design note <c>catalogue-versions-ux.md</c> §6).
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class CatalogueVersionOptionTests
{
    private static readonly SpecVersion V100 = new(1, 0, 0);
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    private static string Cell => Path.Combine(AppContext.BaseDirectory, "TestData", "S101", "101AA00DS0022.000");

    [Theory]
    [InlineData("latest", "latest")]
    [InlineData("Match", "match")]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData(null, "latest")]
    public void Resolve_reads_the_shared_values(string? value, string expected)
    {
        Assert.True(CatalogueVersionOption.Validate(value).Successful);
        Assert.Equal(expected, CatalogueVersionOption.Resolve(value).ToString());
    }

    [Fact]
    public void An_unknown_value_lists_the_bundled_versions_newest_first()
    {
        var result = CatalogueVersionOption.Validate("newest");

        Assert.False(result.Successful);
        Assert.Contains("Use latest, match or a bundled version: 2.1.0, 2.0.0.", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_version_that_is_not_bundled_is_refused()
    {
        var result = CatalogueVersionOption.Validate("1.2.0");

        Assert.False(result.Successful);
        Assert.StartsWith("Catalogue version 1.2.0 isn't bundled.", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Commands_default_to_latest()
    {
        Assert.Equal("latest", new RenderCommand.Settings().CatalogueVersion);
        Assert.Equal("latest", new TilesServeCommand.Settings().CatalogueVersion);
        Assert.Equal("latest", new DatasetCommandSettings().CatalogueVersion);
    }

    [Fact]
    public void Render_rejects_a_version_that_is_not_bundled()
    {
        var settings = new RenderCommand.Settings { Input = "chart.000", OutputArgument = "chart.png", CatalogueVersion = "9.9.9" };

        Assert.False(settings.Validate().Successful);
    }

    [Theory]
    [InlineData(CatalogueEditionReason.Latest, "2.1.0", "2.0.0", "S-101 2.1.0 (converted from 2.0.0)")]
    [InlineData(CatalogueEditionReason.Pinned, "2.0.0", "2.1.0", "S-101 2.0.0 (made for 2.1.0)")]
    [InlineData(CatalogueEditionReason.MatchedChart, "2.0.0", "2.0.1", "S-101 2.0.0")]
    [InlineData(CatalogueEditionReason.NoDeclaredEdition, "2.1.0", "", "S-101 2.1.0")]
    public void Describe_uses_the_viewer_wording(CatalogueEditionReason reason, string edition, string declared, string expected)
    {
        var choice = new CatalogueEditionChoice(
            SpecVersion.Parse(edition), declared.Length == 0 ? null : SpecVersion.Parse(declared), reason);

        Assert.Equal(expected, CatalogueVersionOption.Describe("S-101", choice, CatalogueEditionPolicy.Latest));
    }

    [Fact]
    public void Describe_names_a_pinned_version_that_is_not_bundled()
    {
        var choice = new CatalogueEditionChoice(V210, V210, CatalogueEditionReason.PinUnavailable);

        Assert.Equal(
            "S-101 2.1.0 (1.0.0 isn't bundled)",
            CatalogueVersionOption.Describe("S-101", choice, CatalogueEditionPolicy.Pin(V100)));
    }

    [Fact]
    public void Describe_is_silent_for_a_product_without_editions()
    {
        var choice = new CatalogueEditionChoice(null, V200, CatalogueEditionReason.NotVersioned);

        Assert.Null(CatalogueVersionOption.Describe("S-401", choice, CatalogueEditionPolicy.Latest));
    }

    [Theory]
    [InlineData(null, "S-101 2.1.0 (converted from 1.0.0)")]
    [InlineData("2.0.0", "S-101 2.0.0 (converted from 1.0.0)")]
    public void Info_says_which_edition_draws_the_chart(string? version, string drawnWith)
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        string[] args = version is null ? ["info", Cell] : ["info", Cell, "--catalogue-version", version];

        var (exit, stdout) = Run(args);

        Assert.Equal(0, exit);
        Assert.Contains($"Drawn with", stdout, StringComparison.Ordinal);
        Assert.Contains(drawnWith, stdout, StringComparison.Ordinal);
        Assert.Contains($"S-101 {(version ?? "2.1.0")}", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Info_refuses_an_unknown_value_before_reading_the_chart()
    {
        var (exit, stdout) = Run(["info", Cell, "--catalogue-version", "2.x"]);

        Assert.NotEqual(0, exit);
        Assert.Contains("2.1.0, 2.0.0", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_reports_the_pinned_edition()
    {
        Assert.SkipUnless(File.Exists(Cell), $"Fixture not found: {Cell}");
        var output = Path.Combine(Directory.CreateTempSubdirectory("catalogue-version-").FullName, "chart.png");
        try
        {
            var (exit, stdout) = Run(["render", Cell, "-o", output, "--catalogue-version", "2.0.0"]);

            Assert.Equal(0, exit);
            Assert.Contains("Drawn with S-101 2.0.0 (converted from 1.0.0).", stdout, StringComparison.Ordinal);
            Assert.True(File.Exists(output));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(output) ?? output, recursive: true);
        }
    }

    private static (int Exit, string Stdout) Run(string[] args)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 1000;

        var original = AnsiConsole.Console;
        AnsiConsole.Console = console;
        try
        {
            int exit = CliApp.Build(console: console).Run(args);
            return (exit, writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = original;
        }
    }
}
