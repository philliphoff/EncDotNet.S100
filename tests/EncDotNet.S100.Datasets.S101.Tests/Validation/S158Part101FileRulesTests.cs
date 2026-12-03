using EncDotNet.Iso8211;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// The S-158:101 checks that read <see cref="S101DatasetFiles"/> through
/// <see cref="ValidationContext.Services"/>: an update against its base cell,
/// a cell against its exchange catalogue entry, the exchange set's picture
/// files and the ISO 8211 update fields. The cells are
/// <see cref="S101Fixture.Clean"/> (DataCoverage 0–1° by 0–1°); the update
/// encodings are written record by record with <see cref="RawFile"/>.
/// </summary>
public sealed class S158Part101FileRulesTests
{
    private static readonly S101CatalogueExtent CoverageExtent = new(0, 0, 1, 1);

    [Fact]
    public void Without_dataset_files_the_rules_find_nothing()
    {
        var view = S101DatasetView.From(S101Fixture.Clean().Build(), decoder: null);

        var report = S101DatasetRules.Default.Run(view);

        Assert.DoesNotContain(report.Findings, f => f.RuleId is "S158-101-101_0008" or "S158-101-101_2020" or "S158-101-101_0009");
    }

    [Fact]
    public void A_conformant_cell_with_its_catalogue_entry_has_no_file_findings()
    {
        var files = Files(Base(CoverageExtent));

        Assert.Empty(RunFileRules(files));
    }

    [Fact]
    public void Each_file_rule_cites_its_check_and_is_critical()
    {
        foreach (var id in FileCheckIds)
        {
            var rule = Assert.Single(S101DatasetRules.Default.Rules, r => r.RuleId == $"S158-101-{id}");
            Assert.Equal(id, rule.SourceCheck?.CheckId);
            Assert.Equal(ValidationSeverity.Critical, rule.DefaultSeverity);
        }
        Assert.DoesNotContain(S101DatasetRules.S158Part101Deferred.Keys, FileCheckIds.Contains);
    }

    [Fact]
    public void Check0006_update_with_other_catalogue_limits()
    {
        var update = Update(1, extent: new S101CatalogueExtent(0, 0, 2, 1));

        var finding = Assert.Single(Run(S101DatasetRules.UpdateKeepsCellLimits, Files(Base(CoverageExtent), update)));
        Assert.Equal(update.Name, finding.DatasetId);
        Assert.Empty(Run(S101DatasetRules.UpdateKeepsCellLimits, Files(Base(CoverageExtent), Update(1, extent: CoverageExtent))));
    }

    [Fact]
    public void Check0008_catalogue_bounding_box_that_isnt_the_coverage()
    {
        Assert.Single(Run(S101DatasetRules.CatalogueExtentMatchesCoverage, Files(Base(new S101CatalogueExtent(0, 0, 1.5, 1)))));
        Assert.Empty(Run(S101DatasetRules.CatalogueExtentMatchesCoverage, Files(Base(CoverageExtent))));
    }

