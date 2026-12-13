using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.TestSupport;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Issue #1910: <c>s100 validate --output &lt;PATH&gt;</c> writes the report to
/// a file in the selected format, leaving standard output empty.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ValidateOutputFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("s100-validate-output-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", fileName);

    [Fact]
    public void Json_report_is_written_to_the_file_and_not_to_stdout()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");
        var output = Path.Combine(_dir, "nested", "reports", "report.json");

        var run = Run(["validate", dataset, "--format", "json", "--output", output]);

        Assert.Equal(0, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        Assert.Contains($"Wrote validation report to {output}", run.Stderr);
        using var doc = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal("S-127", doc.RootElement.GetProperty("specification").GetString());
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
    }

    [Fact]
    public void Text_report_is_written_to_the_file_without_ansi()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");
        var output = Path.Combine(_dir, "report.txt");

        var run = Run(["validate", dataset, "-o", output]);

        Assert.Equal(0, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        var text = File.ReadAllText(output);
        Assert.Contains("Valid — S-127", text);
        Assert.Contains("rule(s) evaluated, no findings)", text);
        Assert.DoesNotContain('\u001b', text);
        Assert.DoesNotContain("[grey]", text);
    }

    [Fact]
    public void Findings_keep_their_exit_code_and_land_in_the_file()
    {
        var dataset = SyntheticS57Cell.WriteWithSourceErrors(_dir, "US5MA1BO.000");
        var output = Path.Combine(_dir, "findings.json");

        var run = Run(["validate", dataset, "--format", "json", "--output", output]);

        Assert.Equal(6, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        using var doc = JsonDocument.Parse(File.ReadAllText(output));
        Assert.False(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("findings").GetArrayLength() > 0);
    }

    [Fact]
    public void Error_payload_is_written_to_the_file()
    {
        var dataset = Path.Combine(_dir, "not-a-dataset.txt");
        File.WriteAllText(dataset, "not an S-100 dataset");
        var output = Path.Combine(_dir, "error.json");

        var run = Run(["validate", dataset, "--format", "json", "--output", output]);

        Assert.Equal(2, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        using var doc = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal("spec-not-detected", doc.RootElement.GetProperty("error").GetString());
        Assert.Contains("not-a-dataset.txt", doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public void Text_error_is_written_to_the_file()
    {
        var dataset = Path.Combine(_dir, "not-a-dataset.txt");
        File.WriteAllText(dataset, "not an S-100 dataset");
        var output = Path.Combine(_dir, "error.txt");

        var run = Run(["validate", dataset, "--output", output]);

        Assert.Equal(2, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        Assert.Contains("Could not detect an S-100 product specification", File.ReadAllText(output));
    }

    [Fact]
    public void Existing_file_is_overwritten()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");
        var output = Path.Combine(_dir, "report.json");
        File.WriteAllText(output, new string('x', 100_000));

        var run = Run(["validate", dataset, "--format", "json", "--output", output]);

        Assert.Equal(0, run.Exit);
        using var doc = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal("S-127", doc.RootElement.GetProperty("specification").GetString());
    }

    [Fact]
    public void Output_naming_a_folder_is_rejected()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var run = Run(["validate", dataset, "--format", "json", "--output", _dir]);

        Assert.NotEqual(0, run.Exit);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Without_output_the_report_goes_to_stdout()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var json = Run(["validate", dataset, "--format", "json"]);
        var text = Run(["validate", dataset]);

        Assert.Equal(0, json.Exit);
        using var doc = JsonDocument.Parse(json.Stdout);
        Assert.Equal("S-127", doc.RootElement.GetProperty("specification").GetString());
        Assert.DoesNotContain("Wrote validation report", json.Stderr);
        Assert.Contains("Valid — S-127", text.Stdout);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    /// <summary>
    /// Runs the CLI with <see cref="Console.Out"/>, <see cref="Console.Error"/>
    /// and the static <see cref="AnsiConsole"/> captured in memory; the text
    /// report and the JSON report both count as standard output.
    /// </summary>
    private static (int Exit, string Stdout, string Stderr) Run(string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(stdout),
        });
        console.Profile.Width = 1000;

        var (originalOut, originalError, originalConsole) = (Console.Out, Console.Error, AnsiConsole.Console);
        Console.SetOut(stdout);
        Console.SetError(stderr);
        AnsiConsole.Console = console;
        try
        {
            int exit = CliApp.Build(console: console).Run(args, TestContext.Current.CancellationToken);
            return (exit, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            AnsiConsole.Console = originalConsole;
        }
    }
}
