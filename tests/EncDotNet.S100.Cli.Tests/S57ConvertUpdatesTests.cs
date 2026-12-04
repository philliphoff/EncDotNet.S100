using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.TestSupport;
using EncDotNet.S57;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for the update outcome <c>s100 s57 convert</c> reports (issue #1934):
/// the <c>--report</c> JSON's <c>updates</c> object comes from what
/// <c>S57UpdateApplicator</c> did with each sibling update file, and
/// <c>--strict-updates</c> exits with code 10 when one isn't applied. The base
/// cell is the committed NOAA fixture; the update files are synthetic, with an
/// empty record set and only their DSID edition and update numbers set
/// (S-57 Part 3 §7.3.1.1).
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S57ConvertUpdatesTests : IDisposable
{
    private const byte MaritimeEnc = 1;

    private readonly string _dir = Directory.CreateTempSubdirectory("s57-convert-updates-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Valid_chain_reports_every_update_applied()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition, 1);
        WriteUpdate(edition, 2);

        var (exit, stdout, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Contains("Applied 2 update(s) through update 2", Flatten(stdout));
        Assert.Equal("siblings", updates.GetProperty("discovery").GetString());
        Assert.Equal((edition, 0), Numbers(updates.GetProperty("base")));
        Assert.Equal((edition, 2), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(2, updates.GetProperty("discovered").GetInt32());
        Assert.Equal(2, updates.GetProperty("applied").GetInt32());
        Assert.True(updates.GetProperty("complete").GetBoolean());
        Assert.False(updates.GetProperty("cancelled").GetBoolean());
        Assert.Equal(
            [("US5TEST.001", "applied", true), ("US5TEST.002", "applied", true)],
            Files(updates));
    }

    [Fact]
    public void Update_for_another_edition_is_reported_as_refused()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition + 1, 1);

        var (exit, stdout, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Contains("Refused update 1", Flatten(stdout));
        Assert.Equal((edition, 0), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(0, updates.GetProperty("applied").GetInt32());
        Assert.False(updates.GetProperty("complete").GetBoolean());
        Assert.Equal([("US5TEST.001", "otherEdition", false)], Files(updates));
        var file = updates.GetProperty("files")[0];
        Assert.Equal(edition + 1, file.GetProperty("edition").GetInt32());
        Assert.Contains("Refused update 1", file.GetProperty("reason").GetString(), StringComparison.Ordinal);
        var message = Assert.Single(updates.GetProperty("messages").EnumerateArray());
        Assert.Equal("error", message.GetProperty("severity").GetString());
        Assert.Equal(1, message.GetProperty("update").GetInt32());
    }

    [Fact]
    public void Gap_stops_the_chain_at_the_missing_update()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition, 1);
        WriteUpdate(edition, 3);

        var (exit, _, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Equal((edition, 1), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(1, updates.GetProperty("applied").GetInt32());
        Assert.False(updates.GetProperty("complete").GetBoolean());
        Assert.Equal(
            [("US5TEST.001", "applied", true), ("US5TEST.003", "gap", false)],
            Files(updates));
        Assert.Contains(
            updates.GetProperty("messages").EnumerateArray(),
            m => m.GetProperty("severity").GetString() == "warning" && m.GetProperty("update").GetInt32() == 3);
    }

    [Fact]
    public void Cancellation_is_reported_and_later_updates_are_not_reached()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(0, 1);
        WriteUpdate(edition, 2);

        var (exit, _, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.True(updates.GetProperty("cancelled").GetBoolean());
        Assert.Equal(1, updates.GetProperty("cancelledByUpdate").GetInt32());
        Assert.False(updates.GetProperty("complete").GetBoolean());
        Assert.Equal(
            [("US5TEST.001", "cancelsCell", false), ("US5TEST.002", "notReached", false)],
            Files(updates));
    }

    [Fact]
    public void Strict_updates_exits_with_code_10_when_an_update_is_not_applied()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition + 1, 1);
        var output = Path.Combine(_dir, "converted.000");
        var report = Path.Combine(_dir, "report.json");

        var (exit, stdout) = Run(["s57", "convert", "--strict-updates", "-o", output, "--report", report, source]);

        Assert.Equal(S57ConvertCommand.StrictUpdatesExitCode, exit);
        Assert.Equal(10, exit);
        Assert.Contains("--strict-updates", Flatten(stdout));
        Assert.True(File.Exists(output), "The output is still written.");
        Assert.True(File.Exists(report), "The report is still written.");
    }

    [Fact]
    public void Strict_updates_exits_with_code_0_for_a_valid_chain()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition, 1);
        var output = Path.Combine(_dir, "converted.000");

        var (exit, _) = Run(["s57", "convert", "--strict-updates", "-o", output, source]);

        Assert.Equal(0, exit);
    }

    [Fact]
    public void No_updates_reports_discovery_off()
    {
        var (source, edition) = BaseCell();
        WriteUpdate(edition, 1);

        var (exit, _, updates) = Convert(source, "--no-updates", "--strict-updates");

        Assert.Equal(0, exit);
        Assert.Equal("off", updates.GetProperty("discovery").GetString());
        Assert.Equal(0, updates.GetProperty("discovered").GetInt32());
        Assert.Equal((edition, 0), Numbers(updates.GetProperty("appliedThrough")));
        Assert.True(updates.GetProperty("complete").GetBoolean());
        Assert.Empty(Files(updates));
    }

    private (string Path, int Edition) BaseCell()
    {
        var path = SyntheticS57Cell.Write(_dir, "US5TEST.000", MaritimeEnc);
        var dsid = S57DocumentReader.ReadFromFile(path).DataSetIdentification;
        Assert.NotNull(dsid);
        Assert.Equal("0", dsid.UpdateNumber?.Trim());
        return (path, int.Parse(dsid.EditionNumber ?? "", CultureInfo.InvariantCulture));
    }

    /// <summary>Writes an update file with no records next to the base cell.</summary>
    private void WriteUpdate(int edition, int update)
    {
        var baseDocument = S57DocumentReader.ReadFromFile(Path.Combine(_dir, "US5TEST.000"));
        var dsid = baseDocument.DataSetIdentification;
        Assert.NotNull(dsid);
        var name = $"US5TEST.{update:000}";
        S57DocumentWriter.WriteToFile(Path.Combine(_dir, name), baseDocument with
        {
            DataSetIdentification = dsid with
            {
                DataSetName = name,
                EditionNumber = edition.ToString(CultureInfo.InvariantCulture),
                UpdateNumber = update.ToString(CultureInfo.InvariantCulture),
            },
            FeatureRecords = [],
            VectorRecords = [],
        });
    }

    private (int Exit, string Stdout, JsonElement Updates) Convert(string source, params string[] options)
    {
        var output = Path.Combine(_dir, "converted.000");
        var report = Path.Combine(_dir, "report.json");

        var (exit, stdout) = Run(["s57", "convert", .. options, "-o", output, "--report", report, source]);

        using var json = JsonDocument.Parse(File.ReadAllText(report));
        Assert.False(json.RootElement.TryGetProperty("updatesApplied", out _));
        return (exit, stdout, json.RootElement.GetProperty("updates").Clone());
    }

    private static (int Edition, int Update) Numbers(JsonElement element)
        => (element.GetProperty("edition").GetInt32(), element.GetProperty("update").GetInt32());

    private static List<(string File, string Outcome, bool Applied)> Files(JsonElement updates)
        => [.. updates.GetProperty("files").EnumerateArray().Select(f => (
            f.GetProperty("file").GetString() ?? "",
            f.GetProperty("outcome").GetString() ?? "",
            f.GetProperty("applied").GetBoolean()))];

    /// <summary>
    /// Runs the CLI with the static <see cref="AnsiConsole"/> (which the command
    /// writes through) redirected to a wide, colourless in-memory console.
    /// </summary>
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
            var exit = CliApp.Build(console: console).Run(args);
            return (exit, writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = original;
        }
    }

    private static string Flatten(string text) => text.ReplaceLineEndings(" ");
}
