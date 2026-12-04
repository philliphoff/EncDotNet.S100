using System.Text.Json;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.S101;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for the update outcome <c>s100 s101 convert</c> reports (issue #1936):
/// the <c>--report</c> JSON's <c>updates</c> object comes from what
/// <c>S101UpdateApplicator</c> did with each sibling update file, and
/// <c>--strict-updates</c> exits with code 10 when one isn't applied. The base
/// cell is a synthetic <see cref="SyntheticS101Cell"/>; the update files have
/// no records and only their DSID application profile, name and edition set
/// (S-100 Part 10a).
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S101ConvertUpdatesTests : IDisposable
{
    private const string CellName = "XX5TEST";

    private readonly string _dir = Directory.CreateTempSubdirectory("s101-convert-updates-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Valid_chain_reports_every_update_applied()
    {
        var source = BaseCell();
        WriteUpdate(1);
        WriteUpdate(2);

        var (exit, stdout, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Contains("Applied 2 update(s) through update 2", Flatten(stdout));
        Assert.Equal("siblings", updates.GetProperty("discovery").GetString());
        Assert.Equal((1, 0), Numbers(updates.GetProperty("base")));
        Assert.Equal((1, 2), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(2, updates.GetProperty("discovered").GetInt32());
        Assert.Equal(2, updates.GetProperty("applied").GetInt32());
        Assert.True(updates.GetProperty("complete").GetBoolean());
        Assert.Equal(
            [($"{CellName}.001", "applied", true), ($"{CellName}.002", "applied", true)],
            Files(updates));
    }

    [Fact]
    public void Update_for_another_edition_is_reported_as_refused()
    {
        var source = BaseCell();
        WriteUpdate(1, edition: "2.1");

        var (exit, stdout, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Contains("Rejected update 1", Flatten(stdout));
        Assert.DoesNotContain("Applied 1 update", Flatten(stdout));
        Assert.Equal((1, 0), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(0, updates.GetProperty("applied").GetInt32());
        Assert.False(updates.GetProperty("complete").GetBoolean());
        Assert.Equal([($"{CellName}.001", "otherEdition", false)], Files(updates));
        var file = updates.GetProperty("files")[0];
        Assert.Equal(2, file.GetProperty("edition").GetInt32());
        Assert.Contains("Rejected update 1", file.GetProperty("reason").GetString(), StringComparison.Ordinal);
        var message = Assert.Single(updates.GetProperty("messages").EnumerateArray());
        Assert.Equal("error", message.GetProperty("severity").GetString());
        Assert.Equal(1, message.GetProperty("update").GetInt32());
    }

    [Fact]
    public void Gap_stops_the_chain_and_later_updates_are_not_reached()
    {
        var source = BaseCell();
        WriteUpdate(1);
        WriteUpdate(3);
        WriteUpdate(4);

        var (exit, _, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Equal((1, 1), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(1, updates.GetProperty("applied").GetInt32());
        Assert.False(updates.GetProperty("complete").GetBoolean());
        Assert.Equal(
            [($"{CellName}.001", "applied", true), ($"{CellName}.003", "gap", false), ($"{CellName}.004", "notReached", false)],
            Files(updates));
    }

    [Fact]
    public void Unreadable_update_file_is_reported()
    {
        var source = BaseCell();
        WriteUpdate(1);
        File.WriteAllBytes(Path.Combine(_dir, $"{CellName}.002"), [1, 2, 3]);

        var (exit, _, updates) = Convert(source);

        Assert.Equal(0, exit);
        Assert.Equal((1, 1), Numbers(updates.GetProperty("appliedThrough")));
        Assert.Equal(
            [($"{CellName}.001", "applied", true), ($"{CellName}.002", "unreadable", false)],
            Files(updates));
        Assert.Equal(2, updates.GetProperty("files")[1].GetProperty("update").GetInt32());
    }

    [Fact]
    public void Strict_updates_exits_with_code_10_when_an_update_is_not_applied()
    {
        var source = BaseCell();
        WriteUpdate(1, edition: "2.1");
        var output = Path.Combine(_dir, "converted.000");
        var report = Path.Combine(_dir, "report.json");

        var (exit, stdout) = Run(["s101", "convert", "--strict-updates", "-o", output, "--report", report, source]);

        Assert.Equal(S101ConvertCommand.StrictUpdatesExitCode, exit);
        Assert.Equal(10, exit);
        Assert.Contains("--strict-updates", Flatten(stdout));
        Assert.True(File.Exists(output), "The output is still written.");
        Assert.True(File.Exists(report), "The report is still written.");
    }

    [Fact]
    public void Strict_updates_exits_with_code_0_for_a_valid_chain()
    {
        var source = BaseCell();
        WriteUpdate(1);
        var output = Path.Combine(_dir, "converted.000");

        var (exit, _) = Run(["s101", "convert", "--strict-updates", "-o", output, source]);

        Assert.Equal(0, exit);
    }

    [Fact]
    public void No_updates_reports_discovery_off()
    {
        var source = BaseCell();
        WriteUpdate(1, edition: "2.1");

        var (exit, _, updates) = Convert(source, "--no-updates", "--strict-updates");

        Assert.Equal(0, exit);
        Assert.Equal("off", updates.GetProperty("discovery").GetString());
        Assert.Equal(0, updates.GetProperty("discovered").GetInt32());
        Assert.Equal((1, 0), Numbers(updates.GetProperty("appliedThrough")));
        Assert.True(updates.GetProperty("complete").GetBoolean());
        Assert.Empty(Files(updates));
    }

    private string BaseCell()
    {
        var box = new SyntheticS101Cell.Box(-1, 50, 0, 51);
        var path = SyntheticS101Cell.Write(_dir, $"{CellName}.000", box, 22000, land: null);
        var identification = S101Dataset.Open(path).Document.Identification;
        Assert.Equal(1, identification.EditionNumber);
        Assert.Equal(0, identification.UpdateNumber);
        return path;
    }

    /// <summary>Writes an update dataset with no records next to the base cell.</summary>
    private void WriteUpdate(int update, string? edition = null)
    {
        var baseDocument = S101Dataset.Open(Path.Combine(_dir, $"{CellName}.000")).Document;
        var name = $"{CellName}.{update:000}";
        S101DocumentWriter.WriteToFile(Path.Combine(_dir, name), new S101Document
        {
            Identification = baseDocument.Identification with
            {
                DatasetName = name,
                ApplicationProfile = "2",
                DatasetEdition = edition ?? $"1.{update}",
            },
            StructureInfo = baseDocument.StructureInfo,
            FeatureTypeCatalogue = baseDocument.FeatureTypeCatalogue,
            AttributeTypeCatalogue = baseDocument.AttributeTypeCatalogue,
            InformationTypeCatalogue = baseDocument.InformationTypeCatalogue,
            InformationAssociationCatalogue = baseDocument.InformationAssociationCatalogue,
            FeatureAssociationCatalogue = baseDocument.FeatureAssociationCatalogue,
            RoleCatalogue = baseDocument.RoleCatalogue,
            Points = new Dictionary<uint, S101PointRecord>(),
            CurveSegments = new Dictionary<uint, S101CurveSegmentRecord>(),
            CompositeCurves = new Dictionary<uint, S101CompositeCurveRecord>(),
            Surfaces = new Dictionary<uint, S101SurfaceRecord>(),
            Features = [],
            InformationTypes = new Dictionary<uint, S101InformationRecord>(),
        });
    }

    private (int Exit, string Stdout, JsonElement Updates) Convert(string source, params string[] options)
    {
        var output = Path.Combine(_dir, "converted.000");
        var report = Path.Combine(_dir, "report.json");

        var (exit, stdout) = Run(["s101", "convert", .. options, "-o", output, "--report", report, source]);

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
