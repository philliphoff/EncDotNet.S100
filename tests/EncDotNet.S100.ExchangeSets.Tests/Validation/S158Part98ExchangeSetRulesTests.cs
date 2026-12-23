using System.Globalization;
using System.Xml.Linq;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Testing;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Testing.ConformantExchangeSet;

namespace EncDotNet.S100.ExchangeSets.Tests.Validation;

/// <summary>
/// The IHO S-158:98 Ed 1.0.0 checks in <see cref="S158Part98ExchangeSetRules"/>
/// on a synthetic exchange set.
/// </summary>
public sealed class S158Part98ExchangeSetRulesTests
{
    private const string OtherGrid = "S-102/DATASET_FILES/102ZZ00TEST3.h5";

    [Fact]
    public void The_pack_has_the_checks_that_read_the_catalogue()
        => Assert.Equal(
            ["98_3002", "98_5001", "98_5002", "98_6001", "98_6002"],
            S158Part98ExchangeSetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId));

    [Fact]
    public async Task A_conformant_set_has_no_findings_and_misses_no_check()
    {
        var report = await RunAsync(new ConformantExchangeSet(), verify: true);

        Assert.Empty(report.Findings);
        Assert.Empty(report.NotChecked);
    }

    // ── 98_3002 ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Bathymetry_at_one_maximum_display_scale_must_not_overlap()
    {
        var set = new ConformantExchangeSet();
        Scales(set.Record(Grid), maximum: 10000);
        Scales(set.AddDataset(OtherGrid, "S-102", "newDataset", 1, 0, "2026-11-02"), maximum: 10000);

        var finding = Assert.Single((await RunAsync(set)).Findings);

        Assert.Equal(("S158-98-98_3002", ValidationSeverity.Error), (finding.RuleId, finding.Severity));
        Assert.Equal("102ZZ00TEST3.h5", finding.DatasetId);
        Assert.Equal("102ZZ00TEST2.h5", Assert.Single(finding.RelatedDatasets).DatasetId);
        Assert.Equal((50, 1, 51, 2), (finding.BoundingBox?.SouthLatitude, finding.BoundingBox?.WestLongitude, finding.BoundingBox?.NorthLatitude, finding.BoundingBox?.EastLongitude));
    }

    [Theory]
    [InlineData("50 1 50 2 51 2 51 1 50 1", 20000)]
    [InlineData("50 1.995 50 3 51 3 51 1.995 50 1.995", 10000)]
    [InlineData("50 2 50 3 51 3 51 2 50 2", 10000)]
    public async Task Another_scale_or_a_narrow_overlap_is_allowed(string polygon, int maximum)
    {
        var set = new ConformantExchangeSet();
        Scales(set.Record(Grid), maximum: 10000);
        var other = set.AddDataset(OtherGrid, "S-102", "newDataset", 1, 0, "2026-11-02");
        Scales(other, maximum: maximum);
        Polygon(other, polygon);

        var report = await RunAsync(set);

        Assert.Empty(report.Findings);
        Assert.Empty(report.NotChecked);
    }

    [Fact]
    public async Task Bathymetry_without_a_maximum_display_scale_is_not_checked()
    {
        var set = new ConformantExchangeSet();
        set.AddDataset(OtherGrid, "S-102", "newDataset", 1, 0, "2026-11-02");

        var report = await RunAsync(set);

        Assert.Empty(report.Findings);
        var notChecked = Assert.Single(report.NotChecked);
        Assert.Equal("S158-98-98_3002", notChecked.RuleId);
        Assert.Equal(["102ZZ00TEST2.h5", "102ZZ00TEST3.h5"], notChecked.DatasetIds);
    }

    [Theory]
    [InlineData("2026-11-01T00:00:00Z", "2026-11-02T00:00:00Z", 1, 0)]
    [InlineData("2026-11-01T06:00:00Z", "2026-11-02T06:00:00Z", 0, 0)]
    [InlineData(null, null, 0, 1)]
    public async Task Forecasts_are_compared_only_for_the_same_period(string? begin, string? end, int findings, int notChecked)
    {
        var set = new ConformantExchangeSet();
        Period(set.AddDataset("S-104/DATASET_FILES/104ZZ00A.h5", "S-104", "newDataset", 1, 0, "2026-11-01"), "2026-11-01T00:00:00Z", "2026-11-02T00:00:00Z");
        Period(set.AddDataset("S-104/DATASET_FILES/104ZZ00B.h5", "S-104", "newDataset", 1, 0, "2026-11-01"), begin, end);

        var report = await RunAsync(set);

        Assert.Equal((findings, notChecked), (report.Findings.Count, report.NotChecked.Count));
    }

    [Theory]
    [InlineData("50 1 50 2 51 1 50 1", "51 2 51 1.02 50.02 2 51 2", 0)]
    [InlineData("50 1 50 2 51 1 50 1", "51 2 51 1 50 1 51 2", 1)]
    public async Task Cells_are_compared_by_polygon_not_by_box(string a, string b, int findings)
    {
        var set = new ConformantExchangeSet();
        Polygon(set.Record(Base), a);
        Polygon(set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST2.000", "S-101", "newDataset", 1, 0, "2026-11-02"), b);

        Assert.Equal(findings, (await RunAsync(set)).Findings.Count);
    }

    [Fact]
    public async Task Cells_for_other_scales_or_without_polygons_are_not_reported()
    {
        var set = new ConformantExchangeSet();
        Scales(set.Record(Base), minimum: 90000, maximum: 22000);
        Scales(set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST2.000", "S-101", "newDataset", 1, 0, "2026-11-02"), minimum: 22000, maximum: 8000);
        Assert.Empty((await RunAsync(set)).Findings);

        set.Record(Base).Element(Xc + "dataCoverage")?.Remove();
        var report = await RunAsync(set);
        Assert.Empty(report.Findings);
        Assert.Contains("polygon", Assert.Single(report.NotChecked).Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("S-124")]
    [InlineData("S-129")]
    [InlineData("S-421")]
    public async Task Some_products_may_overlap(string product)
    {
        var set = new ConformantExchangeSet();
        var number = product[2..];
        set.AddDataset($"{product}/DATASET_FILES/{number}ZZ00A.gml", product, "newDataset", 1, 0, "2026-11-01");
        set.AddDataset($"{product}/DATASET_FILES/{number}ZZ00B.gml", product, "newDataset", 1, 0, "2026-11-01");

        var report = await RunAsync(set);

        Assert.Empty(report.Findings);
        Assert.Empty(report.NotChecked);
    }

    [Fact]
    public async Task A_cancelled_dataset_overlaps_nothing()
    {
        var set = new ConformantExchangeSet();
        set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST2.000", "S-101", "newDataset", 1, 0, "2026-11-02");
        set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST2.001", "S-101", "cancellation", 1, 1, "2026-11-03");

        Assert.Empty((await RunAsync(set)).Findings);
    }

    // ── 98_5001, 98_5002 ────────────────────────────────────────────────

    [Fact]
    public async Task A_dataset_that_refers_to_another_products_support_file_is_reported()
    {
        var set = new ConformantExchangeSet();
        var facts = new Dictionary<string, ExchangeSetDatasetFacts> { [Grid] = new() { FileReferences = ["101ZZ00NOTE1.TXT"] } };

        var finding = Assert.Single((await RunAsync(set, facts: facts)).Findings);

        Assert.Equal(("S158-98-98_5001", "102ZZ00TEST2.h5"), (finding.RuleId, finding.DatasetId));
        Assert.Equal("101ZZ00NOTE1.TXT", Assert.Single(finding.RelatedDatasets).DatasetId);
    }

    [Fact]
    public async Task A_support_file_shared_by_two_editions_is_reported()
    {
        var set = new ConformantExchangeSet();
        var other = set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST2.000", "S-101", "newDataset", 1, 0, "2026-11-02");
        Polygon(other, "60 1 60 2 61 2 61 1 60 1");
        other.Element(Xc + "productSpecification")?.Element(Xc + "version")?.SetValue("2.0.0");
        set.Record(Note).Add(E("supportedResource", "S-101/DATASET_FILES/101ZZ00TEST2.000"));

        var finding = Assert.Single((await RunAsync(set)).Findings);

        Assert.Equal(("S158-98-98_5001", "101ZZ00NOTE1.TXT"), (finding.RuleId, finding.DatasetId));
        Assert.Equal(2, finding.RelatedDatasets.Count);
    }

    [Fact]
    public async Task Support_for_two_products_is_left_to_S158_100()
    {
        var set = new ConformantExchangeSet();
        set.Record(Note).Add(E("supportedResource", Grid));

        Assert.Empty((await RunAsync(set)).Findings);
    }

    [Theory]
    [InlineData("TXT_UTF-8", 0)]
    [InlineData("JPEG2000", 0)]
    [InlineData("TIFF", 0)]
    [InlineData("HTML", 1)]
    [InlineData("PDF/AorUA", 1)]
    public async Task Dataset_support_files_have_three_formats(string format, int findings)
    {
        var set = new ConformantExchangeSet();
        set.Record(Note).Element(Xc + "dataType")?.SetValue(format);

        var report = await RunAsync(set);

        Assert.Equal(findings, report.Findings.Count);
        Assert.All(report.Findings, f => Assert.Equal(("S158-98-98_5002", "101ZZ00NOTE1.TXT"), (f.RuleId, f.DatasetId)));
    }

    // ── 98_6001, 98_6002 ────────────────────────────────────────────────

    [Theory]
    [InlineData("CN=urn:mrn:iho:00AA:01810, S=DATA_PRODUCER")]
    [InlineData("CN=urn:mrn:iho:GB:540, S=Data server")]
    [InlineData("CN=ZZ00 Synthetic Office, S=SCHEME_ADMINISTRATOR")]
    [InlineData("CN=Synthetic Office, S=DATA_PRODUCER", "98_6001")]
    [InlineData("CN=urn:mrn:iho:office, S=DATA_PRODUCER", "98_6001")]
    [InlineData("CN=ZZ00, S=Some-State", "98_6002")]
    [InlineData("CN=ZZ00", "98_6002")]
    [InlineData("O=Synthetic Office", "98_6001", "98_6002")]
    public async Task The_certificate_names_a_producer_and_a_role(string subject, params string[] checks)
    {
        using var scheme = new TestSigningScheme(subject: subject);
        var set = new ConformantExchangeSet(scheme);

        // The certificate that signs the catalogue, and without a verification
        // the one in the catalogue.
        foreach (var (verify, file) in new[] { (true, "CATALOG.SIGN"), (false, "CATALOG.XML") })
        {
            var findings = (await RunAsync(set, verify)).Findings;

            Assert.Equal(checks.Select(c => "S158-98-" + c), findings.Select(f => f.RuleId));
            Assert.All(findings, f => Assert.Equal(file, f.DatasetId));
        }
    }

    [Fact]
    public async Task Without_a_certificate_the_names_are_not_checked()
    {
        var set = new ConformantExchangeSet();
        set.Catalogue.Descendants(Se + "certificate").Remove();

        var report = await RunAsync(set);

        Assert.Empty(report.Findings);
        Assert.Equal(["S158-98-98_6001", "S158-98-98_6002"], report.NotChecked.Select(n => n.RuleId));
    }

    private static void Scales(XElement record, int? minimum = null, int? maximum = null)
    {
        var coverage = record.Element(Xc + "dataCoverage") ?? throw new InvalidOperationException("No data coverage.");
        if (maximum is not null) coverage.Add(E("maximumDisplayScale", maximum.Value.ToString(CultureInfo.InvariantCulture)));
        if (minimum is not null) coverage.Add(E("minimumDisplayScale", minimum.Value.ToString(CultureInfo.InvariantCulture)));
    }

    private static void Polygon(XElement record, string positions)
        => record.Descendants().Single(e => e.Name.LocalName == "posList").SetValue(positions);

    private static void Period(XElement record, string? begin, string? end)
    {
        if (begin is not null && end is not null)
            record.Add(new XElement(Xc + "temporalExtent", E("timeInstantBegin", begin), E("timeInstantEnd", end)));
    }

    private static async Task<ValidationReport> RunAsync(
        ConformantExchangeSet set, bool verify = false, Dictionary<string, ExchangeSetDatasetFacts>? facts = null)
    {
        set.Seal();
        using var source = new InMemoryAssetSource();
        foreach (var (path, content) in set.Files)
            source.AddFile(path, content);

        var token = TestContext.Current.CancellationToken;
        ExchangeSetVerificationResult? verification = null;
        if (verify)
        {
            using var stream = new MemoryStream(set.Files["CATALOG.XML"]);
            verification = await new ExchangeSetVerifier().VerifyAsync(
                source, ExchangeCatalogueReader.Read(stream), new TrustAnchorOptions { AllowUntrustedCertificates = true }, token);
        }

        var view = await ExchangeSetValidationView.ReadAsync(source, options: new ExchangeSetValidationOptions
        {
            Verification = verification,
            DatasetFacts = facts ?? [],
        }, cancellationToken: token);
        return S158Part98ExchangeSetRules.Default.Run(view);
    }
}
