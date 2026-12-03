using System.Text;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// Runs <see cref="S101DatasetRules.Default"/> over real S-101 cells and
/// expects no Critical findings on conformant data (S-158:101 Ed 1.1.0; design
/// note <c>docs/design/enc-validation-checks.md</c> §5). The data isn't
/// committed: each test skips unless its folder is set.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>
/// <c>S100_S101_TEST_DATASETS</c>: a checkout of
/// <c>iho-ohi/S-101-Test-Datasets</c>; the cells under
/// <c>S-101_Test_DataSets/cells</c> are used.
/// </description></item>
/// <item><description>
/// <c>S100_S101_CELLS</c>: any folder of S-101 base cells (<c>*.000</c>),
/// searched recursively, for example producers' trial data. Producers' data
/// has real errors, and cells of S-101 Ed 1.x use associations and
/// attributes that Ed 2.0.0 renamed, so this test only checks that every rule
/// runs, and writes the findings per rule to the test output.
/// </description></item>
/// </list>
/// The S-164 v2.0.0 exchange sets are covered in
/// <c>EncDotNet.S100.S164.Tests</c>.
/// </remarks>
public sealed class S158Part101SmokeTests
{
    /// <summary>
    /// Critical findings the IHO S-101 test datasets are expected to have:
    /// faults in the synthetic cells, which place features without regard to
    /// these checks. Keyed by cell and rule; the value is the count.
    /// </summary>
    private static readonly Dictionary<(string Cell, string Rule), int> IhoExpected = new()
    {
        // An Obstruction with both valueOfSounding and defaultClearanceDepth.
        [("101AA00DS0013.000", "S158-101-101_1229")] = 1,
        // RadarTransponderBeacons in open water with no structure.
        [("101AA00DS0021.000", "S158-101-101_1318")] = 2,
        // Traffic and warning signal stations in open water with no structure.
        [("101AA00DS0022.000", "S158-101-101_1318")] = 4,
    };

    /// <summary>
    /// The IHO S-101 test datasets have no Critical finding, except the ones
    /// in <see cref="IhoExpected"/>.
    /// </summary>
    [Fact]
    public void IhoTestDatasetsHaveNoCriticalFindings()
    {
        var root = Environment.GetEnvironmentVariable("S100_S101_TEST_DATASETS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "S100_S101_TEST_DATASETS isn't set.");
        var cells = Path.Combine(root!, "S-101_Test_DataSets", "cells");
        Assert.SkipUnless(Directory.Exists(cells), $"{cells} doesn't exist.");

        AssertNoCriticalFindings(Directory.EnumerateFiles(cells, "*.000", SearchOption.AllDirectories), IhoExpected);
    }

    /// <summary>Every rule runs on every base cell under <c>S100_S101_CELLS</c>.</summary>
    [Fact]
    public void LocalCellsValidate()
    {
        var root = Environment.GetEnvironmentVariable("S100_S101_CELLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "S100_S101_CELLS isn't set.");
        Assert.SkipUnless(Directory.Exists(root), $"{root} doesn't exist.");

        var findings = Validate(Directory.EnumerateFiles(root!, "*.000", SearchOption.AllDirectories));
        var failures = findings.Where(f => f.Finding.Message.StartsWith($"Rule '{f.Finding.RuleId}' threw", StringComparison.Ordinal)).ToList();
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(20).Select(f => $"{f.Cell}: {f.Finding.Message}")));
    }

    private static void AssertNoCriticalFindings(IEnumerable<string> paths, Dictionary<(string Cell, string Rule), int> expected)
    {
        var critical = Validate(paths).Where(f => f.Finding.Severity == ValidationSeverity.Critical).ToList();
        var actual = critical.GroupBy(c => (c.Cell, c.Finding.RuleId)).ToDictionary(g => g.Key, g => g.Count());
        var unexpected = critical.Where(c => !expected.ContainsKey((c.Cell, c.Finding.RuleId))).ToList();
        Assert.True(unexpected.Count == 0,
            $"{unexpected.Count} unexpected Critical findings:\n" +
            string.Join('\n', unexpected.Take(50).Select(c => $"{c.Cell} {c.Finding.RuleId}: {c.Finding.Message}")));
        Assert.Equal(expected.OrderBy(e => e.Key), actual.OrderBy(a => a.Key));
    }

    /// <summary>Validates every S-101 cell in <paramref name="paths"/> and writes a summary to the test output.</summary>
    private static List<(string Cell, ValidationFinding Finding)> Validate(IEnumerable<string> paths)
    {
        var all = new List<(string Cell, ValidationFinding Finding)>();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var cells = 0;
        var slow = new List<string>();
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            var document = S101DocumentReader.ReadFromFile(path);
            if (!document.Identification.ProductSpecification.Contains("S-101", StringComparison.Ordinal)) continue;
            cells++;
            var started = System.Diagnostics.Stopwatch.StartNew();
            var report = S101DatasetRules.Default.Run(S101DatasetView.From(document, decoder: null));
            if (started.Elapsed.TotalSeconds > 5) slow.Add($"{Path.GetFileName(path)} {started.Elapsed.TotalSeconds:0.0} s");
            foreach (var finding in report.Findings)
            {
                counts[finding.RuleId] = counts.GetValueOrDefault(finding.RuleId) + 1;
                all.Add((Path.GetFileName(path), finding));
            }
        }

        Assert.SkipWhen(cells == 0, "No S-101 cells found.");
        var summary = new StringBuilder($"{cells} cells. Findings by rule:");
        foreach (var (rule, count) in counts) summary.Append($"\n  {rule}: {count}");
        if (slow.Count > 0) summary.Append($"\nSlower than 5 s: {string.Join(", ", slow)}");
        TestContext.Current.TestOutputHelper?.WriteLine(summary.ToString());
        return all;
    }
}
