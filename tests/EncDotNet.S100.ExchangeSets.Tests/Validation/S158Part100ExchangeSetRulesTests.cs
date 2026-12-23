using System.Xml.Linq;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Testing;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Testing.ConformantExchangeSet;

namespace EncDotNet.S100.ExchangeSets.Tests.Validation;

/// <summary>
/// A synthetic fixture per IHO S-158:100 Ed 1.0.0 check in
/// <see cref="S158Part100ExchangeSetRules"/>: a conformant, signed exchange set
/// of two products (<see cref="ConformantExchangeSet"/>) with one fault.
/// </summary>
public sealed class S158Part100ExchangeSetRulesTests
{
    private static readonly XNamespace Gml = "http://www.opengis.net/gml/3.2";

    /// <summary>The faults, by the check each breaks. Every implemented check has one.</summary>
    private static readonly (string CheckId, Action<Case> Break)[] Faults =
    [
        ("100_0258", c => c.TrustAnotherRoot = true),
        ("100_0259", c => c.SignWith(new TestSigningScheme(-20, -10))),
        ("100_0260", c => c.Set.Catalogue.Descendants(Se + "certificate").Remove()),
        ("100_0261", c => Set(c, Base, "digitalSignatureReference", "DSA")),
        ("100_0262", c => Set(c, Grid, "compressionFlag", "true")),
        ("100_0263", c => c.Set.Files["PERMIT.XML"] = "<Permit/>"u8.ToArray()),
        ("100_0266", c => Signature(c, Base).SetAttributeValue("id", (string?)Signature(c, Grid).Attribute("id"))),
        ("100_0266", c => Signature(c, Base).Attribute("id")?.Remove()),
        ("100_0267", c => c.Set.Record(Base).Add(E("datasetID", CryptographicHash.MrnPrefix + "sha256:" + new string('0', 64)))),
        ("100_0267", c => Set(c, Note, "supportedResource", CryptographicHash.MrnPrefix + "sha256:" + new string('0', 64))),
        ("100_0267", c => Set(c, Note, "supportedResource", "urn:mrn:iho:s100:dsig:AAAA")),
        ("100_0268", c => c.Remove = "CATALOG.SIGN"),
        ("100_0269", c => c.RootFolderName = "DATA"),
        ("100_0269", c => c.RootFolderName = string.Empty),
        ("100_0270", c => c.Set.Move(Grid, "S-1O2/DATASET_FILES/102ZZ00TEST2.h5")),
        ("100_0271", c => c.Set.Move(Grid, "S-102/102ZZ00TEST2.h5")),
        ("100_0272", c => c.Set.Move(Metadata, "S-102/MD_102ZZ00TEST2.XML")),
        ("100_0273", c => c.Set.Move(Metadata, "S-102/SUPPORT_FILES/MD_102ZZ00OTHER.XML")),
        ("100_0273", c => c.Set.Move(Metadata, "S-102/SUPPORT_FILES/102ZZ00TEST2.XML")),
        ("100_0274", c => c.CatalogueName = "CATALOGUE.XML"),
        ("100_0275", c => Signature(c, Note).Parent?.Remove()),
        ("100_0277", c => c.Set.Files[Grid] = "changed"u8.ToArray()),
        ("100_0277", c => c.AfterSeal = set => set.Files["CATALOG.XML"] = [.. set.Files["CATALOG.XML"], (byte)'\n']),
        ("100_0278", c => Set(c, Note, "dataType", "DOCX")),
        ("100_0279", c =>
        {
            c.Set.Record(Note).Element(Xc + "supportedResource")?.Remove();
            foreach (var path in new[] { Base, Update, Grid }) c.Facts[path] = new ExchangeSetDatasetFacts();
        }),
        ("100_0280", c => c.Set.Move(Note, "S-101/NOTES/101ZZ00NOTE1.TXT")),
        ("100_0283", c => c.Set.AddDataset("S-102/DATASET_FILES/B/102ZZ00TEST2.h5", "S-102", "newDataset", 1, 0, "2026-11-01")),
        ("100_0284", c => c.Set.AddDataset("S-411/DATASET_FILES/ice.h5", "S-411", "newDataset", 1, 0, "2026-11-01")),
        ("100_0286", c => c.Set.Record(Note).Add(E("supportedResource", Grid))),
        ("100_0287", c => c.Set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST1.003", "S-101", "update", 1, 3, "2026-11-20")),
        ("100_0288", c => Set(c, Grid, "purpose", "reissue")),
        ("100_0289", c => Set(c, Update, "issueDate", "2026-10-01")),
        ("100_0292", c =>
        {
            c.Set.AddDataset(Grid, "S-102", "cancellation", 1, 0, "2026-11-20");
            c.Set.Catalogue.Descendants(Xc + "purpose").Last(p => p.Value == "cancellation").Parent?.Element(Xc + "updateNumber")?.Remove();
        }),
        ("100_0293", c => { c.Set.Move(Update, "S-101/DATASET_FILES/101ZZ00TEST1.002"); Set(c, "S-101/DATASET_FILES/101ZZ00TEST1.002", "updateNumber", "2"); }),
        ("100_0294", c => Ring(c).SetValue("50 1 51 2 50 2 51 1 50 1")),
        ("100_0295", c => c.Set.Record(Base).Add(new XElement(Xc + "metadataPointOfContact", Individual("contactInfo")))),
        ("100_0297", c => c.Set.Record(Base).Descendants().First(e => e.Name.LocalName == "CI_Organisation").Elements().First(e => e.Name.LocalName == "name").Remove()),
        ("100_0298", c => c.Set.Record(Base).Add(new XElement(Xc + "metadataPointOfContact", Individual("name")))),
        ("100_0300", c => c.Set.Record(Base).Element(Xc + "copyright")?.Remove()),
        ("100_0300", c => Set(c, Base, "copyright", "maybe")),
        ("100_0300", c => c.Set.Record(Base).Add(E("copyright", "true"))),
        ("100_0300", c => c.Set.Record(Base).Add(E("resourceHash", "x"))),
        ("100_0300", c => Set(c, Base, "purpose", "revision")),
        ("100_0300", c => c.Set.Catalogue.Element(Xc + "identifier")?.Element(Xc + "dateTime")?.SetValue("yesterday")),
        ("100_0301", c => c.Remove = Note),
        ("100_0302", c => c.Facts[Base] = new ExchangeSetDatasetFacts { FileReferences = ["101ZZ00NOTE1.TXT", "101ZZ00OTHER.TXT"] }),
        ("100_0303", c => c.Set.Move(Grid, "S-102/DATASET_FILES/depths.h5")),
        ("100_0304", c => c.Set.Move(Note, "S-101/SUPPORT_FILES/note.TXT")),
        ("100_0305", c => c.Set.Record(Base).Add(new XElement(Xc + "defaultLocale", Locale("en1", "ger")))),
        ("100_0306", c => c.Set.Record(Base).Add(new XElement(Xc + "defaultLocale", Locale("en")))),
        ("100_0307", c => Maintained(c, "PT6.S")),
        ("100_0308", c => Maintained(c, "P")),
        ("100_0308", c => Maintained(c, "PT")),
        ("100_0308", c => Maintained(c, "PY")),
        ("100_0309", c => Maintained(c, "P6H")),
        ("100_0309", c => Maintained(c, "P1DT")),
        ("100_0310", c => Maintained(c, "6H")),
        ("100_0311", c => Maintained(c, "P0D")),
        ("100_0311", c => Maintained(c, "-P1D")),
        ("100_0312", c => c.Set.Record(Base).Add(Maintenance("PT6H"))),
        ("100_0313", c => { Set(c, Grid, "dataProtection", "true"); c.Set.Record(Grid).Add(E("protectionScheme", "other")); }),
        ("100_0314", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { BoundingBox = Box(50, 1, 52, 2) }),
        ("100_0315", c => { Extent(c, "2026-11-01T00:00:00Z", "2026-11-02T00:00:00Z"); c.Facts[Grid] = new ExchangeSetDatasetFacts { TemporalEnd = At("2026-11-03T00:00:00Z") }; }),
        ("100_0316", c => Extent(c, "2026-11-02T00:00:00Z", "2026-11-01T00:00:00Z")),
        ("100_0317", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { IssueDate = new DateOnly(2026, 11, 2) }),
        ("100_0317", c => { c.Set.Record(Grid).Add(E("issueTime", "12:00:00Z")); c.Facts[Grid] = new ExchangeSetDatasetFacts { IssueTime = new TimeOnly(13, 0) }; }),
        ("100_0318", c => { var polygon = Polygon(c); polygon.AddAfterSelf(new XElement(polygon)); }),
        ("100_0318", c => Polygon(c).Element(Gml + "exterior")?.Remove()),
        ("100_0319", c => Polygon(c).SetAttributeValue("srsName", "EPSG:4326")),
        ("100_0320", c => Ring(c).SetValue("50 1 50 2 51 2 51 1")),
        ("100_0320", c => Ring(c).SetValue("50 1 50 2 50 1")),
        ("100_0321", c => Polygon(c).Add(new XElement(Gml + "interior", new XElement(Gml + "LinearRing", new XElement(Gml + "posList", "50.2 1.2 50.4 1.2 50.4 1.4 50.2 1.4"))))),
        ("100_0322", c => Polygon(c).Attribute(Gml + "id")?.Remove()),
        ("100_0322", c => Polygon(c).SetAttributeValue(Gml + "id", "1 a")),
        ("100_0323", c => { c.Set.Record(Grid).Element(Xc + "dataCoverage")?.Add(E("approximateGridResolution", "50")); c.Facts[Grid] = new ExchangeSetDatasetFacts { MinimumGridSpacing = 4, MaximumGridSpacing = 5 }; }),
        ("100_0324", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { ProductIdentifier = "S-111" }),
        ("100_0324", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { ProductEdition = "2.1.0" }),
        ("100_0324", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { EditionNumber = 2 }),
        ("100_0324", c => c.Facts[Grid] = new ExchangeSetDatasetFacts { FileName = "102ZZ00OTHER.h5" }),
    ];

    public static TheoryData<int, string> FaultCases => [.. Faults.Select((f, i) => (i, f.CheckId))];

    [Theory]
    [MemberData(nameof(FaultCases))]
    public async Task A_fault_is_reported_once_per_file_by_its_check_alone(int index, string checkId)
    {
        // Verifying certificates is slow on macOS, so only the checks that
        // depend on it, up to 100_0277 and the missing file, do it.
        using var test = new Case { Verify = string.CompareOrdinal(checkId, "100_0277") <= 0 || checkId == "100_0301" };
        Faults[index].Break(test);

        var report = await test.RunAsync();

        Assert.NotEmpty(report.Findings);
        Assert.All(report.Findings, finding =>
        {
            Assert.Equal("S158-100-" + checkId, finding.RuleId);
            Assert.Equal(S158Part100Checks.Get(checkId).Severity, finding.Severity);
            Assert.False(string.IsNullOrEmpty(finding.DatasetId));
        });
        Assert.Equal(report.Findings.Count, report.Findings.Select(f => f.DatasetId).Distinct().Count());
    }

    [Fact]
    public void Every_rule_has_a_fault()
        => Assert.Equal(
            S158Part100ExchangeSetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).Order(),
            Faults.Select(f => f.CheckId).Distinct().Order());

