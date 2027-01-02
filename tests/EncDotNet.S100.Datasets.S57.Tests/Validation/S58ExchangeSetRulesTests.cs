using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using EncDotNet.S57.ExchangeSets;

namespace EncDotNet.S100.Datasets.S57.Tests.Validation;

/// <summary>
/// The S-58 §3.3 exchange-set checks on small synthetic exchange sets: a
/// conformant base cell (<see cref="S58TestCell.Conformant"/>) with an
/// optional update, catalogued in memory or written to a temporary
/// <c>ENC_ROOT</c>, then broken in one place per test.
/// </summary>
public sealed class S58ExchangeSetRulesTests
{
    private const string BaseName = "AA5TEST1.000";
    private const string UpdateName = "AA5TEST1.001";

    // ── Conformant ──────────────────────────────────────────────────────

    [Fact]
    public void A_conformant_exchange_set_has_no_findings()
    {
        var set = Set(Base(), Update());

        Assert.Empty(S58Rules.ExchangeSetRules.Run(set).Findings);
    }

    [Fact]
    public void A_conformant_exchange_set_on_disk_has_no_findings()
    {
        using var temp = new TempDirectory();
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, S58ExchangeSet.RootDirectoryName)).FullName;
        var cell = S58TestCell.Conformant().Build();
        cell = cell with
        {
            VectorRecords = [.. cell.VectorRecords.Select(v => v with { UpdateInstruction = S57UpdateInstruction.Insert, RecordVersion = 1 })],
            FeatureRecords = [.. cell.FeatureRecords.Select(f => f with { UpdateInstruction = S57UpdateInstruction.Insert })],
        };
        var bytes = S57DocumentWriter.Write(cell);
        File.WriteAllBytes(Path.Combine(root, BaseName), bytes);
        var readme = "Synthetic exchange set."u8.ToArray();
        File.WriteAllBytes(Path.Combine(root, "README.TXT"), readme);
        S57CatalogWriter.WriteToFile(Path.Combine(root, S58ExchangeSet.CatalogueFileName), new S57Catalog
        {
            Entries =
            [
                new S57CatalogEntry { RecordName = "CD", RecordId = 1, FileName = S58ExchangeSet.CatalogueFileName, Volume = "V01X01", Implementation = "ASC" },
                BaseEntry(2, S57CatalogWriter.ComputeCrc(bytes)),
                new S57CatalogEntry { RecordName = "CD", RecordId = 3, FileName = "README.TXT", Volume = "V01X01", Implementation = "TXT", CrcChecksum = S57CatalogWriter.ComputeCrc(readme) },
            ],
        });

        var set = S58ExchangeSet.Open(temp.Path);

        Assert.Equal(S58ExchangeSet.RootDirectoryName, set.DirectoryName);
        Assert.Empty(set.CatalogueFormatProblems);
        Assert.Equal(["0000", "0001", "CATD"], set.CatalogueFieldTags.Order(StringComparer.Ordinal));
        Assert.Empty(S58Rules.ExchangeSetRules.Run(set).Findings);
    }

    [Fact]
    public void Each_rule_cites_its_s58_check()
    {
        foreach (var rule in S58Rules.ExchangeSetRules.Rules)
        {
            Assert.NotNull(rule.SourceCheck);
            Assert.Equal("S-58", rule.SourceCheck.Standard);
            Assert.Equal($"S58-{rule.SourceCheck.CheckId}", rule.RuleId);
        }
    }

    // ── Updates ─────────────────────────────────────────────────────────

    [Fact]
    public void Update_with_another_lexical_level_is_1006()
    {
        var update = WithDsid(Update(), d => d with { AttfLexicalLevel = 2 });

        AssertFinding("S58-1006", Set(Base(), update), UpdateName);
    }

    [Fact]
    public void Update_from_another_agency_is_1008()
    {
        var update = WithDsid(Update(), d => d with { ProducingAgency = 999 });

        AssertFinding("S58-1008", Set(Base(), update), UpdateName);
    }

    [Fact]
    public void Update_inserting_a_feature_of_an_unknown_agency_is_1008()
    {
        var feature = Inserted(S58TestCell.Feature(100, 900, S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2,
            [S58TestCell.Ptr(21, S58TestCell.Rcnm110, orientation: 255)], [S58TestCell.Attr("CATLMK", "17")], agency: 77));

        AssertFinding("S58-1008", Set(Base(), Update(features: [feature])), UpdateName);
    }

    [Fact]
    public void Modify_with_another_foid_is_1010()
    {
        var cell = Base();
        var landmark = cell.FeatureRecords.Single(f => f.ObjectCode == S57ObjectCode.LNDMRK);
        var modified = S58TestCell.Feature(landmark.RecordName.RecordId, 4242, S57ObjectCode.LNDMRK, S57GeometricPrimitive.Point, 2,
            landmark.SpatialPointers, [S58TestCell.Attr("CATLMK", "17")]) with
        { UpdateInstruction = S57UpdateInstruction.Modify, RecordVersion = 2 };

        AssertFinding("S58-1010", Set(cell, Update(features: [modified])), UpdateName);
    }

    [Fact]
    public void Update_that_leaves_spatial_pointers_unchanged_is_94()
    {
        var cell = Base();
        var landmark = cell.FeatureRecords.Single(f => f.ObjectCode == S57ObjectCode.LNDMRK);
        var modified = landmark with
        {
            UpdateInstruction = S57UpdateInstruction.Modify,
            RecordVersion = 2,
            Attributes = [],
            NationalAttributes = [],
            SpatialPointerControl = new S57FieldUpdateControl { UpdateInstruction = S57UpdateInstruction.Modify, Index = 1, Count = 1 },
        };

        AssertFinding("S58-94", Set(cell, Update(features: [modified])), UpdateName);
    }

    [Fact]
    public void Cell_file_over_5_MB_is_502()
    {
        var set = Set(Base());
        var large = new S58ExchangeSetFile(BaseName, set.Files[0].Entry, Base(), new byte[(5 * 1024 * 1024) + 1]);
        set = new S58ExchangeSet
        {
            DirectoryName = set.DirectoryName,
            HasCatalogueFile = true,
            Catalogue = set.Catalogue,
            CatalogueFieldTags = set.CatalogueFieldTags,
            Files = [large],
        };

        AssertFinding("S58-502", set, BaseName);
    }

    [Fact]
    public void Update_number_that_isnt_the_extension_is_1021a()
    {
        var update = WithDsid(Update(), d => d with { UpdateNumber = "2" });

        AssertFinding("S58-1021a", Set(Base(), update), UpdateName);
    }

    [Fact]
    public void A_reissued_base_cell_keeps_its_update_number()
    {
        var cell = WithDsid(Base(), d => d with { UpdateNumber = "3" });

        Assert.DoesNotContain(S58Rules.ExchangeSetRules.Run(Set(cell)).Findings, f => f.RuleId == "S58-1021a");
    }

    [Fact]
    public void Catalogue_limits_of_an_update_that_differ_from_the_base_cells_are_1024b()
    {
        var set = Set(Base(), Update(), updateEntry: e => e with { EasternmostLongitude = 1.0 });

        AssertFinding("S58-1024b", set, UpdateName);
    }

    [Fact]
    public void Update_that_extends_the_coverage_is_1024b_and_1024c()
    {
        // A second coverage square, 100 000 units (0.01°) east: far more than
        // 0.25 mm at 1:50 000 (12.5 m).
        var vectors = new[]
        {
            S58TestCell.Node(201, 100_000, 0), S58TestCell.Node(202, 100_000, 100), S58TestCell.Node(203, 100_100, 100), S58TestCell.Node(204, 100_100, 0),
            S58TestCell.Edge(211, 201, 202), S58TestCell.Edge(212, 202, 203), S58TestCell.Edge(213, 203, 204), S58TestCell.Edge(214, 204, 201),
        }.Select(v => v with { UpdateInstruction = S57UpdateInstruction.Insert });
        var coverage = Inserted(S58TestCell.Feature(200, 9000, S57ObjectCode.M_COVR, S57GeometricPrimitive.Area, 2,
            [S58TestCell.Ptr(211, usage: 1), S58TestCell.Ptr(212, usage: 1), S58TestCell.Ptr(213, usage: 1), S58TestCell.Ptr(214, usage: 1)],
            [(S58TestCell.Catcov, "1")]));

        var findings = S58Rules.ExchangeSetRules.Run(Set(Base(), Update(features: [coverage], vectors: vectors))).Findings;

        Assert.Contains(findings, f => f.RuleId == "S58-1024b" && f.DatasetId == UpdateName);
        Assert.Contains(findings, f => f.RuleId == "S58-1024c" && f.DatasetId == UpdateName && f.Severity == ValidationSeverity.Error);
    }

    // ── Catalogue and files ─────────────────────────────────────────────

    [Fact]
    public void Missing_catalogue_is_1012()
    {
        var set = new S58ExchangeSet
        {
            DirectoryName = S58ExchangeSet.RootDirectoryName,
            Files = [new S58ExchangeSetFile(BaseName, entry: null, Base())],
        };

        AssertFinding("S58-1012", set, S58ExchangeSet.RootDirectoryName);
    }

    [Fact]
    public void Catalogue_field_other_than_the_catalogues_is_1009()
    {
        var set = Set(Base());
        set = new S58ExchangeSet
        {
            DirectoryName = set.DirectoryName,
            HasCatalogueFile = true,
            Catalogue = set.Catalogue,
            CatalogueFieldTags = ["0000", "0001", "CATD", "DSID"],
            Files = set.Files,
        };

        var finding = AssertFinding("S58-1009", set, S58ExchangeSet.CatalogueFileName);
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
    }

    [Fact]
    public void Text_file_that_isnt_in_the_exchange_set_is_1011()
    {
        var cell = WithLandmark(Base(), f => f with { Attributes = [.. f.Attributes, Value("TXTDSC", "AATEXT01.TXT")] });

        AssertFinding("S58-1011", Set(cell), BaseName);
    }

    [Fact]
    public void Text_file_in_the_exchange_set_is_not_1011()
    {
        var cell = WithLandmark(Base(), f => f with { Attributes = [.. f.Attributes, Value("TXTDSC", "AATEXT01.TXT")] });
        var text = new S58ExchangeSetFile("AATEXT01.TXT", Entry(9, "AATEXT01.TXT", "TXT"), () => "text"u8.ToArray());

        Assert.Empty(S58Rules.ExchangeSetRules.Run(Set(cell, extra: [text])).Findings);
    }

    [Fact]
    public void Same_file_in_txtdsc_and_ntxtds_is_1019()
    {
        var cell = WithLandmark(Base(), f => f with
        {
            Attributes = [.. f.Attributes, Value("TXTDSC", "AATEXT01.TXT")],
            NationalAttributes = [Value("NTXTDS", "AATEXT01.TXT")],
        });
        var text = new S58ExchangeSetFile("AATEXT01.TXT", Entry(9, "AATEXT01.TXT", "TXT"), () => "text"u8.ToArray());

        AssertFinding("S58-1019", Set(cell, extra: [text]), BaseName);
    }

    [Fact]
    public void Volume_name_not_VnnXnn_is_1013()
    {
        AssertFinding("S58-1013", Set(Base(), baseEntry: e => e with { Volume = "W01X01" }), S58ExchangeSet.CatalogueFileName);
    }

    [Fact]
    public void Catalogue_outside_ENC_ROOT_is_1014()
    {
        var set = Set(Base());
        set = new S58ExchangeSet
        {
            DirectoryName = "DATA",
            HasCatalogueFile = true,
            Catalogue = set.Catalogue,
            Files = set.Files,
            MisplacedFiles = ["AA5TEST1.001"],
        };

        var findings = S58Rules.ExchangeSetRules.Run(set).Findings.Where(f => f.RuleId == "S58-1014").ToList();
        Assert.Equal(2, findings.Count);
    }

    [Fact]
    public void Picture_file_not_named_xxxxxxxx_tif_is_1015()
    {
        var picture = new S58ExchangeSetFile("AABRIDGE.PNG", Entry(9, "AABRIDGE.PNG", "PNG"), () => [0x89, (byte)'P', (byte)'N', (byte)'G']);

        AssertFinding("S58-1015", Set(Base(), extra: [picture]), "AABRIDGE.PNG");
    }

    [Fact]
    public void Picture_file_that_isnt_a_tiff_is_1023()
    {
        var picture = new S58ExchangeSetFile("AABRIDGE.TIF", Entry(9, "AABRIDGE.TIF", "TIF"), () => [0x89, (byte)'P', (byte)'N', (byte)'G']);

        AssertFinding("S58-1023", Set(Base(), extra: [picture]), "AABRIDGE.TIF");
    }

    [Fact]
    public void Tiff_picture_file_is_not_1023()
    {
        var picture = new S58ExchangeSetFile("AABRIDGE.TIF", Entry(9, "AABRIDGE.TIF", "TIF"), () => [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0]);

        Assert.Empty(S58Rules.ExchangeSetRules.Run(Set(Base(), extra: [picture])).Findings);
    }

    [Fact]
    public void Crc_that_doesnt_match_is_1016()
    {
        var content = "text"u8.ToArray();
        var text = new S58ExchangeSetFile("AATEXT01.TXT", Entry(9, "AATEXT01.TXT", "TXT", crc: "DEADBEEF"), () => content);

        AssertFinding("S58-1016", Set(Base(), extra: [text]), "AATEXT01.TXT");
    }

    [Fact]
    public void Crc_without_leading_zeros_matches()
    {
        // 0x0000_0001 written without its leading zeros is still the same CRC.
        var content = FindContentWithLeadingZeroCrc();
        var crc = S57CatalogWriter.ComputeCrc(content).TrimStart('0');
        var text = new S58ExchangeSetFile("AATEXT01.TXT", Entry(9, "AATEXT01.TXT", "TXT", crc), () => content);

        Assert.DoesNotContain(S58Rules.ExchangeSetRules.Run(Set(Base(), extra: [text])).Findings, f => f.RuleId == "S58-1016");
    }

    [Fact]
    public void Malformed_catalogue_is_1017()
    {
        var bytes = S57CatalogWriter.Write(new S57Catalog
        {
            Entries = [new S57CatalogEntry { RecordName = "CD", RecordId = 1, FileName = S58ExchangeSet.CatalogueFileName, Volume = "V01X01", Implementation = "ASC" }],
        });
        var problems = new List<ValidationMessage>();
        S58ExchangeSet.CheckCatalogueEncoding(bytes, problems, []);
        Assert.Empty(problems);

        // One unit terminator too few in the CATD field (a subfield missing;
        // the IHO test cell AA500013 has one too many). The length is kept, so
        // the record still parses.
        var broken = (byte[])bytes.Clone();
        broken[Array.LastIndexOf(broken, (byte)0x1F)] = (byte)' ';
        S58ExchangeSet.CheckCatalogueEncoding(broken, problems, []);
        Assert.Contains(problems, p => p.Sentence.Contains("CATD", StringComparison.Ordinal));

        problems.Clear();
        S58ExchangeSet.CheckCatalogueEncoding("not a catalogue"u8.ToArray(), problems, []);
        Assert.NotEmpty(problems);

        var set = new S58ExchangeSet
        {
            DirectoryName = S58ExchangeSet.RootDirectoryName,
            HasCatalogueFile = true,
            CatalogueFormatProblems = [$"The catalogue can't be read: {"no file"}"],
            Files = [],
        };
        AssertFinding("S58-1017", set, S58ExchangeSet.CatalogueFileName);
    }

    [Fact]
    public void Dataset_implementation_other_than_BIN_is_1018()
    {
        var finding = AssertFinding("S58-1018", Set(Base(), baseEntry: e => e with { Implementation = "ASC" }), BaseName);
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Catalogue_limits_that_arent_the_coverage_are_1024a()
    {
        AssertFinding("S58-1024a", Set(Base(), baseEntry: e => e with { NorthernmostLatitude = 1.0 }), BaseName);
    }

    // ── ValidateExchangeSet ─────────────────────────────────────────────

    [Fact]
    public void ValidateExchangeSet_runs_the_cell_pack_on_each_applied_cell()
    {
        var cell = Base();
        cell = cell with { DataSetParameters = cell.DataSetParameters! with { CompilationScale = 0 } };

        var report = S58Rules.ValidateExchangeSet(Set(cell, Update()));

        Assert.Contains(report.Findings, f => f.RuleId == "S58-1549" && f.DatasetId == BaseName);
        Assert.True(report.RulesEvaluated > S58Rules.ExchangeSetRules.Rules.Count);
        Assert.Single(report.Rules, r => r.RuleId == "S58-1549");
    }

    [Fact]
    public void ValidateExchangeSet_runs_the_update_file_rules_on_each_update()
    {
        var update = WithDsid(Update(), d => d with { UpdateApplicationDate = "20261201" });

        var report = S58Rules.ValidateExchangeSet(Set(Base(), update));

        Assert.Contains(report.Findings, f => f.RuleId == "S58-1522b" && f.DatasetId == UpdateName);
    }

    [Fact]
    public void ValidateExchangeSet_reports_a_dataset_file_that_cant_be_read()
    {
        var set = Set(Base(), extra: [new S58ExchangeSetFile("AA5TEST2.000", Entry(9, "AA5TEST2.000", "BIN"), () => [1, 2, 3])]);

        var report = S58Rules.ValidateExchangeSet(set);

        Assert.Contains(report.Findings, f => f.RuleId == S58Rules.ReadFailureRuleId && f.DatasetId == "AA5TEST2.000");
    }

    // ── Builders ────────────────────────────────────────────────────────

    private static S57Document Base() => S58TestCell.Conformant().Build();

    /// <summary>Update 1 of the base cell, with the given records.</summary>
    private static S57Document Update(IEnumerable<S57FeatureRecord>? features = null, IEnumerable<S57VectorRecord>? vectors = null) => new()
    {
        DataSetIdentification = new S57DataSetIdentification
        {
            RecordName = new S57RecordName { RecordNameCode = 10, RecordId = 1 },
            DataSetName = UpdateName,
            ExchangePurpose = 2,
            EditionNumber = "1",
            UpdateNumber = "1",
            IssueDate = "20261202",
            UpdateApplicationDate = string.Empty,
            ApplicationProfile = 2,
            DataStructure = 2,
        },
        VectorRecords = [.. vectors ?? []],
        FeatureRecords = [.. features ?? []],
    };

    private static S57FeatureRecord Inserted(S57FeatureRecord feature)
        => feature with { UpdateInstruction = S57UpdateInstruction.Insert };

    private static S57Document WithDsid(S57Document document, Func<S57DataSetIdentification, S57DataSetIdentification> change)
        => document with { DataSetIdentification = change(document.DataSetIdentification!) };

    private static S57Document WithLandmark(S57Document document, Func<S57FeatureRecord, S57FeatureRecord> change)
        => document with { FeatureRecords = [.. document.FeatureRecords.Select(f => f.ObjectCode == S57ObjectCode.LNDMRK ? change(f) : f)] };

    private static S57AttributeValue Value(string acronym, string value)
        => new() { AttributeCode = (ushort)S57ObjectCatalogue.Iho.GetAttribute(acronym)!.Code, Value = value };

    // The conformant cell's M_COVR is the square 0–100 units at COMF 10^7.
    private static S57CatalogEntry BaseEntry(uint id, string crc = "") => new()
    {
        RecordName = "CD",
        RecordId = id,
        FileName = BaseName,
        Volume = "V01X01",
        Implementation = "BIN",
        SouthernmostLatitude = 0,
        WesternmostLongitude = 0,
        NorthernmostLatitude = 0.00001,
        EasternmostLongitude = 0.00001,
        CrcChecksum = crc,
    };

    private static S57CatalogEntry Entry(uint id, string name, string implementation, string crc = "") => new()
    {
        RecordName = "CD",
        RecordId = id,
        FileName = name,
        Volume = "V01X01",
        Implementation = implementation,
        CrcChecksum = crc,
    };

    /// <summary>
    /// An in-memory exchange set in <c>ENC_ROOT</c> with the base cell, an
    /// optional update and extra files, all catalogued.
    /// </summary>
    private static S58ExchangeSet Set(
        S57Document baseCell,
        S57Document? update = null,
        Func<S57CatalogEntry, S57CatalogEntry>? baseEntry = null,
        Func<S57CatalogEntry, S57CatalogEntry>? updateEntry = null,
        IReadOnlyList<S58ExchangeSetFile>? extra = null)
    {
        var files = new List<S58ExchangeSetFile>();
        var entries = new List<S57CatalogEntry>
        {
            new() { RecordName = "CD", RecordId = 1, FileName = S58ExchangeSet.CatalogueFileName, Volume = "V01X01", Implementation = "ASC" },
        };

        var entry = BaseEntry(2);
        entry = baseEntry?.Invoke(entry) ?? entry;
        entries.Add(entry);
        files.Add(new S58ExchangeSetFile(BaseName, entry, baseCell));

        if (update is not null)
        {
            var next = BaseEntry(3) with { FileName = UpdateName };
            next = updateEntry?.Invoke(next) ?? next;
            entries.Add(next);
            files.Add(new S58ExchangeSetFile(UpdateName, next, update));
        }

        foreach (var file in extra ?? [])
        {
            if (file.Entry is { } e) entries.Add(e);
            files.Add(file);
        }

        return new S58ExchangeSet
        {
            DirectoryName = S58ExchangeSet.RootDirectoryName,
            HasCatalogueFile = true,
            Catalogue = new S57Catalog { Entries = [.. entries] },
            CatalogueFieldTags = ["0000", "0001", "CATD"],
            Files = files,
        };
    }

    private static ValidationFinding AssertFinding(string ruleId, S58ExchangeSet set, string datasetId)
    {
        var findings = S58Rules.ExchangeSetRules.Run(set).Findings;
        var finding = Assert.Single(findings, f => f.RuleId == ruleId);
        Assert.Equal(datasetId, finding.DatasetId);
        return finding;
    }

    private static byte[] FindContentWithLeadingZeroCrc()
    {
        for (var i = 0; ; i++)
        {
            var content = BitConverter.GetBytes(i);
            if (S57CatalogWriter.ComputeCrc(content).StartsWith('0')) return content;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("s58-exchange-set-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
