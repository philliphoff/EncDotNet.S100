using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// Runs <see cref="S58Rules"/> on the IHO S-58 Ed 8.0 test datasets and checks
/// that each implemented check fires on the cell <c>index/Index.xlsx</c> names
/// for it. The cells are IHO material and aren't committed: fetch them with
/// <c>tools/s58-checks/fetch-test-datasets.sh</c> (into
/// <c>~/.cache/encdotnet/s58</c>) or point <c>ENCDOTNET_S58_TESTDATA</c> at a
/// copy. The test skips when neither is there.
/// </summary>
public partial class S58TestDatasetTests
{
    private const string DataVariable = "ENCDOTNET_S58_TESTDATA";

    // Implemented checks the index cell can't show yet: 540a here only checks
    // that DSID and DSPM exist, and the cell drops a subfield; 1522b is about
    // an update file's own DSID, which the applied cell doesn't carry. Both
    // come with the encoding and update checks.
    private static readonly HashSet<string> NotYetShown = ["540a", "1522b"];

    [Fact]
    public void Each_implemented_check_fires_on_its_index_cell()
    {
        var root = FindRoot();
        Assert.SkipWhen(root is null, $"S-58 test datasets not found; run tools/s58-checks/fetch-test-datasets.sh or set {DataVariable}.");

        var index = ReadIndex(Path.Combine(root!, "index", "Index.xlsx"));
        var implemented = S58Rules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().ToHashSet();
        var fired = new Dictionary<string, HashSet<string>>();
        var misses = new List<string>();
        var tested = 0;

        foreach (var (check, cell) in index)
        {
            if (!implemented.Contains(check) || NotYetShown.Contains(check)) continue;
            if (!fired.TryGetValue(cell, out var checks))
                fired[cell] = checks = Run(root!, cell);
            tested++;
            if (!checks.Contains(check)) misses.Add($"{check} on {cell}");
        }

        Assert.True(tested > 50, $"Only {tested} index rows matched implemented checks.");
        Assert.Empty(misses);
    }

    [Fact]
    public void Each_exchange_set_check_fires_on_its_index_cell()
    {
        var root = FindRoot();
        Assert.SkipWhen(root is null, $"S-58 test datasets not found; run tools/s58-checks/fetch-test-datasets.sh or set {DataVariable}.");

        var index = ReadIndex(Path.Combine(root!, "index", "Index.xlsx"));
        var implemented = S58Rules.ExchangeSetRules.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().ToHashSet();
        var fired = new Dictionary<string, HashSet<string>>();
        var misses = new List<string>();
        var tested = 0;

        foreach (var (check, cell) in index)
        {
            if (!implemented.Contains(check)) continue;
            if (!fired.TryGetValue(cell, out var checks))
                fired[cell] = checks = RunExchangeSets(root!, cell);
            tested++;
            if (!checks.Contains(check)) misses.Add($"{check} on {cell}");
        }

        Assert.True(tested >= 14, $"Only {tested} index rows matched exchange-set checks.");
        Assert.Empty(misses);
    }

    // Every folder in the cell's tree that holds a catalogue or a data set
    // file is an exchange set: some cells hold more than one test case.
    private static HashSet<string> RunExchangeSets(string root, string cell)
        => Directory.EnumerateDirectories(Path.Combine(root, "datasets", cell), "*", SearchOption.AllDirectories)
            .Where(d => Directory.EnumerateFiles(d).Any(f =>
                string.Equals(Path.GetFileName(f), S58ExchangeSet.CatalogueFileName, StringComparison.OrdinalIgnoreCase)
                || UpdateExtension().IsMatch(Path.GetExtension(f))))
            .SelectMany(d => S58Rules.ExchangeSetRules.Run(S58ExchangeSet.Open(d)).Findings)
            .Select(f => f.RuleId["S58-".Length..])
            .ToHashSet();

    private static HashSet<string> Run(string root, string cell)
    {
        // The base cell and its update files, each read on its own: checks
        // such as 533 and 534 are about an update file's own records. Some
        // cells hold more than one test case, so take the files nearest the
        // cell's folder.
        var files = Directory.EnumerateFiles(Path.Combine(root, "datasets", cell), "*.*", SearchOption.AllDirectories)
            .Where(f => UpdateExtension().IsMatch(Path.GetExtension(f)))
            .GroupBy(f => Path.GetDirectoryName(f))
            .OrderBy(g => g.Key!.Length).ThenBy(g => g.Key, StringComparer.Ordinal)
            .First();
        return files
            .SelectMany(f => S58Rules.Default.Run(S57DocumentReader.ReadFromFile(f)).Findings)
            .Select(f => f.RuleId["S58-".Length..])
            .ToHashSet();
    }

    [GeneratedRegex(@"^\.\d{3}$")]
    private static partial Regex UpdateExtension();

    private static string? FindRoot()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable(DataVariable),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "encdotnet", "s58"),
        };
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrEmpty(candidate) || !Directory.Exists(candidate)) continue;
            var index = Directory.EnumerateFiles(candidate, "Index.xlsx", SearchOption.AllDirectories).FirstOrDefault();
            if (index is not null) return Path.GetDirectoryName(Path.GetDirectoryName(index));
        }
        return null;
    }

    // Index.xlsx has one sheet: column A is the check, column B the cell
    // ("AA400014 (00700014)" names a cell whose file name differs).
    private static List<(string Check, string Cell)> ReadIndex(string path)
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var zip = ZipFile.OpenRead(path);
        var shared = XDocument.Load(zip.GetEntry("xl/sharedStrings.xml")!.Open())
            .Descendants(m + "si")
            .Select(si => string.Concat(si.Descendants(m + "t").Select(t => t.Value)))
            .ToList();
        var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());

        var rows = new List<(string, string)>();
        foreach (var row in sheet.Descendants(m + "row"))
        {
            var cells = row.Elements(m + "c").ToDictionary(
                c => Regex.Replace((string?)c.Attribute("r") ?? string.Empty, @"\d", string.Empty),
                c => (string?)c.Attribute("t") == "s" ? shared[int.Parse((string)c.Element(m + "v")!)] : (string?)c.Element(m + "v"));
            if (cells.GetValueOrDefault("A") is not { } check || cells.GetValueOrDefault("B") is not { } cell) continue;
            if (check == "Check") continue;
            rows.Add((check.Trim(), cell.Trim().Split(' ')[0]));
        }
        return rows;
    }
}