    [Fact]
    public async Task A_conformant_set_of_two_products_has_no_findings()
    {
        using var test = new Case();
        test.Facts[Base] = new ExchangeSetDatasetFacts
        {
            ProductIdentifier = "S-101",
            ProductEdition = "3.0",
            FileName = "101ZZ00TEST1.000",
            EditionNumber = 1,
            IssueDate = new DateOnly(2026, 11, 1),
            FileReferences = ["101ZZ00NOTE1.TXT"],
        };
        test.Facts[Grid] = new ExchangeSetDatasetFacts
        {
            ProductIdentifier = "S-102",
            FileName = "102ZZ00TEST2",
            BoundingBox = Box(50.00001, 1, 51, 2),
            MinimumGridSpacing = 4,
            MaximumGridSpacing = 5,
        };
        test.Set.Record(Grid).Element(Xc + "dataCoverage")?.Add(E("approximateGridResolution", "4.2"));
        test.Set.Record(Grid).Add(E("issueTime", "06:00:00Z"), Maintenance("PT6H"));

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task Without_a_verification_the_other_checks_still_run()
    {
        using var test = new Case { Verify = false };
        Set(test, Note, "dataType", "DOCX");

        Assert.Equal("S158-100-100_0278", Assert.Single((await test.RunAsync()).Findings).RuleId);
    }

    [Fact]
    public async Task An_untrusted_signer_is_not_reported_when_no_root_was_given()
    {
        using var test = new Case { TrustNoRoot = true };

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task A_catalogue_that_is_not_xml_is_reported()
    {
        using var source = new InMemoryAssetSource();
        source.AddFile("CATALOG.XML", "<S100_ExchangeCatalogue"u8.ToArray());
        source.AddFile("CATALOG.SIGN", []);

        var view = await ExchangeSetValidationView.ReadAsync(source, cancellationToken: TestContext.Current.CancellationToken);
        var finding = Assert.Single(S158Part100ExchangeSetRules.Default.Run(view).Findings);

        Assert.NotNull(view.ReadError);
        Assert.Equal(("S158-100-100_0300", "CATALOG.XML"), (finding.RuleId, finding.DatasetId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task A_cancellation_file_ends_the_edition_it_cancels(int edition)
    {
        using var test = new Case();
        test.Set.AddDataset("S-101/DATASET_FILES/101ZZ00TEST1.002", "S-101", "cancellation", edition, 2, "2026-12-01");

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task A_reissue_starts_its_updates_after_the_last_one_applied()
    {
        using var test = new Case();
        Set(test, Base, "purpose", "reissue");
        Set(test, Base, "updateNumber", "4");
        test.Set.Move(Update, "S-101/DATASET_FILES/101ZZ00TEST1.005");
        Set(test, "S-101/DATASET_FILES/101ZZ00TEST1.005", "updateNumber", "5");

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task A_deflated_zip_is_compressed_as_required()
    {
        using var test = new Case { Verify = false };
        Set(test, Grid, "compressionFlag", "true");
        test.Set.Files[Grid] = [.. "PK\u0003\u0004"u8, 20, 0, 0, 0, 8, 0, 0, 0];

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task An_unreferenced_support_file_is_not_reported_when_a_dataset_was_not_read()
    {
        using var test = new Case { Verify = false };
        test.Set.Record(Note).Element(Xc + "supportedResource")?.Remove();
        test.Facts[Base] = new ExchangeSetDatasetFacts();

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public async Task A_support_file_may_name_its_dataset_by_hash()
    {
        using var test = new Case();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(test.Set.Files[Base]));
        Set(test, Note, "supportedResource", CryptographicHash.MrnPrefix + "sha256:" + hash.ToLowerInvariant());

        Assert.Empty((await test.RunAsync()).Findings);
    }

    [Fact]
    public void Every_check_is_implemented_covered_or_listed_with_a_reason()
    {
        var scope = S158Part100Checks.ForParts("15", "17").Select(c => c.CheckId).ToList();
        var implemented = S158Part100ExchangeSetRules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>().ToList();

        Assert.Equal(69, scope.Count);
        Assert.Equal(scope.Order(), implemented.Concat(S158Part100ExchangeSetRules.CoveredBy.Keys).Concat(S158Part100ExchangeSetRules.NotImplemented.Keys).Order());
        Assert.All(S158Part100ExchangeSetRules.CoveredBy.Values, id => Assert.Contains(id, implemented));
        Assert.All(S158Part100ExchangeSetRules.NotImplemented.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    [Fact]
    public void Coverage_counts_the_checks_by_class()
    {
        var coverage = S158Part100ExchangeSetRules.CheckCoverage;

        Assert.Equal((59, 69), (coverage.Implemented, coverage.Total));
        Assert.Equal(S158Part100ExchangeSetRules.NotImplemented.Keys.Order(), coverage.NotImplemented.Order());
        var critical = Assert.Single(coverage.Classes, c => c.Severity == ValidationSeverity.Critical);
        Assert.Equal((17, 19), (critical.Implemented, critical.Total));
    }

    [Fact]
    public async Task A_fault_the_S101_checks_report_on_the_same_file_is_not_repeated()
    {
        using var test = new Case();
        Set(test, Update, "issueDate", "2026-10-01");
        Set(test, Grid, "purpose", "reissue");
        var report = await test.RunAsync();
        Assert.Equal(2, report.Findings.Count);

        ValidationReport OnFile(string file) => new(
            [new ValidationFinding { RuleId = "S158-101-101_2005", Severity = ValidationSeverity.Error, Message = "Earlier than the base.", DatasetId = file }], 1, 1);

        Assert.Same(report, S158Part100ExchangeSetRules.WithoutRepeats(report, OnFile("101ZZ00OTHER.001")));
        var kept = S158Part100ExchangeSetRules.WithoutRepeats(report, OnFile("101ZZ00TEST1.001"));
        Assert.Equal("S158-100-100_0288", Assert.Single(kept.Findings).RuleId);
        Assert.Equal((report.RulesEvaluated, 1), (kept.RulesEvaluated, kept.RulesWithFindings));
        Assert.All(kept.Rules, r => Assert.Equal("S158-100-100_0288", r.RuleId));
    }

    private static void Set(Case test, string path, string element, string value)
        => (test.Set.Record(path).Element(Xc + element) ?? throw new InvalidOperationException(element)).SetValue(value);

    private static XElement Signature(Case test, string path) => test.Set.Record(path).Descendants(Se + "S100_SE_SignatureOnData").Single();

    private static XElement Polygon(Case test) => test.Set.Record(Grid).Descendants(Gml + "Polygon").Single();

    private static XElement Ring(Case test) => Polygon(test).Descendants(Gml + "posList").Single();

    // With an issue time, so 100_0312 has nothing to say.
    private static void Maintained(Case test, string duration)
        => test.Set.Record(Grid).Add(E("issueTime", "06:00:00Z"), Maintenance(duration));

    private static void Extent(Case test, string begin, string end)
        => test.Set.Record(Grid).Add(new XElement(Xc + "temporalExtent", E("timeInstantBegin", begin), E("timeInstantEnd", end)));

    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static BoundingBox Box(double south, double west, double north, double east)
        => new() { SouthBoundLatitude = south, WestBoundLongitude = west, NorthBoundLatitude = north, EastBoundLongitude = east };

    private sealed class Case : IDisposable
    {
        private TestSigningScheme? _scheme;

        public ConformantExchangeSet Set { get; private set; } = new();

        /// <summary>Starts again with an exchange set signed by <paramref name="scheme"/>, which this disposes.</summary>
        public void SignWith(TestSigningScheme scheme)
        {
            _scheme = scheme;
            Set = new ConformantExchangeSet(scheme);
        }

        public Dictionary<string, ExchangeSetDatasetFacts> Facts { get; } = [];

        public string? RootFolderName { get; set; } = "S100_ROOT";

        public string CatalogueName { get; set; } = "CATALOG.XML";

        public bool Verify { get; init; } = true;

        public bool TrustNoRoot { get; init; }

        public bool TrustAnotherRoot { get; set; }

        /// <summary>A file to leave out of the finished exchange set.</summary>
        public string? Remove { get; set; }

        public Action<ConformantExchangeSet>? AfterSeal { get; set; }

        public async Task<ValidationReport> RunAsync()
        {
            Set.Seal(CatalogueName);
            AfterSeal?.Invoke(Set);
            using var source = new InMemoryAssetSource();
            foreach (var (path, content) in Set.Files.Where(f => f.Key != Remove))
                source.AddFile(path, content);

            using var other = TrustAnotherRoot ? new TestSigningScheme() : null;
            var token = TestContext.Current.CancellationToken;
            ExchangeSetVerificationResult? verification = null;
            if (Verify)
            {
                try
                {
                    using var stream = new MemoryStream(Set.Files[CatalogueName]);
                    verification = await new ExchangeSetVerifier().VerifyAsync(source, ExchangeCatalogueReader.Read(stream), new TrustAnchorOptions
                    {
                        TrustedRoots = TrustNoRoot ? [] : [(other ?? _scheme ?? TestSigningScheme.Shared).Root],
                        AllowUntrustedCertificates = true,
                    }, token);
                }
                catch (Exception ex) when (ex is FormatException or System.Xml.XmlException)
                {
                    // As in s100 validate, a catalogue that can't be read isn't verified.
                }
            }

            var view = await ExchangeSetValidationView.ReadAsync(source, CatalogueName, new ExchangeSetValidationOptions
            {
                RootFolderName = RootFolderName,
                Verification = verification,
                HasTrustedRoots = !TrustNoRoot,
                DatasetFacts = Facts,
            }, token);
            return S158Part100ExchangeSetRules.Default.Run(view);
        }

        public void Dispose() => _scheme?.Dispose();
    }
}
