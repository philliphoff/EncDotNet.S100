using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S122.DataModel;
using EncDotNet.S100.Datasets.S122.Validation;
using EncDotNet.S100.Datasets.S123;
using EncDotNet.S100.Datasets.S123.DataModel;
using EncDotNet.S100.Datasets.S123.Validation;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Datasets.S124.DataModel;
using EncDotNet.S100.Datasets.S124.Validation;
using EncDotNet.S100.Datasets.S125;
using EncDotNet.S100.Datasets.S125.DataModel;
using EncDotNet.S100.Datasets.S125.Validation;
using EncDotNet.S100.Datasets.S127;
using EncDotNet.S100.Datasets.S127.DataModel;
using EncDotNet.S100.Datasets.S127.Validation;
using EncDotNet.S100.Datasets.S128;
using EncDotNet.S100.Datasets.S128.DataModel;
using EncDotNet.S100.Datasets.S128.Validation;
using EncDotNet.S100.Datasets.S129;
using EncDotNet.S100.Datasets.S129.DataModel;
using EncDotNet.S100.Datasets.S129.Validation;
using EncDotNet.S100.Datasets.S131;
using EncDotNet.S100.Datasets.S131.DataModel;
using EncDotNet.S100.Datasets.S131.Validation;
using EncDotNet.S100.Datasets.S201;
using EncDotNet.S100.Datasets.S201.DataModel;
using EncDotNet.S100.Datasets.S201.Validation;
using EncDotNet.S100.Datasets.S411;
using EncDotNet.S100.Datasets.S411.DataModel;
using EncDotNet.S100.Datasets.S411.Validation;
using EncDotNet.S100.Datasets.S412;
using EncDotNet.S100.Datasets.S412.DataModel;
using EncDotNet.S100.Datasets.S412.Validation;
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Datasets.S421.DataModel;
using EncDotNet.S100.Datasets.S421.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Every GML product's rule pack runs the S-158:100 Part 10b rules
/// (<see cref="S158Part100GmlRules"/>) on what its reader read, and the
/// repository's GML fixtures get no finding that isn't a defect of the file.
/// </summary>
public class S158Part100GmlPackTests
{
    private sealed record Pack(IEnumerable<string> RuleIds, Func<Stream, ValidationReport> Validate);

    private static readonly Dictionary<string, Pack> Packs = new(StringComparer.Ordinal)
    {
        ["S122"] = Create(S122MarineProtectedAreaRules.Default, s => S122MarineProtectedAreaDataset.From(S122Dataset.Open(s), out _)),
        ["S123"] = Create(S123RadioServicesRules.Default, s => S123RadioServicesDataset.From(S123Dataset.Open(s), out _)),
        ["S124"] = Create(S124NavigationalWarningRules.Default, s => S124NavigationalWarning.From(S124Dataset.Open(s), out _)),
        ["S125"] = Create(S125AtonRules.Default, s => S125AtonDataset.From(S125Dataset.Open(s), out _)),
        ["S127"] = Create(S127MarineServicesRules.Default, s => S127MarineServicesDataset.From(S127Dataset.Open(s), out _)),
        ["S128"] = Create(S128CatalogueRules.Default, s => S128ProductCatalogue.From(S128Dataset.Open(s), out _)),
        ["S129"] = Create(S129UkcRules.Default, s => S129UnderKeelClearancePlan.From(S129Dataset.Open(s), out _)),
        ["S131"] = Create(S131HarbourInfrastructureRules.Default, s => S131HarbourInfrastructureDataset.From(S131Dataset.Open(s), out _)),
        ["S201"] = Create(S201AtonRules.Default, s => S201AtonInventory.From(S201Dataset.Open(s), out _)),
        ["S411"] = Create(S411SeaIceRules.Default, s => S411SeaIceInventory.From(S411Dataset.Open(s), out _)),
        ["S412"] = Create(S412MarineWeatherWarningRules.Default, s => S412MarineWeatherWarnings.From(S412Dataset.Open(s), out _)),
        ["S421"] = Create(S421RoutePlanRules.Default, s => S421RoutePlan.From(S421Dataset.Open(s), out _)),
    };

    // Official samples and complete synthetic datasets: no findings at all.
    private static readonly HashSet<string> Clean = new(StringComparer.Ordinal)
    {
        "12900MCTDS130TS.gml", "12900MCTDS200TS.gml", // IHO S-129 test datasets
        "cis_seaice_eggcode_permutations.gml", "cis_seaice_synthetic.gml", // the JCOMM form
        "display_modes.gml", "display_modes_list.gml", "empty_iceact_total_concentration.gml",
        "marine_mixed_namespaces.gml", // S-100 Edition 4.0.0 form, no header
        "marine_curve.gml", "radio_services.gml", "synthetic_all_warnings.gml",
    };

