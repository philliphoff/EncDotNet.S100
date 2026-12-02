using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Synthetic-fixture tests for the V-1 S-102 rule pack
/// (<see cref="S102DatasetRules"/>) and the
/// <see cref="ConcatReports"/> helper. No real HDF5 files
/// required; every fixture is constructed in-memory.
/// </summary>
public class S102ValidationTests
{
    private const float NoData = 1_000_000f;

    private static BathymetryCoverage MakeCoverage(
        int rows = 2,
        int cols = 2,
        double originLat = 50.0,
        double originLon = -1.0,
        double spacingLat = 0.01,
        double spacingLon = 0.01,
        BathymetryValue[]? values = null,
        string? groupPath = "/BathymetryCoverage/BathymetryCoverage.01")
        => new()
        {
            OriginLatitude = originLat,
            OriginLongitude = originLon,
            SpacingLatitudinal = spacingLat,
            SpacingLongitudinal = spacingLon,
            NumPointsLatitudinal = rows,
            NumPointsLongitudinal = cols,
            GroupPath = groupPath,
            Values = values ?? FillDepths(rows * cols, 10f),
        };

    private static BathymetryValue[] FillDepths(int count, float depth, float uncertainty = 0.1f)
    {
        var arr = new BathymetryValue[count];
        for (var i = 0; i < count; i++)
            arr[i] = new BathymetryValue(depth, uncertainty);
        return arr;
    }

    private static S102Dataset MakeDataset(
        params BathymetryCoverage[] coverages)
        => new()
        {
            HorizontalCRS = 4326,
            IssueDate = "2024-05-01",
            Coverages = coverages.Length == 0
                ? new[] { MakeCoverage() }
                : coverages,
        };

    // ----- R-1.1 -----

