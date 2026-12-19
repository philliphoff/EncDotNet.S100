using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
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

    // The report for check 507's cell lists the FOID of each feature that
    // lacks a mandatory attribute ("AA 0530461915 00689"); the cell's other
    // features have what they need. The report expects 220 findings.
    [Fact]
    public void Mandatory_attributes_are_only_reported_on_the_features_the_report_lists()
    {
        var root = FindRoot();
        Assert.SkipWhen(root is null, $"S-58 test datasets not found; run tools/s58-checks/fetch-test-datasets.sh or set {DataVariable}.");

        var folder = Path.Combine(root!, "datasets", "AA400002");
        var listed = ReadReportFoids(Path.Combine(folder, "AA400002 Dataset Report.docx"));
        var cell = Directory.EnumerateFiles(folder, "AA400002.000", SearchOption.AllDirectories).OrderBy(f => f.Length).First();
        var findings = S58Rules.Default.Run(S57DocumentReader.ReadFromFile(cell)).Findings.Where(f => f.RuleId == "S58-507").ToList();

        Assert.Equal(220, findings.Count);
        Assert.All(findings, f =>
        {
            var foid = FindingFoid().Match(f.Message);
            Assert.True(listed.Contains((long.Parse(foid.Groups[1].Value), int.Parse(foid.Groups[2].Value))), f.Message);
        });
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

    // The index names AA400012 for 536 and 540b, but its report has no test
    // case for either and its file has no repeated or prohibited field.
    // AA500014 shows 536 as a secondary finding of 38.
    private static readonly HashSet<(string, string)> NoTestCase = [("536", "AA400012"), ("540b", "AA400012")];

    [Fact]
    public void Each_update_and_encoding_check_fires_on_its_index_cell()
    {
        var root = FindRoot();
        Assert.SkipWhen(root is null, $"S-58 test datasets not found; run tools/s58-checks/fetch-test-datasets.sh or set {DataVariable}.");

        var index = ReadIndex(Path.Combine(root!, "index", "Index.xlsx"));
        var implemented = S58Rules.UpdateStepRules.Rules.Select(r => r.SourceCheck?.CheckId)
            .Concat(S58Rules.EncodingRules.Rules.Select(r => r.SourceCheck?.CheckId))
            .Concat(S58Rules.UpdateFileRules.Rules.Select(r => r.SourceCheck?.CheckId))
            .OfType<string>()
            .Except(S58Rules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>())
            .ToHashSet();
        var fired = new Dictionary<string, HashSet<string>>();
        var misses = new List<string>();
        var tested = 0;

        foreach (var (check, cell) in index)
        {
            if (!implemented.Contains(check) || NoTestCase.Contains((check, cell))) continue;
            if (!fired.TryGetValue(cell, out var checks))
                fired[cell] = checks = RunUpdates(root!, cell);
            tested++;
            if (!checks.Contains(check)) misses.Add($"{check} on {cell}");
        }

        Assert.True(tested >= 9, $"Only {tested} index rows matched update and encoding checks.");
        Assert.Empty(misses);
    }

    // The index names the cells for 548a and 555a as "548" and "555".
    [Theory]
    [InlineData("548a", "AA400003")]
    [InlineData("555a", "AA500008")]
    public void Lettered_check_fires_on_the_cell_the_index_names_without_its_letter(string check, string cell)
    {
        var root = FindRoot();
        Assert.SkipWhen(root is null, $"S-58 test datasets not found; run tools/s58-checks/fetch-test-datasets.sh or set {DataVariable}.");

        Assert.Contains((check[..^1], cell), ReadIndex(Path.Combine(root!, "index", "Index.xlsx")));
        Assert.Contains(check, Run(root!, cell).Union(RunUpdates(root!, cell)));
    }

    // The base cell and its update files from the folder (some catalogues
    // leave updates out): the encoding checks on each file, the update-file
    // checks on each update and the update-step checks along the sequence.
    private static HashSet<string> RunUpdates(string root, string cell)
    {
        var files = Directory.EnumerateFiles(Path.Combine(root, "datasets", cell), "*.*", SearchOption.AllDirectories)
            .Where(f => UpdateExtension().IsMatch(Path.GetExtension(f))
                && !string.Equals(Path.GetFileName(f), S58ExchangeSet.CatalogueFileName, StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => Path.GetDirectoryName(f))
            .OrderBy(g => g.Key!.Length).ThenBy(g => g.Key, StringComparer.Ordinal)
            .First()
            .OrderBy(f => Path.GetExtension(f), StringComparer.Ordinal)
            .ToList();
        var findings = new List<ValidationFinding>();
        S57Document? current = null;
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            var isUpdate = !path.EndsWith(".000", StringComparison.Ordinal);
            findings.AddRange(S58Rules.EncodingRules.Run(S58EncodedFile.Read(Path.GetFileName(path), isUpdate, bytes)).Findings);
            var document = S57DocumentReader.Read(bytes);
            if (!isUpdate)
            {
                current = document;
                continue;
            }
            findings.AddRange(S58Rules.UpdateFileRules.Run(document).Findings);
            if (current is null) continue;
            findings.AddRange(S58Rules.UpdateStepRules.Run(new S58UpdateStep(current, document, Path.GetFileName(path))).Findings);
            var next = S57UpdateApplicator.Apply(current, [document], out var report);
            current = report.Success && report.AppliedThroughUpdateNumber > report.BaseUpdateNumber ? next : null;
        }
        return [.. findings.Select(f => f.RuleId["S58-".Length..])];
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

    private static HashSet<(long Fidn, int Fids)> ReadReportFoids(string path)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(stream).Descendants(w + "p")
            .Select(p => ReportFoid().Match(string.Concat(p.Descendants(w + "t").Select(t => t.Value))))
            .Where(m => m.Success)
            .Select(m => (long.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)))
            .ToHashSet();
    }

    [GeneratedRegex(@"^\s*AA (\d{10}) (\d{5})\s*$")]
    private static partial Regex ReportFoid();

    [GeneratedRegex(@"FIDN=(\d+), FIDS=(\d+)")]
    private static partial Regex FindingFoid();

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