    [Fact]
    public void Check0008_bounding_polygon_that_isnt_the_coverage()
    {
        var extent = CoverageExtent with { BoundingPolygons = [[(0, 0), (0, 2), (1, 2), (1, 0), (0, 0)]] };

        var finding = Assert.Single(Run(S101DatasetRules.CatalogueExtentMatchesCoverage, Files(Base(extent))));
        Assert.Contains("bounding polygons", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check0009_file_over_10_MB()
    {
        var big = new S101DatasetFile("101AA00TEST.001", new byte[(10 * 1024 * 1024) + 1]);

        var finding = Assert.Single(Run(S101DatasetRules.FileSizeLimit, Files(Base(), big)));
        Assert.Equal("101AA00TEST.001", finding.DatasetId);
    }

    [Fact]
    public void Check0021_catalogue_update_number_that_isnt_the_extension()
    {
        var update = Update(1, catalogueUpdateNumber: 2);

        Assert.Single(Run(S101DatasetRules.UpdateNumberMatchesExtension, Files(Base(), update)));
        Assert.Empty(Run(S101DatasetRules.UpdateNumberMatchesExtension, Files(Base(), Update(1, catalogueUpdateNumber: 1))));
    }

    [Fact]
    public void Check0021_dsid_name_that_isnt_the_file_name()
    {
        // The update's DSID names it .001; the file is .002.
        var update = new S101DatasetFile("101AA00TEST.002", Update(1).Content);

        Assert.Single(Run(S101DatasetRules.UpdateNumberMatchesExtension, Files(Base(), update)));
    }

    [Fact]
    public void Check0022_picture_file_that_isnt_a_tiff()
    {
        var png = new S101SupportFile("AABRIDGE.PNG", () => [0x89, (byte)'P', (byte)'N', (byte)'G']);
        var tiff = new S101SupportFile("AA400B.TIF", () => [(byte)'I', (byte)'I', 42, 0]);
        var text = new S101SupportFile("AA400D.TXT", () => "text"u8.ToArray());

        var finding = Assert.Single(Run(S101DatasetRules.PicturesAreTiff, new S101DatasetFiles { Base = Base(), SupportFiles = [png, tiff, text] }));
        Assert.Equal("AABRIDGE.PNG", finding.DatasetId);
    }

    [Fact]
    public void Check2005_update_reference_date_before_the_base()
    {
        Assert.Single(Run(S101DatasetRules.UpdateNotBeforeBase, Files(Base(), Update(1, referenceDate: "20261130"))));
        Assert.Empty(Run(S101DatasetRules.UpdateNotBeforeBase, Files(Base(), Update(1, referenceDate: "20261202"))));
    }

    [Fact]
    public void Check2008_coordinate_delete_with_coordinates()
    {
        var file = RawFile.Update(r => r.Curve(id: 5, ruin: 3, coui: 2, withCoordinates: true));

        Assert.Single(Run(S101DatasetRules.CoordinateDeleteHasNoCoordinates, file));
        Assert.Empty(Run(S101DatasetRules.CoordinateDeleteHasNoCoordinates, RawFile.Update(r => r.Curve(id: 5, ruin: 3, coui: 2, withCoordinates: false))));
    }

    [Theory]
    [InlineData("101_2010", 1, false, null, 0)] // insert without CUCO
    [InlineData("101_2011", 2, true, null, 0)] // delete with CUCO
    [InlineData("101_2012", 3, true, null, 0)] // modify without CCOC
    [InlineData("101_2013", 1, true, (byte)1, 1)] // insert with CCOC
    [InlineData("101_2014", 3, true, (byte)2, 1)] // CCOC delete with CUCO
    [InlineData("101_2015", 3, true, (byte)1, 3)] // NCCO 3, one CUCO component
    public void Composite_curve_update_fields(string checkId, byte ruin, bool withComponents, byte? ccui, int ncco)
    {
        var file = RawFile.Update(r => r.CompositeCurve(id: 7, ruin, withComponents ? [11] : [], ccui, ccix: 1, ncco));

        var findings = RunAll(file);

        Assert.Contains(findings, f => f.RuleId == $"S158-101-{checkId}");
    }

    [Fact]
    public void Conformant_composite_curve_updates_pass()
    {
        foreach (var file in new[]
        {
            RawFile.Update(r => r.CompositeCurve(id: 7, 1, [11], ccui: null, ccix: 0, ncco: 0)),
            RawFile.Update(r => r.CompositeCurve(id: 7, 2, [], ccui: null, ccix: 0, ncco: 0)),
            RawFile.Update(r => r.CompositeCurve(id: 7, 3, [11], ccui: 1, ccix: 1, ncco: 1)),
            RawFile.Update(r => r.CompositeCurve(id: 7, 3, [], ccui: 2, ccix: 1, ncco: 1)),
        })
        {
            Assert.DoesNotContain(RunAll(file), f => f.RuleId.StartsWith("S158-101-101_201", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Check2016_component_index_outside_the_composite_curve()
    {
        // The base cell has no composite curve 7, so only the 1-based rule
        // applies: CCIX 0 is out of range.
        var file = RawFile.Update(r => r.CompositeCurve(id: 7, 3, [11], ccui: 1, ccix: 0, ncco: 1));

        Assert.Single(Run(S101DatasetRules.ComponentIndexValid, file));
    }

    [Fact]
    public void Check2017_and_2018_foid_on_feature_updates()
    {
        Assert.Single(Run(S101DatasetRules.InsertedFeatureHasFoid, RawFile.Update(r => r.Feature(id: 9, ruin: 1, withFoid: false))));
        Assert.Single(Run(S101DatasetRules.ChangedFeatureHasNoFoid, RawFile.Update(r => r.Feature(id: 9, ruin: 3, withFoid: true))));
        Assert.Single(Run(S101DatasetRules.ChangedFeatureHasNoFoid, RawFile.Update(r => r.Feature(id: 9, ruin: 2, withFoid: true))));
        Assert.Empty(Run(S101DatasetRules.ChangedFeatureHasNoFoid, RawFile.Update(r => r.Feature(id: 9, ruin: 3, withFoid: false))));
        Assert.Empty(Run(S101DatasetRules.InsertedFeatureHasFoid, RawFile.Update(r => r.Feature(id: 9, ruin: 1, withFoid: true))));
    }

    [Fact]
    public void Check2020_records_out_of_order()
    {
        var file = RawFile.Update(r =>
        {
            r.Feature(id: 9, ruin: 1, withFoid: true);
            r.Curve(id: 5, ruin: 1, coui: null, withCoordinates: true);
        });

        Assert.Single(Run(S101DatasetRules.RecordOrder, file));
        Assert.Empty(Run(S101DatasetRules.RecordOrder, RawFile.Update(r =>
        {
            r.Curve(id: 5, ruin: 1, coui: null, withCoordinates: true);
            r.Feature(id: 9, ruin: 1, withFoid: true);
        })));
    }

    [Fact]
    public void Writer_puts_information_records_before_spatial_records()
    {
        // S-101 Annex B-1; producers' cells have IRID before PRID.
        var fixture = S101Fixture.Clean();
        fixture.Information("NauticalInformation");
        var bytes = S101DocumentWriter.Write(fixture.Build());

        Assert.Empty(Run(S101DatasetRules.RecordOrder, Files(new S101DatasetFile("101AA00TEST.000", bytes))));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static readonly string[] FileCheckIds =
    [
        "101_0006", "101_0008", "101_0009", "101_0021", "101_0022", "101_2005", "101_2008", "101_2010", "101_2011",
        "101_2012", "101_2013", "101_2014", "101_2015", "101_2016", "101_2017", "101_2018", "101_2020",
    ];

    private static S101DatasetFile Base(S101CatalogueExtent? extent = null)
        => new("101AA00TEST.000", S101DocumentWriter.Write(S101Fixture.Clean().Build())) { CatalogueExtent = extent };

    /// <summary>Update <paramref name="number"/> of the clean cell, with no records of its own.</summary>
    private static S101DatasetFile Update(int number, S101CatalogueExtent? extent = null, int? catalogueUpdateNumber = null, string referenceDate = "20261202")
    {
        var name = $"101AA00TEST.{number:000}";
        var bytes = RawFile.Bytes(r => { }, name, referenceDate);
        return new S101DatasetFile(name, bytes) { CatalogueExtent = extent, CatalogueUpdateNumber = catalogueUpdateNumber };
    }

    private static S101DatasetFiles Files(S101DatasetFile baseFile, params S101DatasetFile[] updates)
        => new() { Base = baseFile, Updates = updates };

    private static S101DatasetFiles Files(S101DatasetFile update)
        => update.ExtensionNumber == 0 ? new() { Base = update } : Files(Base(), update);

    private static List<ValidationFinding> Run(IValidationRule<S101DatasetView> rule, S101DatasetFiles files)
        => [.. rule.Evaluate(View(files), new ValidationContext { Services = files })];

    private static List<ValidationFinding> Run(IValidationRule<S101DatasetView> rule, S101DatasetFile update)
        => Run(rule, Files(update));

    private static List<ValidationFinding> RunAll(S101DatasetFile update)
        => [.. S101DatasetRules.Default.Run(View(Files(update)), new ValidationContext { Services = Files(update) }).Findings];

    private static List<ValidationFinding> RunFileRules(S101DatasetFiles files)
        => [.. S101DatasetRules.Default.Run(View(files), new ValidationContext { Services = files }).Findings
            .Where(f => FileCheckIds.Any(id => f.RuleId == $"S158-101-{id}"))];

    private static S101DatasetView View(S101DatasetFiles files)
        => S101DatasetView.From(files.Base.Document ?? S101Fixture.Clean().Build(), decoder: null);

    /// <summary>
    /// Writes an S-101 update file record by record, with the update control
    /// fields of S-100 Part 10a that <see cref="S101DocumentWriter"/> doesn't
    /// write (COCC, CCOC) and FOID left out where a test needs it.
    /// </summary>
    private sealed class RawFile
    {
        private static readonly Iso8211WriterOptions Options = Iso8211WriterOptions.Default;
        private static readonly Dictionary<string, Iso8211FieldDefinition> Defs = Definitions();
        private readonly List<Iso8211Record> _records = [];

        public static S101DatasetFile Update(Action<RawFile> build)
            => new("101AA00TEST.001", Bytes(build, "101AA00TEST.001", "20261202"));

        public static byte[] Bytes(Action<RawFile> build, string name, string referenceDate)
        {
            var file = new RawFile();
            build(file);
            var builder = new Iso8211DocumentBuilder();
            builder.AddRecord(Iso8211DataDescriptiveRecordWriter.BuildDdr(Defs.Values, options: Options));
            builder.AddRecord(new Iso8211RecordBuilder(Options)
                .AddField(Field("DSID").AddSubfields(10, 1u, "S-100 Part 10a", "1.1", "INT.IHO.S-101.2.0", "2.0.0", "2", name, "Test", referenceDate, "EN", "", "1.1", 0))
                .AddField(Field("DSSI").AddSubfields(0d, 0d, 0d, 10_000_000u, 10_000_000u, 100u, 0, 0, 0, 0, 0, 0, 0))
                .Build());
            foreach (var record in file._records) builder.AddRecord(record);
            using var stream = new MemoryStream();
            Iso8211DocumentWriter.Write(stream, builder.Build(), Options);
            return stream.ToArray();
        }

        public void Feature(uint id, byte ruin, bool withFoid)
        {
            var record = new Iso8211RecordBuilder(Options).AddField(Field("FRID").AddSubfields(100, id, 1, 2, (int)ruin));
            if (withFoid) record.AddField(Field("FOID").AddSubfields(550, 1u, 1));
            _records.Add(record.Build());
        }

        public void Curve(uint id, byte ruin, byte? coui, bool withCoordinates)
        {
            var record = new Iso8211RecordBuilder(Options).AddField(Field("CRID").AddSubfields(120, id, 2, (int)ruin));
            if (coui is { } c) record.AddField(Field("COCC").AddSubfields((int)c, 1, 1));
            if (withCoordinates) record.AddField(Field("C2IL").AddSubfields(1, 1));
            _records.Add(record.Build());
        }

        public void CompositeCurve(uint id, byte ruin, uint[] components, byte? ccui, int ccix, int ncco)
        {
            var record = new Iso8211RecordBuilder(Options).AddField(Field("CCID").AddSubfields(125, id, 2, (int)ruin));
            if (ccui is { } c) record.AddField(Field("CCOC").AddSubfields((int)c, ccix, ncco));
            if (components.Length > 0)
            {
                var cuco = Field("CUCO");
                foreach (var component in components) cuco.AddSubfields(120, component, 1);
                record.AddField(cuco);
            }
            _records.Add(record.Build());
        }

        private static Iso8211FieldBuilder Field(string tag) => new(Defs[tag], Options);

        private static Iso8211SubfieldFormat U(int width) => new() { FormatType = Iso8211SubfieldFormatType.UnsignedInteger, Width = width };

        private static Iso8211SubfieldFormat S4 => new() { FormatType = Iso8211SubfieldFormatType.SignedInteger, Width = 4 };

        private static Iso8211SubfieldFormat F8 => new() { FormatType = Iso8211SubfieldFormatType.FloatingPoint, Width = 8 };

        private static Iso8211SubfieldFormat A => new() { FormatType = Iso8211SubfieldFormatType.CharacterData, Width = 0 };

        // Field definitions of S-100 Part 10a as S-101 uses them.
        private static Dictionary<string, Iso8211FieldDefinition> Definitions() => new[]
        {
            Def("DSID", Iso8211DataStructureCode.ConcatenatedArray, Iso8211DataTypeCode.MixedDataTypes, -1,
                ("RCNM", U(1)), ("RCID", U(4)), ("ENSP", A), ("ENED", A), ("PRSP", A), ("PRED", A), ("PROF", A),
                ("DSNM", A), ("DSTL", A), ("DSRD", A), ("DSLG", A), ("DSAB", A), ("DSED", A), ("DSTC", U(1))),
            Def("DSSI", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.MixedDataTypes, -1,
                ("DCOX", F8), ("DCOY", F8), ("DCOZ", F8), ("CMFX", U(4)), ("CMFY", U(4)), ("CMFZ", U(4)),
                ("NOIR", U(4)), ("NOPN", U(4)), ("NOMN", U(4)), ("NOCN", U(4)), ("NOXN", U(4)), ("NOSN", U(4)), ("NOFR", U(4))),
            Def("CRID", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1, ("RCNM", U(1)), ("RCID", U(4)), ("RVER", U(2)), ("RUIN", U(1))),
            Def("COCC", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1, ("COUI", U(1)), ("COIX", U(2)), ("NCOR", U(2))),
            Def("C2IL", Iso8211DataStructureCode.Array, Iso8211DataTypeCode.ImplicitPoint, 0, ("YCOO", S4), ("XCOO", S4)),
            Def("CCID", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1, ("RCNM", U(1)), ("RCID", U(4)), ("RVER", U(2)), ("RUIN", U(1))),
            Def("CCOC", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1, ("CCUI", U(1)), ("CCIX", U(2)), ("NCCO", U(2))),
            Def("CUCO", Iso8211DataStructureCode.Array, Iso8211DataTypeCode.ImplicitPoint, 0, ("RRNM", U(1)), ("RRID", U(4)), ("ORNT", U(1))),
            Def("FRID", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1,
                ("RCNM", U(1)), ("RCID", U(4)), ("NFTC", U(2)), ("RVER", U(2)), ("RUIN", U(1))),
            Def("FOID", Iso8211DataStructureCode.Vector, Iso8211DataTypeCode.ImplicitPoint, -1, ("AGEN", U(2)), ("FIDN", U(4)), ("FIDS", U(2))),
        }.ToDictionary(d => d.Tag);

        private static Iso8211FieldDefinition Def(
            string tag, Iso8211DataStructureCode structure, Iso8211DataTypeCode type, int repeatingStart,
            params (string Name, Iso8211SubfieldFormat Format)[] subfields) => new()
            {
                Tag = tag,
                FieldName = tag,
                DataStructureCode = structure,
                DataTypeCode = type,
                RepeatingSubfieldStartIndex = repeatingStart,
                SubfieldDefinitions = [.. subfields.Select((s, i) => new Iso8211SubfieldDefinition
                {
                    Name = s.Name,
                    Format = s.Format,
                    Index = i,
                    IsRepeating = repeatingStart >= 0 && i >= repeatingStart,
                })],
                FormatControls = "(" + string.Join(",", subfields.Select(s => s.Format.ToString())) + ")",
            };
    }
}
