using System.Diagnostics;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// The logging of the commands that end (issue #2206): the options on every
/// command, warnings on standard error, and the libraries'
/// <see cref="Trace"/> output at debug.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class CommandLoggingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("command-logging-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Every_commands_settings_have_the_logging_options()
    {
        var settings = typeof(CliApp).Assembly.GetTypes()
            .Where(t => typeof(CommandSettings).IsAssignableFrom(t) && !t.IsAbstract)
            .ToArray();

        Assert.NotEmpty(settings);
        Assert.All(settings, t => Assert.True(typeof(CliSettings).IsAssignableFrom(t), $"{t} must derive from CliSettings."));
    }

    [Fact]
    public void Every_debug_option_also_sets_the_level()
    {
        var settings = typeof(CliApp).Assembly.GetTypes()
            .Where(t => typeof(CliSettings).IsAssignableFrom(t) && t.GetProperty("Debug") is not null);

        Assert.All(settings, t => Assert.True(typeof(IDebugSettings).IsAssignableFrom(t), $"{t} must implement IDebugSettings."));
    }

    [Theory]
    [InlineData(LogDestination.Command, LogLevel.Warning)]
    [InlineData(LogDestination.Server, LogLevel.Information)]
    [InlineData(LogDestination.ProtocolServer, LogLevel.Information)]
    internal void A_command_that_ends_logs_only_warnings_by_default(LogDestination destination, LogLevel expected) =>
        Assert.Equal(expected, LogOptions.Create(destination, [], verbose: false, format: null, _ => null).Levels[string.Empty]);

    [Fact]
    public void A_warning_goes_to_stderr_and_leaves_stdout_to_the_result()
    {
        var (exit, stdout, stderr) = Run(["route", "check", Route(), Junk(), "--format", "json"]);

        Assert.Equal(2, exit);
        Assert.Empty(stdout);
        Assert.StartsWith("warn: S100.Datasets[0] ", stderr, StringComparison.Ordinal);
        // Written at once, so in order with what's written directly.
        Assert.EndsWith("No datasets could be resolved from the inputs.", stderr.TrimEnd(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("S100.Datasets=none")]
    public void A_level_hides_a_warning_but_not_the_error(string level)
    {
        var (exit, _, stderr) = Run(["route", "check", Route(), Junk(), "--log-level", level]);

        Assert.Equal(2, exit);
        Assert.Equal("No datasets could be resolved from the inputs.", stderr.TrimEnd());
    }

    [Fact]
    public void A_warning_can_be_json()
    {
        var (_, _, stderr) = Run(["route", "check", Route(), Junk(), "--log-format", "json"]);

        using var entry = JsonDocument.Parse(stderr.Split('\n')[0]);
        Assert.Equal("Warning", entry.RootElement.GetProperty("LogLevel").GetString());
        Assert.Equal(LogCategories.Datasets, entry.RootElement.GetProperty("Category").GetString());
    }

    [Theory]
    [InlineData("--log-level", "loud", "--log-level:")]
    [InlineData("--log-format", "xml", "--log-format must be")]
    public void A_bad_value_ends_the_run_naming_the_option(string option, string value, string message)
    {
        var (exit, stdout, _) = Run(["list-specs", option, value]);

        Assert.NotEqual(0, exit);
        Assert.Contains(message, stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("S-101", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Traces_log_at_debug_and_traced_errors_keep_their_level()
    {
        static void WriteTraces()
        {
            Trace.WriteLine("a rule fell back");
            Trace.TraceInformation("the host skipped {0}", "one");
            Trace.TraceError("a job threw {braces}");
        }

        var quiet = Log([], WriteTraces);
        Assert.Equal(["fail: S100.Diagnostics[0] a job threw {braces}"], quiet);

        var verbose = Log(["debug"], WriteTraces);
        Assert.Equal(
            ["dbug: S100.Diagnostics[0] a rule fell back", "dbug: S100.Diagnostics[0] the host skipped one", "fail: S100.Diagnostics[0] a job threw {braces}"],
            verbose);
    }

    [Theory]
    [InlineData("--debug")]
    [InlineData("--verbose")]
    public void Debug_and_verbose_show_the_portrayal_diagnostics(string option)
    {
        var dataset = Path.Combine(AppContext.BaseDirectory, "TestData", "S101", "101AA00DS0016.000");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");
        string[] render = ["render", dataset, Path.Combine(_root, "chart.png"), "--width", "64", "--height", "64"];

        Assert.DoesNotContain(LogCategories.Diagnostics, Run(render).Stderr, StringComparison.Ordinal);
        Assert.Contains("dbug: " + LogCategories.Diagnostics, Run([.. render, option]).Stderr, StringComparison.Ordinal);
    }

    private string Junk()
    {
        var path = Path.Combine(_root, "junk.bin");
        File.WriteAllText(path, "not a dataset");
        return path;
    }

    private string Route()
    {
        var path = Path.Combine(_root, "route.rtz");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <route version="1.0" xmlns="http://www.cirm.org/RTZ/1/0">
              <routeInfo routeName="Test"/>
              <waypoints>
                <waypoint id="1"><position lat="50.0" lon="-1.0"/></waypoint>
                <waypoint id="2"><position lat="50.1" lon="-1.0"/></waypoint>
              </waypoints>
            </route>
            """);
        return path;
    }

    /// <summary>The lines standard error gets while <paramref name="action"/> runs under a command's loggers.</summary>
    private static string[] Log(string[] levels, Action action)
    {
        var original = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        try
        {
            using var loggers = CliLoggerFactory.Create(
                LogOptions.Create(LogDestination.Command, levels, verbose: false, format: null, _ => null), LogDestination.Command);
            CliLog.Use(loggers);
            action();
        }
        finally
        {
            Console.SetError(original);
        }

        return stderr.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private static (int Exit, string Stdout, string Stderr) Run(string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(stdout),
        });
        console.Profile.Width = 1000;
        var (originalConsole, originalOut, originalError) = (AnsiConsole.Console, Console.Out, Console.Error);
        AnsiConsole.Console = console;
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exit = CliApp.Build(console: console).Run(args, TestContext.Current.CancellationToken);
            return (exit, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            AnsiConsole.Console = originalConsole;
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
