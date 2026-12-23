using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The S-158:98 interoperability rules, on synthetic datasets: a pair that
/// passes each check and one that fails it
/// (<c>docs/design/s158-98-interoperability-checks.md</c>).
/// </summary>
/// <remarks>
/// Grids are 10 × 10 with a 0.01° spacing and their first point at 50.005° N,
/// 1.005° E, so the cells fill the box 50°–50.1° N, 1°–1.1° E of the default ENC.
/// </remarks>
public sealed class S158Part98RulesTests
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private const double South = 50.0;
    private const double West = 1.0;
    private const double Step = 0.01;
    private const int Size = 10;
    private static readonly DateTime T0 = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    // ── The pack ─────────────────────────────────────────────────────

    [Fact]
    public void The_pack_covers_every_check_that_it_can()
    {
        var coverage = S158Part98Rules.CheckCoverage;

        Assert.Equal(17, coverage.Implemented);
        Assert.Equal(["98_7006"], coverage.NotImplemented);
        Assert.Equal(18, coverage.Total);
        Assert.Equal(S158Part98Rules.NotImplemented.Keys.Order(), coverage.NotImplemented.Order());
        Assert.All(S158Part98Rules.Default.Rules, r =>
        {
            Assert.StartsWith("S158-98-98_", r.RuleId, StringComparison.Ordinal);
            Assert.NotEmpty(r.Description);
        });
    }

    [Fact]
    public void Datasets_that_agree_have_no_findings()
    {
        var report = Check(
            Enc("enc"),
            S102("depths", (_, _) => 12),
            S104("levels", (_, _) => 1),
            S111("currents", (_, _) => 1));

        Assert.Empty(report.Findings);
        Assert.Empty(report.NotChecked);
        Assert.Equal(12, report.RulesEvaluated);
    }

    [Fact]
    public void An_empty_set_has_no_findings() => Assert.Empty(Check().Findings);

    [Fact]
    public void Findings_do_not_depend_on_the_order_of_the_datasets()
    {
        InteroperabilityDataset[] set = [Enc("enc", datum: Mllw), S102("a", (_, _) => 1, max: 10000), S102("b", (_, _) => 1, max: 10000)];

        var forward = Check(set).Findings.Select(f => f.Message);
        var backward = Check([.. set.Reverse()]).Findings.Select(f => f.Message);

        Assert.NotEmpty(forward);
        Assert.Equal(forward, backward);
    }

    // S-57 cells load as S-101 data, but the check list names S-101 only.
    [Fact]
    public void S57_cells_are_not_compared()
    {
        var report = Check(Enc("enc", datum: Mllw, spec: "S-57"), S102("depths", (_, _) => 1));

        Assert.Empty(report.Findings);
    }

    // ── 98_1001 ──────────────────────────────────────────────────────

    [Fact]
    public void Overlapping_grids_on_another_horizontal_datum_are_reported()
    {
        var finding = Single(Check(Enc("enc"), S102("depths", (_, _) => 12, crs: 4269)), "98_1001");

        Assert.Equal("depths", finding.DatasetId);
        Assert.Equal([new ValidationDatasetReference("enc")], finding.RelatedDatasets);
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("EPSG:4269", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Utm_grids_on_wgs84_are_compatible_and_placed_with_the_transforms()
    {
        // UTM zone 31N over the ENC, whose depth area starts at 10 m.
        var tile = Utm("tile", depth: 5);

        var report = Check(Enc("enc"), tile);

        Assert.Empty(Of(report, "98_1001"));
        Assert.Equal("tile", Single(report, "98_7004").DatasetId);
    }

    [Fact]
    public void A_dataset_with_an_unknown_crs_is_not_checked()
    {
        var report = Check(Enc("enc"), S102("depths", (_, _) => 12, crs: null));

        Assert.Equal(["depths"], Assert.Single(report.NotChecked, n => n.RuleId == "S158-98-98_1001").DatasetIds);
    }

    [Fact]
    public void A_projected_grid_without_transforms_is_not_checked()
    {
        var report = S158Part98Rules.Default.Run(new InteroperabilityDatasetSet { Datasets = [Enc("enc"), Utm("tile", depth: 5)] });

        Assert.Empty(report.Findings);
        Assert.Contains(report.NotChecked, n => n.RuleId == "S158-98-98_7004" && n.DatasetIds.SequenceEqual(["tile"]));
    }

    // ── 98_2001 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(5, false)]
    public void Water_levels_that_do_not_suit_adjustment_are_reported(int dynamicity, bool reported)
    {
        var report = Check(S104("levels", (_, _) => 1, dynamicity: dynamicity));

        Assert.Equal(reported ? 1 : 0, Of(report, "98_2001").Count);
    }

    // ── 98_3001 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void S102_tiles_for_one_scale_overlap_by_one_cell_at_most(int columns, bool reported)
    {
        var report = Check(
            S102("a", (_, _) => 12, max: 10000, issued: "20260101"),
            S102("b", (_, _) => 12, max: 10000, issued: "2025-12-31", west: West + ((Size - columns) * Step)));

        if (!reported)
        {
            Assert.Empty(Of(report, "98_3001"));
            return;
        }

        // The later issued dataset is the subject.
        var finding = Single(report, "98_3001");
        Assert.Equal("a", finding.DatasetId);
        Assert.Equal("b", Assert.Single(finding.RelatedDatasets).DatasetId);
        Assert.Contains("20 cells", finding.Message, StringComparison.Ordinal);
        AssertBox(finding, South, West + (8 * Step), South + (Size * Step), West + (10 * Step));
    }

    [Fact]
    public void Cells_without_a_value_may_overlap()
    {
        var report = Check(
            S102("a", (_, c) => c < 5 ? 12 : null, max: 10000),
            S102("b", (_, c) => c >= 5 ? 12 : null, max: 10000));

        Assert.Empty(Of(report, "98_3001"));
    }

    [Fact]
    public void S102_tiles_for_different_scales_may_overlap()
    {
        var report = Check(S102("a", (_, _) => 12, max: 10000), S102("b", (_, _) => 12, max: 45000));

        Assert.Empty(Of(report, "98_3001"));
        Assert.DoesNotContain(report.NotChecked, n => n.RuleId == "S158-98-98_3001");
    }

    [Fact]
    public void S102_tiles_without_a_catalogue_are_not_checked_for_overlap()
    {
        var report = Check(S102("a", (_, _) => 12), S102("b", (_, _) => 12));

        Assert.Empty(Of(report, "98_3001"));
        Assert.Equal(["a", "b"], Assert.Single(report.NotChecked, n => n.RuleId == "S158-98-98_3001").DatasetIds.Order());
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(6, false)]
    public void Forecasts_overlap_only_when_their_periods_are_the_same(int hoursLater, bool reported)
    {
        var report = Check(S104("a", (_, _) => 1), S104("b", (_, _) => 1, start: T0.AddHours(hoursLater)));

        Assert.Equal(reported ? 1 : 0, Of(report, "98_3001").Count);
    }

    // ── 98_3003 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(4, 22000, false)]
    [InlineData(6, 22000, true)]
    [InlineData(6, 90000, false)]
    public void Encs_for_the_same_scales_overlap_by_5_metres_at_most(double metres, int minimumScale, bool reported)
    {
        var width = metres / 71_700; // metres in a degree of longitude at 50° N
        var report = Check(
            Enc("a", minimum: 22000, optimum: 12000),
            Enc("b", west: West + 0.1 - width, minimum: minimumScale, optimum: minimumScale == 22000 ? 12000 : 45000));

        Assert.Equal(reported ? 1 : 0, Of(report, "98_3003").Count);
    }

    [Fact]
    public void Encs_whose_scale_ranges_only_touch_may_overlap()
    {
        var report = Check(Enc("a", minimum: 45000, optimum: 22000), Enc("b", minimum: 22000, optimum: 12000));

        Assert.Empty(Of(report, "98_3003"));
    }

    // ── 98_3004 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(5, 5, false)]
    [InlineData(5, 4, false)]
    [InlineData(6, 4, true)]
    public void Areas_on_different_datums_overlap_by_one_cell_at_most(int firstTo, int secondFrom, bool reported)
    {
        var report = Check(TwoDatums("depths", firstTo, secondFrom));

        Assert.Equal(reported ? 1 : 0, Of(report, "98_3004").Count);
    }

    // ── 98_4001 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(1.0, false)]
    [InlineData(179.9, false)]
    [InlineData(179.95, true)]
    [InlineData(-180.05, true)]
    public void Grids_stay_within_180_degrees(double west, bool reported)
    {
        foreach (var grid in new[] { S111("currents", (_, _) => 1, west: west), S104("levels", (_, _) => 1, west: west) })
        {
            Assert.Equal(reported ? 1 : 0, Of(Check(grid), "98_4001").Count);
        }
    }

    [Theory]
    // Points out of range, which the file's own checks see.
    [InlineData(179.95, "100_0231", true)]
    [InlineData(-180.05, "100_0227", true)]
    [InlineData(179.95, "100_0224", true)]
    // Another fault, dataset or feature instance.
    [InlineData(179.95, "100_0232", false)]
    [InlineData(179.95, "100_0231", false, "other")]
    [InlineData(179.95, "100_0231", false, "currents", "/SurfaceCurrent/SurfaceCurrent.02")]
    // Only the last column's cells cross 180°, so 100_0231 is about something else.
    [InlineData(179.904, "100_0231", false)]
    [InlineData(179.904, "100_0224", true)]
    // The same for water levels.
    [InlineData(179.95, "100_0231", true, "levels", "/WaterLevel/WaterLevel.01")]
    [InlineData(-180.05, "100_0227", true, "levels", "/WaterLevel/WaterLevel.01")]
    [InlineData(179.904, "100_0231", false, "levels", "/WaterLevel/WaterLevel.01")]
    public void A_grid_out_of_range_that_the_file_checks_report_is_not_repeated(
        double west, string checkId, bool repeat, string dataset = "currents", string feature = "/SurfaceCurrent/SurfaceCurrent.01")
    {
        var report = Check(dataset == "levels" ? S104("levels", (_, _) => 1, west: west) : S111("currents", (_, _) => 1, west: west));
        Single(report, "98_4001");
        var file = new ValidationReport(
            [
                new ValidationFinding
                {
                    RuleId = $"S158-100-{checkId}",
                    Severity = ValidationSeverity.Critical,
                    Message = "Out of range.",
                    DatasetId = dataset,
                    RelatedFeatureId = feature,
                },
            ], 1, 1);

        var kept = S158Part98Rules.WithoutRepeats(report, file);

        Assert.Equal(repeat ? 0 : 1, Of(kept, "98_4001").Count);
        Assert.Equal(repeat ? 0 : 1, kept.RulesWithFindings);
        Assert.Equal(kept.RulesWithFindings, kept.Rules.Count);
        Assert.Equal(report.RulesEvaluated, kept.RulesEvaluated);
    }

    // ── 98_7001 ──────────────────────────────────────────────────────

    [Fact]
    public void A_vertical_datum_other_than_the_sounding_datum_is_reported()
    {
        var report = Check(Enc("enc", datum: Mllw), S102("depths", (_, c) => c < 3 ? 12 : null), S104("levels", (_, _) => 1));

        var findings = Of(report, "98_7001");
        Assert.Equal(["depths", "levels"], findings.Select(f => f.DatasetId));
        Assert.All(findings, f => Assert.Equal("enc", Assert.Single(f.RelatedDatasets).DatasetId));
        Assert.Contains("30 of its cells", findings[0].Message, StringComparison.Ordinal);
        Assert.Equal(ValidationSeverity.Critical, findings[0].Severity);
        AssertBox(findings[0], South, West, South + (Size * Step), West + (3 * Step));
        Assert.False(report.IsValid);
    }

    [Fact]
    public void A_dataset_beside_the_enc_is_not_compared()
    {
        var report = Check(Enc("enc", datum: Mllw), S102("depths", (_, _) => 1, west: West + 0.1));

        Assert.Empty(report.Findings);
        Assert.Empty(report.NotChecked);
    }

    [Theory]
    [InlineData(null, Lat)]
    [InlineData(Lat, null)]
    [InlineData(Lat, 5773)]
    public void A_missing_or_unknown_datum_is_not_checked(int? encDatum, int? gridDatum)
    {
        var report = Check(Enc("enc", datum: encDatum), S102("depths", (_, _) => 12, datum: gridDatum));

        Assert.Empty(Of(report, "98_7001"));
        Assert.Equal(["depths", "enc"], Assert.Single(report.NotChecked, n => n.RuleId == "S158-98-98_7001").DatasetIds);
    }

    [Fact]
    public void Water_level_stations_are_compared_at_their_positions()
    {
        var report = Check(Enc("enc", datum: Mllw), Stations("stations", (50.05, 1.05), (50.05, 3)));

        Assert.Contains("1 of its stations", Single(report, "98_7001").Message, StringComparison.Ordinal);
    }

    // ── 98_7002 ──────────────────────────────────────────────────────

    [Fact]
    public void Each_instance_is_compared_with_the_sounding_datum_in_its_area()
    {
        // The first half is on LAT and the second on MLLW.
        var depths = TwoDatums("depths", 5, 5);

        var agrees = Check(EncWith("enc", b =>
        {
            Area(b, "SoundingDatum", 0, 5, Number("verticalDatum", Lat));
            Area(b, "SoundingDatum", 5, 10, Number("verticalDatum", Mllw));
        }), depths);
        var differs = Check(Enc("enc", datum: Lat), depths);

        Assert.Empty(Of(agrees, "98_7002"));
        Assert.Empty(Of(differs, "98_7001"));
        var finding = Single(differs, "98_7002");
        Assert.Equal("/BathymetryCoverage/BathymetryCoverage.02", finding.RelatedFeatureId);
        // Five columns by ten rows, less a cell on each side of the domain extent.
        Assert.Contains("24 of its cells", finding.Message, StringComparison.Ordinal);
    }

    // ── 98_7003 ──────────────────────────────────────────────────────

    [Fact]
    public void Depths_inside_land_of_the_largest_scale_enc_are_reported()
    {
        var harbour = EncWith("harbour", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            Area(b, "LandArea", 0, 3);
            Area(b, "DepthArea", 3, 10, Number("depthRangeMinimumValue", 10));
        }, minimum: 12000);
        // All land, but at a smaller scale, so it doesn't count.
        var coastal = EncWith("coastal", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            Area(b, "LandArea", 0, 10);
        }, minimum: 90000);

        var finding = Single(Check(coastal, harbour, S102("depths", (_, _) => 12)), "98_7003");

        Assert.Equal("harbour", Assert.Single(finding.RelatedDatasets).DatasetId);
        Assert.Equal("LandArea", finding.FeatureType);
        Assert.Contains("in LandArea", finding.Message, StringComparison.Ordinal);
    }

    // ── 98_7004 ──────────────────────────────────────────────────────

    [Fact]
    public void Depths_shoaler_than_the_depth_area_are_reported_with_the_worst()
    {
        var finding = Single(Check(Enc("enc"), S102("depths", (r, c) => r == 0 ? 9.5f - c : 10)), "98_7004");

        Assert.StartsWith("10 cells of depths", finding.Message, StringComparison.Ordinal);
        Assert.Contains("9.5 m", finding.Message, StringComparison.Ordinal);
        AssertBox(finding, South, West, South + Step, West + (Size * Step));
    }

    [Fact]
    public void Depths_are_compared_with_soundings_and_dangers_in_the_same_cell()
    {
        var enc = EncWith("enc", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            Area(b, "DepthArea", 0, 10, Number("depthRangeMinimumValue", 10));
            b.AddSoundings([(new GeoPosition(50.012, 1.012), 15), (new GeoPosition(50.032, 1.032), 11.9)]);
            b.AddPoint("Wreck", new GeoPosition(50.052, 1.052), Number("valueOfSounding", 14));
        });

        var finding = Single(Check(enc, S102("depths", (_, _) => 12)), "98_7004");

        Assert.StartsWith("2 cells", finding.Message, StringComparison.Ordinal);
        Assert.Contains("up to 3 m", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Depths_on_another_datum_are_left_to_the_datum_check()
    {
        var report = Check(Enc("enc", datum: Mllw), S102("depths", (_, _) => 1));

        Assert.Empty(Of(report, "98_7004"));
        Assert.Single(Of(report, "98_7001"));
    }

    // A 32-bit depth of 9.7 m is a little less than the ENC's 9.7.
    [Fact]
    public void Rounding_is_not_shoaler()
    {
        var enc = EncWith("enc", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            Area(b, "DepthArea", 0, 10, Number("depthRangeMinimumValue", 9.7));
        });

        Assert.Empty(Check(enc, S102("depths", (_, _) => 9.7f)).Findings);
    }

    // ── 98_7005 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(2.5, false)]
    [InlineData(2.4, true)]
    public void Speeds_above_a_tidal_streams_maximum_are_reported(double maximum, bool reported)
    {
        var enc = EncWith("enc", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            b.AddPoint("TidalStreamFloodEbb", new GeoPosition(50.052, 1.052), new FeatureAttribute("speed", "", [Number("speedMaximum", maximum)]));
        });

        // 0.5 kn at the first time and 2.5 kn at the second.
        var report = Check(enc, S111("currents", (step, _) => 0.5f + (2 * step)));

        Assert.Equal(reported ? 1 : 0, Of(report, "98_7005").Count);
    }

    [Fact]
    public void A_tidal_stream_without_a_maximum_is_not_compared()
    {
        var enc = EncWith("enc", b => b.AddPoint("TidalStreamFloodEbb", new GeoPosition(50.052, 1.052), new FeatureAttribute("speed", "", [new FeatureAttribute("speedMaximum", "")])));

        Assert.Empty(Check(enc, S111("currents", (_, _) => 9)).Findings);
    }

    // ── 98_7007 ──────────────────────────────────────────────────────

    [Fact]
    public void Gaps_outside_land_are_reported()
    {
        // Land reaches half way into the third column. The cells it touches may be empty.
        var enc = EncWith("enc", b =>
        {
            Area(b, "SoundingDatum", 0, 10, Number("verticalDatum", Lat));
            Area(b, "LandArea", 0, 2.4);
            Area(b, "DepthArea", 2.4, 10, Number("depthRangeMinimumValue", 10));
        });

        var passes = Check(enc, S102("depths", (_, c) => c < 3 ? null : 12), S104("levels", (_, c) => c < 3 ? null : 1));
        var fails = Check(enc, S102("depths", (_, c) => c < 4 ? null : 12), S104("levels", (_, c) => c < 4 ? null : 1));

        Assert.Empty(passes.Findings);
        var findings = Of(fails, "98_7007");
        Assert.Equal(["depths", "levels"], findings.Select(f => f.DatasetId));
        Assert.All(findings, f => Assert.StartsWith("10 cells", f.Message, StringComparison.Ordinal));
        AssertBox(findings[0], South, West + (3 * Step), South + (Size * Step), West + (4 * Step));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(6, 1)]
    public void A_gap_in_one_instance_may_have_values_in_another(int secondFrom, int gaps)
    {
        var enc = Enc("enc", datum: Lat);

        // The second instance's domain extent starts at column 5 even when its values start at column 6.
        var report = Check(enc, TwoDatums("depths", 5, secondFrom, domainFrom: 5));

        Assert.Equal(gaps, Of(report, "98_7007").Count);
    }

    // ── Datasets that can't be read ──────────────────────────────────

    [Fact]
    public void An_unread_dataset_is_listed_for_the_checks_that_would_compare_it()
    {
        var context = new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() };
        List<string> NotChecked(params InteroperabilityDataset[] read) =>
        [
            .. S158Part98Rules.Default.Run(
                new InteroperabilityDatasetSet { Datasets = read, Unread = [new("secret", "S-102", "it is encrypted")] }, context)
                .NotChecked.Where(n => n.DatasetIds.SequenceEqual(["secret"])).Select(n => n.RuleId["S158-98-".Length..]),
        ];

        Assert.Equal(["98_3004"], NotChecked());
        Assert.Equal(["98_1001", "98_3001", "98_3004"], NotChecked(S102("depths", (_, _) => 12)));
        Assert.Equal(["98_1001", "98_3004", "98_7001", "98_7002", "98_7003", "98_7004", "98_7007"], NotChecked(Enc("enc")).Order());
    }

    [Fact]
    public async Task An_exchange_set_is_read_with_its_metadata_and_updates()
    {
        // The set's cells and grids are encrypted, except for its S-104 stations.
        var folder = Path.Combine(AppContext.BaseDirectory, "TestData", "ExchangeSets", "Protected-Mixed");
        Assert.SkipUnless(Directory.Exists(folder), $"Fixture not found: {folder}");
        using var exchangeSet = await ExchangeSet.OpenAsync(FileSystemAssetSource.Create(folder), "CATALOG.XML", TestContext.Current.CancellationToken);

        var set = await InteroperabilityDatasetSet.ReadAsync(exchangeSet, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            exchangeSet.Catalogue.DatasetDiscoveryMetadata.Count(d => d.UpdateNumber is null or 0),
            set.Datasets.Count + set.Unread.Count);
        Assert.All(set.Datasets, d => Assert.NotNull(d.Metadata));
        Assert.Contains(set.Unread, u => u is { Product: "S-101", Reason: "it is encrypted" });
    }

    // ── Datasets ─────────────────────────────────────────────────────

    private static ValidationReport Check(params InteroperabilityDataset[] datasets) => S158Part98Rules.Default.Run(
        new InteroperabilityDatasetSet { Datasets = datasets },
        new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });

    private static List<ValidationFinding> Of(ValidationReport report, string check) =>
        [.. report.Findings.Where(f => f.RuleId == $"S158-98-{check}")];

    private static ValidationFinding Single(ValidationReport report, string check) => Assert.Single(Of(report, check));

    private static void AssertBox(ValidationFinding finding, double south, double west, double north, double east)
    {
        Assert.NotNull(finding.BoundingBox);
        Assert.Equal(south, finding.BoundingBox.SouthLatitude, 6);
        Assert.Equal(west, finding.BoundingBox.WestLongitude, 6);
        Assert.Equal(north, finding.BoundingBox.NorthLatitude, 6);
        Assert.Equal(east, finding.BoundingBox.EastLongitude, 6);
    }

    private static FeatureAttribute Number(string code, double value) => FeatureAttribute.Number(code, value);

    /// <summary>A cell that is all depth area from 10 m, on one sounding datum.</summary>
    private static InteroperabilityDataset Enc(
        string id, double west = West, int? datum = Lat, int minimum = 22000, int? optimum = 12000, string spec = "S-101") =>
        EncWith(id, b =>
        {
            Area(b, "DepthArea", 0, 10, west, Number("depthRangeMinimumValue", 10));
            if (datum is { } code)
            {
                Area(b, "SoundingDatum", 0, 10, west, Number("verticalDatum", code));
            }
        }, west, minimum, optimum, spec);

    private static InteroperabilityDataset EncWith(
        string id, Action<S101DocumentBuilder> build, double west = West, int minimum = 22000, int? optimum = null, string spec = "S-101")
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        List<FeatureAttribute> scales = [Number("minimumDisplayScale", minimum)];
        if (optimum is { } scale)
        {
            scales.Add(Number("optimumDisplayScale", scale));
        }

        Area(builder, "DataCoverage", 0, 10, west, [.. scales]);
        build(builder);
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
            ApplicationProfile = "1",
            DatasetName = id,
            DatasetTitle = "Synthetic cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        return Loaded(id, spec, new BoundingBox(South, west, South + (Size * Step), west + (Size * Step)), new S101DatasetData(S101Dataset.FromDocument(document)));
    }

    /// <summary>An area over some columns of the grid, for its full height.</summary>
    private static void Area(S101DocumentBuilder builder, string type, double from, double to, params FeatureAttribute[] attributes) =>
        Area(builder, type, from, to, West, attributes);

    private static void Area(S101DocumentBuilder builder, string type, double from, double to, double west, params FeatureAttribute[] attributes)
    {
        double w = west + (from * Step), e = west + (to * Step), n = South + (Size * Step);
        builder.AddSurface(type, [new(South, w), new(n, w), new(n, e), new(South, e), new(South, w)], [], attributes);
    }

    private static InteroperabilityDataset S102(
        string id, Func<int, int, float?> depth, int? datum = Lat, int? crs = 4326, double west = West, int? max = null, string issued = "20260101") =>
        S102(id, new S102Dataset
        {
            HorizontalCRS = crs,
            VerticalDatum = datum,
            IssueDate = issued,
            Coverages = [Bathymetry(depth, west)],
        }, max);

    private static InteroperabilityDataset S102(string id, S102Dataset dataset, int? max = null)
    {
        var source = new S102CoverageSource(dataset);
        return Loaded(id, "S-102", new BoundingBox(South, West, South + (Size * Step), West + (Size * Step)), new S102CoverageData(source),
            max is null ? null : new DatasetDiscoveryMetadata { FileName = id, DataCoverages = [new DataCoverage { MaximumDisplayScale = max }] });
    }

    private static BathymetryCoverage Bathymetry(
        Func<int, int, float?> depth, double west = West, int? datum = null, string? path = null, CoverageDomainExtent? domain = null) => new()
        {
            OriginLatitude = South + (Step / 2),
            OriginLongitude = west + (Step / 2),
            SpacingLatitudinal = Step,
            SpacingLongitudinal = Step,
            NumPointsLatitudinal = Size,
            NumPointsLongitudinal = Size,
            VerticalDatum = datum,
            GroupPath = path,
            DomainExtent = domain,
            Values = [.. Cells().Select(c => new BathymetryValue(depth(c.Row, c.Column) ?? S102CoverageSource.FillValue, 0.5f))],
        };

    /// <summary>A surface on LAT up to one column and on MLLW from another.</summary>
    private static InteroperabilityDataset TwoDatums(string id, int firstTo, int secondFrom, int? domainFrom = null) => S102(id, new S102Dataset
    {
        HorizontalCRS = 4326,
        VerticalDatum = Lat,
        IssueDate = "20260101",
        Coverages =
        [
            Bathymetry((_, c) => c < firstTo ? 12 : null, path: "/BathymetryCoverage/BathymetryCoverage.01", domain: Columns(0, firstTo)),
            Bathymetry((_, c) => c >= secondFrom ? 12 : null, datum: Mllw, path: "/BathymetryCoverage/BathymetryCoverage.02", domain: Columns(domainFrom ?? secondFrom, Size)),
        ],
    });

    private static CoverageDomainExtent Columns(int from, int to)
    {
        double w = West + (from * Step), e = West + (to * Step), n = South + (Size * Step);
        return new CoverageDomainExtent([new(w, South), new(w, n), new(e, n), new(e, South), new(w, South)]);
    }

    private static InteroperabilityDataset Utm(string id, float depth) => S102(id, new S102Dataset
    {
        HorizontalCRS = 32631,
        VerticalDatum = Lat,
        IssueDate = "20260101",
        Coverages =
        [
            new BathymetryCoverage
            {
                OriginLatitude = 5_543_000,
                OriginLongitude = 360_000,
                SpacingLatitudinal = 50,
                SpacingLongitudinal = 50,
                NumPointsLatitudinal = 10,
                NumPointsLongitudinal = 10,
                Values = [.. Enumerable.Repeat(new BathymetryValue(depth, 0.5f), 100)],
            },
        ],
    });

    private static InteroperabilityDataset S104(string id, Func<int, int, float?> level, int dynamicity = 5, DateTime? start = null, double west = West)
    {
        var source = new S104CoverageSource(new S104Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = Lat,
            IssueDate = "20260101",
            DataDynamicity = dynamicity,
            Coverages =
            [
                .. Enumerable.Range(0, 2).Select(step => new WaterLevelCoverage
                {
                    OriginLatitude = South + (Step / 2),
                    OriginLongitude = west + (Step / 2),
                    SpacingLatitudinal = Step,
                    SpacingLongitudinal = Step,
                    NumPointsLatitudinal = Size,
                    NumPointsLongitudinal = Size,
                    TimePoint = (start ?? T0).AddHours(step),
                    GroupPath = "/WaterLevel/WaterLevel.01",
                    Values = [.. Cells().Select(c => new WaterLevelValue(level(c.Row, c.Column) ?? S104CoverageSource.FillValue, 0))],
                }),
            ],
        });
        return Loaded(id, "S-104", source.Metadata.NativeExtent, new S104CoverageData(source));
    }

    private static InteroperabilityDataset Stations(string id, params (double Lat, double Lon)[] positions) =>
        Loaded(id, "S-104", new BoundingBox(50, 1, 51, 3), new S104StationSeriesData(new S104StationSeriesDataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = Lat,
            DataDynamicity = 2,
            Stations =
            [
                .. positions.Select((p, i) => new WaterLevelStation
                {
                    Identifier = $"s{i}",
                    Latitude = p.Lat,
                    Longitude = p.Lon,
                    StartTime = T0,
                    EndTime = T0,
                    TimeRecordInterval = TimeSpan.FromHours(1),
                    NumberOfTimes = 1,
                    Heights = [1f],
                    Trends = [0],
                }),
            ],
        }));

    /// <summary>A grid whose speed depends on the time step (0 or 1) and the column.</summary>
    private static InteroperabilityDataset S111(string id, Func<int, int, float> speed, double west = West)
    {
        var source = new S111CoverageSource(new S111Dataset
        {
            HorizontalCRS = 4326,
            IssueDate = "20260101",
            Coverages =
            [
                .. Enumerable.Range(0, 2).Select(step => new SurfaceCurrentCoverage
                {
                    OriginLatitude = South + (Step / 2),
                    OriginLongitude = west + (Step / 2),
                    SpacingLatitudinal = Step,
                    SpacingLongitudinal = Step,
                    NumPointsLatitudinal = Size,
                    NumPointsLongitudinal = Size,
                    TimePoint = T0.AddHours(step),
                    GroupPath = "/SurfaceCurrent/SurfaceCurrent.01",
                    Values = [.. Cells().Select(c => new SurfaceCurrentValue(speed(step, c.Column), 90))],
                }),
            ],
        });
        return Loaded(id, "S-111", source.Metadata.NativeExtent, new S111CoverageData(source));
    }

    private static IEnumerable<(int Row, int Column)> Cells() =>
        from row in Enumerable.Range(0, Size) from column in Enumerable.Range(0, Size) select (row, column);

    private static InteroperabilityDataset Loaded(string id, string spec, BoundingBox bounds, LoadedDatasetData data, DatasetDiscoveryMetadata? metadata = null) => new()
    {
        Dataset = new LoadedDataset(new DatasetId(id), new SpecRef(spec, new SpecVersion(2, 0, 0)), bounds, null, data),
        Metadata = metadata,
    };
}