    [Fact]
    public void R1_1_Fires_When_Values_Length_Mismatches_Shape()
    {
        var coverage = MakeCoverage(rows: 2, cols: 3, values: FillDepths(5, 10f)); // expected 6
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);

        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-1.1");
        Assert.Equal(ValidationSeverity.Error, f.Severity);
        Assert.Equal(coverage.GroupPath, f.RelatedFeatureId);
    }

    [Fact]
    public void R1_1_Does_Not_Fire_When_Shape_Matches()
    {
        var coverage = MakeCoverage(rows: 2, cols: 3, values: FillDepths(6, 10f));
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-1.1");
    }

    // ----- R-2.1 -----

    [Fact]
    public void R2_1_Fires_On_NaN_Depth_Sentinel()
    {
        var values = FillDepths(4, 10f);
        values[1] = new BathymetryValue(float.NaN, 0.1f);
        values[2] = new BathymetryValue(float.PositiveInfinity, 0.1f);
        var coverage = MakeCoverage(rows: 2, cols: 2, values: values);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        var r21 = report.Findings.Where(x => x.RuleId == "S102-R-2.1").ToList();
        Assert.Equal(2, r21.Count);
        Assert.All(r21, f => Assert.Equal(ValidationSeverity.Error, f.Severity));
        Assert.Contains(r21, f => f.RelatedFeatureId == "/BathymetryCoverage/BathymetryCoverage.01[0,1]");
        Assert.Contains(r21, f => f.RelatedFeatureId == "/BathymetryCoverage/BathymetryCoverage.01[1,0]");
    }

    [Fact]
    public void R2_1_Does_Not_Fire_When_NoData_Is_Canonical_Sentinel()
    {
        var values = FillDepths(4, 10f);
        values[3] = new BathymetryValue(NoData, NoData);
        var coverage = MakeCoverage(rows: 2, cols: 2, values: values);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-2.1");
    }

    [Fact]
    public void R2_1_Does_Not_Flag_Finite_Out_Of_Range_Values()
    {
        // Conservative per design §6.1: finite values are addressed by R-5.1, not R-2.1.
        var values = FillDepths(4, 99_999_999f);
        var coverage = MakeCoverage(rows: 2, cols: 2, values: values);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-2.1");
    }

    // ----- R-3.1 -----

    [Theory]
    [InlineData(12345)]
    [InlineData(4269)]
    [InlineData(26918)]
    [InlineData(25832)]
    [InlineData(3857)]
    public void R3_1_Fires_On_A_Crs_Outside_Table_5_1(int code)
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = code,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-3.1");
        Assert.Equal(ValidationSeverity.Warning, f.Severity);
        Assert.Contains("Table 5-1", f.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4326)]
    [InlineData(32601)]
    [InlineData(32630)]
    [InlineData(32660)]
    [InlineData(32701)]
    [InlineData(32750)]
    [InlineData(32760)]
    [InlineData(5041)]
    [InlineData(5042)]
    public void R3_1_Does_Not_Fire_On_A_Table_5_1_Crs(int code)
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = code,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-3.1");
    }

    [Fact]
    public void R3_1_Does_Not_Fire_When_HorizontalCRS_Unset()
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = null,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-3.1");
    }

    // ----- R-3.2 -----

    [Fact]
    public void R3_2_Fires_On_Unparseable_IssueDate()
    {
        var dataset = new S102Dataset
        {
            IssueDate = "not-a-date",
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-3.2");
        Assert.Equal(ValidationSeverity.Warning, f.Severity);
    }

    [Theory]
    [InlineData("2024-05-01")]
    [InlineData("2024-05-01T12:00:00Z")]
    [InlineData("2024-05-01T12:00:00+02:00")]
    [InlineData("20260902")]                 // ISO 8601 basic format (S-100 Part 10c / NOAA S-102)
    [InlineData("20260902T105406Z")]
    [InlineData("20260902T105406+0000")]
    public void R3_2_Does_Not_Fire_On_Iso8601(string date)
    {
        var dataset = new S102Dataset
        {
            IssueDate = date,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-3.2");
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("20261301")]
    [InlineData("2026091")]
    [InlineData("02/09/2026")]
    public void R3_2_Fires_On_Malformed_Or_Impossible_Date(string date)
    {
        var dataset = new S102Dataset
        {
            IssueDate = date,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.Single(report.Findings, x => x.RuleId == "S102-R-3.2");
    }

    // ----- R-3.3 -----

    [Theory]
    [InlineData("105406+0000")]   // NOAA S-102 Ed 3: basic format with a UTC offset
    [InlineData("105406Z")]
    [InlineData("105406")]
    [InlineData("1054")]
    [InlineData("10:54:06Z")]
    [InlineData("10:54:06.437304")]
    [InlineData("10:54:06-05:00")]
    public void R3_3_Does_Not_Fire_On_Iso8601_Time(string time)
    {
        var dataset = new S102Dataset
        {
            IssueTime = time,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-3.3");
    }

    [Theory]
    [InlineData("25:00:00")]
    [InlineData("106006")]
    [InlineData("10:5406")]
    [InlineData("noon")]
    public void R3_3_Fires_On_Malformed_Time(string time)
    {
        var dataset = new S102Dataset
        {
            IssueTime = time,
            Coverages = new[] { MakeCoverage() },
        };

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-3.3");
        Assert.Equal(ValidationSeverity.Warning, f.Severity);
    }

    // ----- R-4.1 -----

    [Fact]
    public void R4_1_Fires_On_Out_Of_Range_Origin()
    {
        var coverage = MakeCoverage(originLat: 95.0, originLon: -1.0);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-4.1");
        Assert.Equal(ValidationSeverity.Error, f.Severity);
        Assert.Equal(coverage.GroupPath, f.RelatedFeatureId);
    }

    [Fact]
    public void R4_1_Does_Not_Fire_On_In_Range_Origin()
    {
        var dataset = MakeDataset(MakeCoverage(originLat: 50.0, originLon: -1.0));
        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-4.1");
    }

    // ----- R-4.2 -----

    [Fact]
    public void R4_2_Fires_When_Extent_Wraps_Antimeridian()
    {
        var coverage = MakeCoverage(
            rows: 2, cols: 10,
            originLat: 50.0, originLon: 179.0,
            spacingLat: 0.01, spacingLon: 1.0); // lonEnd = 179 + 9 = 188
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-4.2");
        Assert.Equal(ValidationSeverity.Error, f.Severity);
        Assert.NotNull(f.BoundingBox);
        Assert.Equal(coverage.GroupPath, f.RelatedFeatureId);
    }

    [Fact]
    public void R4_2_Does_Not_Fire_When_Extent_In_Range()
    {
        var dataset = MakeDataset(MakeCoverage(rows: 2, cols: 2, spacingLat: 0.01, spacingLon: 0.01));
        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-4.2");
    }

    // ----- R-4.1 / R-4.2 on projected CRSs -----

    // The NOAA Seattle tile 102US005SEAFL262247: WGS 84 / UTM 10N, 4 m grid, origin in metres.
    private static S102Dataset MakeUtmDataset(double originNorthing = 5_266_464.620518, double originEasting = 545_082.875728)
        => new()
        {
            HorizontalCRS = 32610,
            IssueDate = "20260902",
            IssueTime = "105406+0000",
            Coverages = new[]
            {
                MakeCoverage(
                    rows: 2088, cols: 1206,
                    originLat: originNorthing, originLon: originEasting,
                    spacingLat: 4.0, spacingLon: 4.0,
                    values: FillDepths(2088 * 1206, 10f)),
            },
        };

    [Fact]
    public void R4_Does_Not_Fire_On_Projected_Utm_Coverage_Without_Transform()
    {
        var report = S102DatasetRules.Default.Run(MakeUtmDataset());

        Assert.DoesNotContain(report.Findings, x => x.RuleId is "S102-R-3.2" or "S102-R-3.3" or "S102-R-4.1" or "S102-R-4.2");
    }

    [Fact]
    public void R4_Does_Not_Fire_On_Projected_Utm_Coverage_With_ProjNet_Transform()
    {
        var context = new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() };

        var report = S102DatasetRules.Default.Run(MakeUtmDataset(), context);

        Assert.DoesNotContain(report.Findings, x => x.RuleId is "S102-R-4.1" or "S102-R-4.2");
    }

    [Fact]
    public void R4_1_Fires_On_Projected_Coverage_With_Degrees_For_Metres()
    {
        // Geographic degrees written into a UTM dataset: easting -122 m is impossible.
        var report = S102DatasetRules.Default.Run(MakeUtmDataset(originNorthing: 47.55, originEasting: -122.4));

        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-4.1");
        Assert.Contains("easting", f.Message);
        Assert.DoesNotContain("[-90, 90]", f.Message);
    }

    [Fact]
    public void R4_2_Fires_On_Projected_Extent_Beyond_Utm_Northing()
    {
        var context = new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() };
        var dataset = new S102Dataset
        {
            HorizontalCRS = 32610,
            Coverages = new[]
            {
                // 4 km spacing × 2000 rows runs the far corner past 10 000 km northing.
                MakeCoverage(rows: 2000, cols: 2, originLat: 5_266_464.0, originLon: 545_082.0,
                    spacingLat: 4_000.0, spacingLon: 4.0, values: FillDepths(4000, 10f)),
            },
        };

        var report = S102DatasetRules.Default.Run(dataset, context);

        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-4.1");
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-4.2");
        Assert.Contains("northing", f.Message);
    }

    [Fact]
    public void R4_Does_Not_Check_Coverage_In_Unclassified_Crs()
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = 12345,
            Coverages = new[] { MakeCoverage(originLat: 5_266_464.0, originLon: 545_082.0) },
        };

        var report = S102DatasetRules.Default.Run(dataset);

        Assert.DoesNotContain(report.Findings, x => x.RuleId is "S102-R-4.1" or "S102-R-4.2");
    }

    [Fact]
    public void Real_Noaa_Utm_Fixture_Validates_Without_Georeferencing_Or_Date_Findings()
    {
        // NOAA Lake Erie tile: EPSG:32617, issueDate "20260126" (ISO 8601 basic).
        using var hdf5 = PureHdfFile.Open("TestData/102US004MI1CI262227.h5");
        var dataset = S102DatasetReader.Read(hdf5);
        Assert.Equal(32617, dataset.HorizontalCRS);

        var context = new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() };
        var report = S102DatasetRules.Default.Run(dataset, context);

        Assert.DoesNotContain(report.Findings, x => x.RuleId is "S102-R-3.2" or "S102-R-3.3" or "S102-R-4.1" or "S102-R-4.2");
    }

    // ----- R-5.1 -----

    [Fact]
    public void R5_1_Fires_Once_Per_Coverage_With_Out_Of_Range_Cells()
    {
        var values = FillDepths(4, 10f);
        values[0] = new BathymetryValue(-100f, 0.1f); // outside [-50, 12000]
        values[1] = new BathymetryValue(20_000f, 0.1f);
        var coverage = MakeCoverage(rows: 2, cols: 2, values: values);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-5.1");
        Assert.Equal(ValidationSeverity.Warning, f.Severity);
        Assert.Contains("2 non-NODATA depth value(s)", f.Message);
        Assert.Equal(coverage.GroupPath, f.RelatedFeatureId);
    }

    [Fact]
    public void R5_1_Does_Not_Fire_When_All_Depths_In_Range_Or_NoData()
    {
        var values = FillDepths(4, 10f);
        values[3] = new BathymetryValue(NoData, NoData);
        var coverage = MakeCoverage(rows: 2, cols: 2, values: values);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-R-5.1");
    }

    // ----- S102-PROJ-SCHEMA -----

    [Fact]
    public void ProjectionSchemaSurrogate_Body_Emits_Nothing()
    {
        var dataset = MakeDataset();
        var report = S102DatasetRules.Default.Run(dataset);
        Assert.DoesNotContain(report.Findings, x => x.RuleId == "S102-PROJ-SCHEMA");
    }

    // ----- Clean dataset & multi-coverage RelatedFeatureId -----

    [Fact]
    public void Clean_Dataset_Produces_Valid_Report()
    {
        var dataset = MakeDataset();
        var report = S102DatasetRules.Default.Run(dataset);
        Assert.True(report.IsValid, $"Expected no findings, got: {string.Join("; ", report.Findings.Select(f => f.RuleId))}");
        Assert.Equal(9, report.RulesEvaluated);
    }

    [Fact]
    public void Multi_Coverage_Findings_Carry_Per_Coverage_GroupPath()
    {
        var a = MakeCoverage(rows: 2, cols: 2, values: FillDepths(3, 10f), // length mismatch
            groupPath: "/BathymetryCoverage/BathymetryCoverage.01");
        var b = MakeCoverage(rows: 2, cols: 2, values: FillDepths(3, 10f),
            groupPath: "/BathymetryCoverage/BathymetryCoverage.02");
        var dataset = MakeDataset(a, b);

        var report = S102DatasetRules.Default.Run(dataset);
        var r11 = report.Findings.Where(x => x.RuleId == "S102-R-1.1").ToList();
        Assert.Equal(2, r11.Count);
        Assert.Contains(r11, f => f.RelatedFeatureId == a.GroupPath);
        Assert.Contains(r11, f => f.RelatedFeatureId == b.GroupPath);
    }

    [Fact]
    public void Coverage_Without_GroupPath_Falls_Back_To_Synthesised_Path()
    {
        var coverage = MakeCoverage(rows: 2, cols: 2, values: FillDepths(3, 10f), groupPath: null);
        var dataset = MakeDataset(coverage);

        var report = S102DatasetRules.Default.Run(dataset);
        var f = Assert.Single(report.Findings, x => x.RuleId == "S102-R-1.1");
        Assert.Equal("/BathymetryCoverage/BathymetryCoverage.01", f.RelatedFeatureId);
    }

    // ----- ConcatReports -----

    [Fact]
    public void ConcatReports_Rebadge_Keeps_Critical_Severity_And_ExpectedBy()
    {
        var a = new ValidationReport(
            [new ValidationFinding { RuleId = "A-1", Severity = ValidationSeverity.Critical, Message = "first" }],
            RulesEvaluated: 1,
            RulesWithFindings: 1);
        var b = new ValidationReport(
            [new ValidationFinding
            {
                RuleId = "S58-2000",
                Severity = ValidationSeverity.Error,
                Message = "second",
                ExpectedBy = "S-65 Annex C §4.8.10",
            }],
            RulesEvaluated: 1,
            RulesWithFindings: 1);

        var combined = ConcatReports.Concat(a, b, rebadgePrefix: "X/");

        Assert.Equal(ValidationSeverity.Critical, combined.Findings[0].Severity);
        Assert.Equal("X/S58-2000", combined.Findings[1].RuleId);
        Assert.Equal("S-65 Annex C §4.8.10", combined.Findings[1].ExpectedBy);
        Assert.Equal(new ValidationCounts(Critical: 1, Error: 0, Warning: 0, Info: 0, Expected: 1), combined.Counts);
    }

    [Fact]
    public void ConcatReports_Sums_Counters_And_Preserves_Order()
    {
        var a = new ValidationReport(
            [new ValidationFinding
            {
                RuleId = "A-1",
                Severity = ValidationSeverity.Error,
                Message = "first",
            }],
            RulesEvaluated: 2,
            RulesWithFindings: 1);

        var b = new ValidationReport(
            [
                new ValidationFinding { RuleId = "B-1", Severity = ValidationSeverity.Warning, Message = "second" },
                new ValidationFinding { RuleId = "B-2", Severity = ValidationSeverity.Info, Message = "third" }],
            RulesEvaluated: 3,
            RulesWithFindings: 2);

        var combined = ConcatReports.Concat(a, b);

        Assert.Equal(5, combined.RulesEvaluated);
        Assert.Equal(3, combined.RulesWithFindings);
        Assert.Equal(new[] { "A-1", "B-1", "B-2" }, combined.Findings.Select(f => f.RuleId).ToArray());
    }

    [Fact]
    public void ConcatReports_Rebadges_Second_Reports_Rule_Ids()
    {
        var a = new ValidationReport(
            [new ValidationFinding
            {
                RuleId = "S57-R-1.1",
                Severity = ValidationSeverity.Error,
                Message = "from pre",
            }],
            RulesEvaluated: 1,
            RulesWithFindings: 1);

        var b = new ValidationReport(
            [new ValidationFinding
            {
                RuleId = "S101-R-2.1",
                Severity = ValidationSeverity.Warning,
                Message = "from translated",
            }],
            RulesEvaluated: 1,
            RulesWithFindings: 1);

        var combined = ConcatReports.Concat(a, b, rebadgePrefix: "S101-as-S57/");

        Assert.Equal("S57-R-1.1", combined.Findings[0].RuleId);
        Assert.Equal("S101-as-S57/S101-R-2.1", combined.Findings[1].RuleId);
    }
}
