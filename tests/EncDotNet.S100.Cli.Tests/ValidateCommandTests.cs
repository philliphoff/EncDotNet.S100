using System.Text.Json;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Validation;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// End-to-end smoke tests that run the <c>s100 validate</c> command in-process
/// against a committed synthetic dataset fixture.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ValidateCommandTests
{
    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", fileName);

    [Fact]
    public void Validate_conformant_dataset_returns_success()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        int exit = CliApp.Build().Run(["validate", dataset], TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
    }

    [Fact]
    public void Validate_conformant_dataset_with_strict_returns_success()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        int exit = CliApp.Build().Run(["validate", dataset, "--strict"], TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
    }

    [Fact]
    public void Validate_conformant_dataset_text_summary_has_no_literal_markup()
    {
        // #762: the "no findings" suffix was passed as an interpolated argument,
        // so Spectre escaped it and printed "[grey]...[/]" literally.
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var (exit, stdout) = RunCapturingAnsiConsole(["validate", dataset]);

        Assert.Equal(0, exit);
        Assert.Contains("Valid — S-127", stdout);
        Assert.Contains("rule(s) evaluated, no findings)", stdout);
        Assert.DoesNotContain("[grey]", stdout);
        Assert.DoesNotContain("[/]", stdout);
    }

    [Fact]
    public void Validate_emits_well_formed_json()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        var (exit, stdout) = RunCapturingStdout(["validate", dataset, "--format", "json"]);

        Assert.Equal(0, exit);

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal("S-127", root.GetProperty("specification").GetString());
        Assert.True(root.GetProperty("rulesAvailable").GetBoolean());
        Assert.True(root.GetProperty("valid").GetBoolean());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("findings").ValueKind);
        var counts = root.GetProperty("counts");
        foreach (var name in new[] { "critical", "error", "warning", "info", "expected" })
            Assert.Equal(0, counts.GetProperty(name).GetInt32());
    }

    [Theory]
    [InlineData(1, 0, 0, 0, 0, false, 6)]
    [InlineData(0, 1, 0, 0, 0, false, 6)]
    [InlineData(0, 0, 1, 0, 0, false, 0)]
    [InlineData(0, 0, 1, 0, 0, true, 6)]
    [InlineData(0, 0, 0, 1, 0, true, 0)]
    [InlineData(0, 0, 0, 0, 3, true, 0)]
    public void ExitCodeFor_fails_on_critical_and_error_but_not_expected(
        int critical, int error, int warning, int info, int expected, bool strict, int exitCode)
    {
        var counts = new ValidationCounts(critical, error, warning, info, expected);

        Assert.Equal(exitCode, ValidateCommand.ExitCodeFor(counts, strict));
    }

    [Fact]
    public void Validate_json_stays_well_formed_when_s101_updates_are_applied()
    {
        // #854: validate now applies sibling updates like render and info; the
        // update summary must not land in the JSON on stdout.
        var basePath = RenderCommandTests.FindS101BaseCellWithUpdate();
        Assert.SkipWhen(basePath is null,
            "No S-101 base cell (.000) with a sibling .001 update found under IC-ENC sample data.");

        var (_, stdout) = RunCapturingStdout(["validate", basePath!, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("S-101", doc.RootElement.GetProperty("specification").GetString());
    }

    [Fact]
    public void Validate_with_no_updates_flag_validates_s101_base_cell()
    {
        var basePath = RenderCommandTests.FindS101BaseCellWithUpdate();
        Assert.SkipWhen(basePath is null,
            "No S-101 base cell (.000) with a sibling .001 update found under IC-ENC sample data.");

        var (_, stdout) = RunCapturingStdout(["validate", basePath!, "--format", "json", "--no-updates"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("S-101", doc.RootElement.GetProperty("specification").GetString());
    }

    [Fact]
    public void Validate_with_missing_dataset_returns_nonzero()
    {
        int exit = CliApp.Build().Run(["validate", "does-not-exist.gml"], TestContext.Current.CancellationToken);
        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void Validate_with_bad_format_returns_nonzero()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        int exit = CliApp.Build().Run(["validate", dataset, "--format", "bogus"], TestContext.Current.CancellationToken);
        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void Validate_with_empty_suppress_returns_nonzero()
    {
        var dataset = FixturePath("marine_curve.gml");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        int exit = CliApp.Build().Run(["validate", dataset, "--suppress", ","], TestContext.Current.CancellationToken);
        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void Validate_suppressing_all_rules_drops_findings_and_passes()
    {
        // The S-57 cell's findings are all S-58 checks ("S58-*"); its
        // duplicate FOID (S58-560a) is one of them. Suppressing that family should leave
        // no effective findings and flip the dataset to valid (exit 0).
        var dir = Directory.CreateTempSubdirectory("s100-validate-").FullName;
        try
        {
            var dataset = SyntheticS57Cell.WriteWithSourceErrors(dir, "US5MA1BO.000");

            var (baselineExit, baselineOut) = RunCapturingStdout(["validate", dataset, "--format", "json"]);
            using var baseline = JsonDocument.Parse(baselineOut);
            var findings = baseline.RootElement.GetProperty("findings");
            int baselineFindings = findings.GetArrayLength();
            Assert.Contains(findings.EnumerateArray(), f => f.GetProperty("ruleId").GetString() == "S58-560a");
            Assert.Equal(6, baselineExit);

            var (exit, stdout) = RunCapturingStdout(
                ["validate", dataset, "--format", "json", "--suppress", "S58-*"]);

            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            Assert.True(root.GetProperty("valid").GetBoolean());
            Assert.Equal(0, root.GetProperty("findings").GetArrayLength());
            Assert.Equal(baselineFindings, root.GetProperty("suppressedCount").GetInt32());
            Assert.Equal(0, exit);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_suppressing_one_rule_keeps_other_errors_failing()
    {
        var dir = Directory.CreateTempSubdirectory("s100-validate-").FullName;
        try
        {
            var dataset = SyntheticS57Cell.WriteWithSourceErrors(dir, "US5MA1BO.000", zeroCompilationScale: true);

            var (baselineExit, _) = RunCapturingStdout(["validate", dataset, "--format", "json"]);
            Assert.Equal(6, baselineExit);

            // Suppress just one of the flagged rules; the zero compilation scale
            // (S58-1549, Critical) keeps it failing.
            int exit = CliApp.Build().Run(
                ["validate", dataset, "--suppress", "S58-560a"], TestContext.Current.CancellationToken);
            Assert.Equal(6, exit);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Several files ────────────────────────────────────────────────

    [Fact]
    public void Several_files_are_each_checked_and_compared()
    {
        using var copies = new Copies("S104/104US004SC1CO_20251217T12Z.h5");

        var (exit, stdout) = RunCapturingStdout(["validate", copies.First, copies.Second, copies.First, "--format", "json"]);

        // The same water levels twice: 98_3001 is Critical.
        Assert.Equal(6, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(["a.h5", "b.h5"], doc.RootElement.GetProperty("datasets").EnumerateArray().Select(d => d.GetProperty("datasetId").GetString()));
        var findings = doc.RootElement.GetProperty("findings").EnumerateArray().ToList();
        var overlap = Assert.Single(findings, f => f.GetProperty("ruleId").GetString() == "S158-98-98_3001");
        Assert.Equal("b.h5", overlap.GetProperty("datasetId").GetString());
        Assert.Equal("a.h5", overlap.GetProperty("relatedDatasets")[0].GetProperty("datasetId").GetString());
        Assert.All(findings, f => Assert.Contains(f.GetProperty("datasetId").GetString(), new[] { "a.h5", "b.h5" }));
    }

    [Fact]
    public void Several_files_list_the_checks_that_could_not_be_made()
    {
        using var copies = new Copies("S102/102US004MI1CI262227.h5");

        // Overlapping S-102 needs the catalogue's display scales. The file's
        // own findings aren't what this tests.
        var (exit, stdout) = RunCapturingAnsiConsole(["validate", copies.First, copies.Second, "--suppress", "S158-100-*"]);
        Assert.Equal(0, exit);
        Assert.Contains("Not checked", stdout);
        Assert.Contains("S158-98-98_3001", stdout);
        Assert.Contains("(b.h5, a.h5)", stdout);

        (_, stdout) = RunCapturingAnsiConsole(["validate", copies.First, copies.Second, "--suppress", "S158-98-*"]);
        Assert.DoesNotContain("Not checked", stdout);
    }

    [Theory]
    [InlineData(179.95, false)] // Points past 180°: the file's own checks say so.
    [InlineData(179.904, true)] // Only the edge of the last cells is past it.
    public void A_grid_past_180_degrees_is_reported_once(double west, bool byInteroperability)
    {
        var folder = Directory.CreateTempSubdirectory("s100-validate-").FullName;
        try
        {
            var grid = WriteCurrentGrid(Path.Combine(folder, "currents.h5"), west);
            var other = WriteCurrentGrid(Path.Combine(folder, "elsewhere.h5"), 0);

            var (_, stdout) = RunCapturingStdout(["validate", grid, other, "--format", "json"]);

            using var doc = JsonDocument.Parse(stdout);
            var rules = doc.RootElement.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("ruleId").GetString()).ToList();
            Assert.Equal(byInteroperability, rules.Contains("S158-98-98_4001"));
            Assert.Equal(!byInteroperability, rules.Contains("S158-100-100_0231"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A 10 × 10 grid of 0.01° cells. The writer refuses an origin out of range, so it's set afterwards.</summary>
    private static string WriteCurrentGrid(string path, double west)
    {
        var root = S111GriddedWriter.Encode(new S111Dataset
        {
            HorizontalCRS = 4326,
            IssueDate = "20260101",
            IssueTime = "000000Z",
            DepthTypeIndex = 1,
            SurfaceCurrentDepth = -4.5f,
            VerticalDatum = 48,
            DataDynamicity = 5,
            GeographicIdentifier = "SYNTHETIC",
            Coverages =
            [
                .. Enumerable.Range(0, 2).Select(step => new SurfaceCurrentCoverage
                {
                    OriginLatitude = 50.005,
                    OriginLongitude = 1.005,
                    SpacingLatitudinal = 0.01,
                    SpacingLongitudinal = 0.01,
                    NumPointsLatitudinal = 10,
                    NumPointsLongitudinal = 10,
                    TimePoint = new DateTime(2026, 1, 1, step, 0, 0, DateTimeKind.Utc),
                    Values = [.. Enumerable.Repeat(new SurfaceCurrentValue(1, 90), 100)],
                }),
            ],
        });
        var instance = root.Group("SurfaceCurrent").Group("SurfaceCurrent.01").SetAttribute("gridOriginLongitude", west + 0.005);
        foreach (var group in new[] { root, instance })
        {
            group.SetAttribute("westBoundLongitude", (float)Math.Min(west, 180)).SetAttribute("eastBoundLongitude", (float)Math.Min(west + 0.1, 180));
        }

        PureHdfWriter.Write(root, path);
        return path;
    }

    [Fact]
    public void A_single_file_is_not_compared()
    {
        var (exit, stdout) = RunCapturingStdout(["validate", FixturePath("marine_curve.gml"), "--format", "json"]);

        Assert.Equal(0, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(0, doc.RootElement.GetProperty("notChecked").GetArrayLength());
        Assert.False(doc.RootElement.TryGetProperty("datasets", out _));
    }

    [Fact]
    public void A_folder_cannot_be_validated_with_other_files()
        => Assert.NotEqual(0, CliApp.Build().Run(["validate", FixturePath("marine_curve.gml"), AppContext.BaseDirectory], TestContext.Current.CancellationToken));

    /// <summary>One fixture under two names, so that the two datasets overlap.</summary>
    private sealed class Copies : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("s100-validate-").FullName;

        public Copies(string fixture)
        {
            var source = FixturePath(fixture);
            Assert.SkipUnless(File.Exists(source), $"Fixture not found: {source}");
            File.Copy(source, First);
            File.Copy(source, Second);
        }

        public string First => Path.Combine(_folder, "a.h5");

        public string Second => Path.Combine(_folder, "b.h5");

        public void Dispose() => Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void List_checks_reports_each_catalogue_in_json()
    {
        var (exit, stdout) = RunCapturingStdout(["validate", "--list-checks", "--format", "json"]);

        Assert.Equal(0, exit);
        using var doc = JsonDocument.Parse(stdout);
        var catalogues = doc.RootElement.GetProperty("catalogues").EnumerateArray().ToDictionary(c => c.GetProperty("rulePack").GetString() ?? string.Empty);
        Assert.Equal("S-58", catalogues["S58Rules"].GetProperty("standard").GetString());
        Assert.Equal("S-158:101", catalogues["S101DatasetRules"].GetProperty("standard").GetString());
        Assert.Equal("S-158:100", catalogues["S158Part100Rules"].GetProperty("standard").GetString());
        Assert.Equal("S-158:100", catalogues["S158Part100GmlRules"].GetProperty("standard").GetString());
        Assert.Equal("S-158:100", catalogues["S158Part100Hdf5Rules"].GetProperty("standard").GetString());
        Assert.Equal("S-158:100", catalogues["S158Part100ExchangeSetRules"].GetProperty("standard").GetString());

        // One entry for the two S-158:98 packs: all but 98_7006.
        var s98 = catalogues["S158Part98Rules"];
        Assert.Equal("S-158:98", s98.GetProperty("standard").GetString());
        Assert.Equal((17, 18), (s98.GetProperty("implemented").GetInt32(), s98.GetProperty("total").GetInt32()));

        var s58 = catalogues["S58Rules"];
        Assert.Equal("8.0.0", s58.GetProperty("edition").GetString());
        var critical = s58.GetProperty("classes").EnumerateArray().Single(c => c.GetProperty("severity").GetString() == "Critical");
        Assert.True(critical.GetProperty("implemented").GetInt32() < critical.GetProperty("total").GetInt32());
        // S-58 1518a and 1518b need the S-62 agency list (#1945).
        Assert.Contains("1518a", s58.GetProperty("notImplemented").EnumerateArray().Select(e => e.GetString()));
        var hdf5 = catalogues["S158Part100Hdf5Rules"];
        Assert.Equal(66, hdf5.GetProperty("total").GetInt32());
        Assert.Equal(60, hdf5.GetProperty("implemented").GetInt32());
        foreach (var catalogue in catalogues.Values)
        {
            var classes = catalogue.GetProperty("classes").EnumerateArray().ToList();
            Assert.Equal(catalogue.GetProperty("total").GetInt32(), classes.Sum(c => c.GetProperty("total").GetInt32()));
            Assert.Equal(catalogue.GetProperty("implemented").GetInt32(), classes.Sum(c => c.GetProperty("implemented").GetInt32()));
            Assert.Equal(
                catalogue.GetProperty("total").GetInt32() - catalogue.GetProperty("implemented").GetInt32(),
                catalogue.GetProperty("notImplemented").GetArrayLength());
        }
    }

    [Fact]
    public void List_checks_text_has_a_row_per_catalogue()
    {
        var (exit, stdout) = RunCapturingAnsiConsole(["validate", "--list-checks"]);

        Assert.Equal(0, exit);
        Assert.Contains("S-58 Ed 8.0.0", stdout);
        Assert.Contains("S-158:101 Ed 1.1.0", stdout);
        Assert.Contains("S-158:100 Ed 1.0.0", stdout);
        Assert.Contains("S-158:98 Ed 1.0.0", stdout);
        Assert.Contains("Not implemented in S-158:98: 98_7006", stdout);
        Assert.Contains("Not implemented in S-58: 1518a, 1518b", stdout);
        Assert.Contains("Not implemented in S-158:100 (S158Part100GmlRules): 100_0164", stdout);
        Assert.Contains("Not implemented in S-158:100 (S158Part100Hdf5Rules): 100_0186", stdout);
        Assert.DoesNotContain("[grey]", stdout);
    }

    [Fact]
    public void List_checks_takes_no_dataset()
    {
        var dataset = FixturePath("marine_curve.gml");

        int exit = CliApp.Build().Run(["validate", dataset, "--list-checks"], TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void Validate_without_a_dataset_or_list_checks_fails()
    {
        int exit = CliApp.Build().Run(["validate"], TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
    }

    /// <summary>
    /// Runs the CLI with the static <see cref="AnsiConsole"/> (which the text
    /// output writes through) redirected to a wide, colourless in-memory console,
    /// as when output is piped or <c>NO_COLOR</c> is set.
    /// </summary>
    private static (int Exit, string Stdout) RunCapturingAnsiConsole(string[] args)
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

    private static (int Exit, string Stdout) RunCapturingStdout(string[] args)
    {
        var original = Console.Out;
        var buffer = new StringWriter();
        Console.SetOut(buffer);
        try
        {
            int exit = CliApp.Build().Run(args);
            return (exit, buffer.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }
}