    // Most fixtures leave out association titles (0175), header fields (0179)
    // or srsName (0180), or write srsName as "EPSG:4326" (0184).
    private static readonly string[] CommonOmissions = ["100_0175", "100_0179", "100_0180", "100_0184"];

    // The other defects, which each of these files really has.
    private static readonly Dictionary<string, string[]> OtherDefects = new(StringComparer.Ordinal)
    {
        ["radio_invalid.gml"] = ["100_0178"],
        ["navwarn_ccg_ed2.gml"] = ["100_0178"], // theWarning names another dataset's warning
        ["navwarn_ccg_ed2_bilingual.gml"] = ["100_0178"],
        ["navwarn_with_xlinks.gml"] = ["100_0178"],
        ["marine_relationships.gml"] = ["100_0178"],
        ["marine_geometry_by_reference.gml"] = ["100_0166"],
        ["harbour_typed.gml"] = ["100_0178"],
        ["aton_unresolved.gml"] = ["100_0178"],
        ["RTE-TEST-GMIN.s421.gml"] = ["100_0172"], // the IEC samples' references have no '#'
        ["RTE-TEST-GBASIC.s421.gml"] = ["100_0172", "100_0178"],
        ["RTE-TEST-GFULL.s421.gml"] = ["100_0172", "100_0178"],
    };

    private static Pack Create<TModel>(ValidationRuleSet<TModel> rules, Func<Stream, TModel> open) =>
        new(rules.Rules.Select(r => r.RuleId), stream => rules.Run(open(stream)));

    public static TheoryData<string> Products => [.. Packs.Keys];

    [Fact]
    public void Packs_CoverEveryGmlProduct() =>
        Assert.Equal(
            S100Products.All.Where(p => p.MatchGml is not null).Select(p => p.Spec.Replace("-", "", StringComparison.Ordinal)).Order(),
            Packs.Keys.Order());

    [Theory]
    [MemberData(nameof(Products))]
    public void Pack_HasEveryRuleOnce(string product)
    {
        var ids = Packs[product].RuleIds.ToList();

        Assert.Equal(S158Part100GmlRules.RuleIds, ids.Where(id => id.StartsWith("S158-100-", StringComparison.Ordinal)));
        Assert.Equal(ids.Distinct(), ids);
    }

    [Theory]
    [MemberData(nameof(Products))]
    public void Fixtures_HaveOnlyTheirOwnDefects(string product)
    {
        var folder = Path.Combine(FindRepositoryRoot(), "tests", "datasets", product);
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".gml", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(files);

        bool anyFinding = false;
        foreach (var file in files)
        {
            using var stream = File.OpenRead(file);
            var name = Path.GetFileName(file);
            var found = Packs[product].Validate(stream).Findings
                .Where(f => f.RuleId.StartsWith("S158-100-", StringComparison.Ordinal))
                .Select(f => f.RuleId["S158-100-".Length..])
                .Distinct().ToList();
            anyFinding |= found.Count > 0;

            var expected = OtherDefects.GetValueOrDefault(name, []);
            Assert.True(
                Clean.Contains(name) ? found.Count == 0 : found.Except(CommonOmissions).SequenceEqual(expected),
                $"{name} has {string.Join(", ", found)}.");
        }

        // The reader hands its inspection to the pack; the S-129 samples have no defect to show it.
        Assert.True(anyFinding || product == "S129");
    }

    [Theory]
    [MemberData(nameof(Products))]
    public void Pack_ReportsWhatTheReaderFound(string product)
    {
        // Any fixture with a position put outside the CRS range.
        var folder = Path.Combine(FindRepositoryRoot(), "tests", "datasets", product);
        var file = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".gml", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).First();
        var document = System.Xml.Linq.XDocument.Load(file);
        var position = document.Descendants().First(e => e.Name.LocalName is "pos" or "posList");
        position.Value = "bad " + position.Value.Trim().Split(' ', 2)[1];

        using var stream = new MemoryStream();
        document.Save(stream);
        stream.Position = 0;

        Assert.Contains(Packs[product].Validate(stream).Findings, f => f.RuleId == "S158-100-100_0183");
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"Could not find EncDotNet.S100.slnx above {AppContext.BaseDirectory}.");
    }
}
