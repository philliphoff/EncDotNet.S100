using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Updates;
using Spectre.Console;
using Spectre.Console.Cli.Help;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// An option a command doesn't have is an error with a suggestion, not
/// ignored, and the symbol and text scales are positive (issue #2271).
/// </summary>
public sealed class UnknownOptionsTests
{
    [Theory]
    [InlineData("tiles serve charts --textfont-scale 2", "Unknown option '--textfont-scale' for 'tiles serve'. Did you mean '--text-scale'?")]
    [InlineData("tiles serve charts --textfont-scale=2", "Unknown option '--textfont-scale' for 'tiles serve'. Did you mean '--text-scale'?")]
    [InlineData("render a.h5 b.png --widht 100", "Unknown option '--widht' for 'render'. Did you mean '--width'?")]
    [InlineData("render a.h5 b.png --Text-Scale 2", "Unknown option '--Text-Scale' for 'render'. Did you mean '--text-scale'?")]
    [InlineData("info a.h5 --nothing-like-it", "Unknown option '--nothing-like-it' for 'info'.")]
    [InlineData("info a.h5 -Q", "Unknown option '-Q' for 'info'.")]
    [InlineData("tiles --foobarbaz", "Unknown option '--foobarbaz' for 'tiles'.")]
    public void An_unknown_option_is_found(string commandLine, string expected)
    {
        Assert.Equal([expected], UnknownOptions.Find(Model(), commandLine.Split(' ')));
    }

    [Theory]
    [InlineData("tiles serve charts --symbol-scale 2 --text-scale=2")]
    [InlineData("render a.h5 -o b.png -w 100 -h 50")]
    [InlineData("render a.h5 b.png --center -70.3,42.1 --scale 50000")]
    [InlineData("render a.h5 b.png --bbox -70.3,42.1,-70.1,42.3")]
    [InlineData("tiles serve --help")]
    [InlineData("info -h")]
    [InlineData("--help")]
    [InlineData("info a.h5 -- --not-an-option")]
    [InlineData("tilez serve --foo")]
    public void A_command_line_without_unknown_options_passes(string commandLine)
    {
        Assert.Empty(UnknownOptions.Find(Model(), commandLine.Split(' ')));
    }

    [Fact]
    public void Every_documented_example_passes()
    {
        var model = Model();
        var examples = model.Commands.SelectMany(Examples).ToList();

        Assert.NotEmpty(examples);
        Assert.All(examples, e => Assert.Empty(UnknownOptions.Find(model, e)));

        static IEnumerable<string[]> Examples(ICommandInfo command) =>
            command.Examples.Concat(command.Commands.SelectMany(Examples));
    }

    [Fact]
    public async Task The_command_does_not_run_with_an_unknown_option()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = await RunAsync(["list-specs", "--formt", "json"], output, error);

        Assert.NotEqual(0, exitCode);
        Assert.Empty(output.ToString());
        Assert.Contains("Error: Unknown option '--formt' for 'list-specs'.", error.ToString());
    }

    [Fact]
    public async Task The_command_runs_with_known_options()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        Assert.Equal(0, await RunAsync(["info", "--help"], output, error));
        Assert.Contains("info", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData(0, 1, "--symbol-scale")]
    [InlineData(-1, 1, "--symbol-scale")]
    [InlineData(double.NaN, 1, "--symbol-scale")]
    [InlineData(1, 0, "--text-scale")]
    [InlineData(1, -1, "--text-scale")]
    [InlineData(1, double.PositiveInfinity, "--text-scale")]
    public void A_scale_that_is_not_positive_is_an_error(double symbolScale, double textScale, string option)
    {
        var input = Path.GetTempPath();
        var results = new[]
        {
            new TilesServeCommand.Settings { Input = input, SymbolScale = symbolScale, TextScale = textScale }.Validate(),
            new RenderCommand.Settings
            {
                Input = "a.h5",
                OutputArgument = "b.png",
                Quality = 90,
                Width = 100,
                Height = 100,
                SymbolScale = symbolScale,
                TextScale = textScale,
            }.Validate(),
        };

        Assert.All(results, r =>
        {
            Assert.False(r.Successful);
            Assert.StartsWith(option + " must be", r.Message);
        });
    }

    private static ICommandModel Model()
    {
        var capture = new SkillModelCaptureHelpProvider();
        CliApp.Build("test", helpProvider: capture).Run(["--help"], TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ICommandModel>(capture.Model);
    }

    private static Task<int> RunAsync(string[] args, TextWriter output, TextWriter error) =>
        CliRunner.RunAsync(
            args,
            new CliVersionInfo("1.0.0", "1.0.0"),
            DisabledCliUpdateChecker.Instance,
            error,
            AnsiConsole.Create(new AnsiConsoleSettings { Ansi = AnsiSupport.No, Out = new AnsiConsoleOutput(output) }));
}
