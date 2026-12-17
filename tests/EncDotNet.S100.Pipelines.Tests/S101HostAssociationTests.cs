using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Pins the two ways the generic Lua host (S-100 Part 13 §13-8.2) answers
/// S-101 association queries differently from the S-101 host it replaced
/// (#2088, #2115), on the synthetic cell built by
/// <see cref="S101HostAssociationFixture"/>: spatial records return their
/// information associations, and feature associations are filtered by the
/// role the rule names. <see cref="PortrayalSnapshotTests"/> pins the whole
/// display list of the same cell.
/// </summary>
public sealed class S101HostAssociationTests
{
    /// <summary>The bundled S-101 catalogue editions.</summary>
    public static TheoryData<string> Editions
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var version in Specification.GetCatalogueVersions("S-101"))
                data.Add(version.ToString());
            return data;
        }
    }

    [Fact]
    public void Committed_fixture_matches_its_generator()
    {
        // Rerun with S100_UPDATE_PORTRAYAL_SNAPSHOTS=1 to rewrite the cell
        // after changing the generator, then update the portrayal snapshots.
        var path = FixturePath();
        var expected = S101HostAssociationFixture.Encode();
        if (Environment.GetEnvironmentVariable(PortrayalSnapshotTests.UpdateVariable) is "1" or "true")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllBytes(path, expected);
            return;
        }

        Assert.True(File.Exists(path), $"No fixture at {path}. Run with {PortrayalSnapshotTests.UpdateVariable}=1 to write it.");
        Assert.Equal(expected, File.ReadAllBytes(path));
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public async Task Low_accuracy_spatial_quality_on_a_curve_dashes_the_depth_contour(string edition)
    {
        // DEPCNT03: a curve whose SpatialQuality (SpatialAssociation /
        // theQualityInformation) has qualityOfHorizontalMeasurement other than
        // 1, 10 or 11 is drawn with a dashed DEPCN line (S-52 PL DEPCNT03).
        // The S-101 host before #2088 returned no information associations
        // for spatial records, so both contours were solid.
        var emitted = await PortrayAsync(edition);

        // PortrayalModel.lua SimpleLineStyle writes a dashed line as
        // "Dash:0,3.6;LineStyle:_simple_,5.4,..." and a solid one as
        // "LineStyle:_simple_,,...".
        Assert.Contains("Dash:0,3.6;LineStyle:_simple_,5.4,0.32,DEPCN", ContourLines(emitted, S101HostAssociationFixture.LowAccuracyContourId), StringComparison.Ordinal);
        var surveyed = ContourLines(emitted, S101HostAssociationFixture.SurveyedContourId);
        Assert.Contains("LineStyle:_simple_,,0.32,DEPCN", surveyed, StringComparison.Ordinal);
        Assert.DoesNotContain("Dash:", surveyed, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public async Task Role_filtered_structure_equipment_query_keeps_the_light_description_on_the_light(string edition)
    {
        // PortrayalModel.lua AddTextInstruction asks the light for its
        // StructureEquipment / theEquipment associations: only the fog signal,
        // which has no TextPlacement. The S-101 host before #2088 ignored the
        // role, also returned the pile (theStructure) and moved the light's
        // description to the pile's TextPlacement.
        var emitted = await PortrayAsync(edition);

        var lightText = emitted.Where(e => HasText(e, "Fl G")).Select(e => e.FeatureRef).ToList();
        Assert.Equal([S101HostAssociationFixture.LightId.ToString(CultureInfo.InvariantCulture)], lightText);
        Assert.DoesNotContain(
            emitted,
            e => e.FeatureRef == S101HostAssociationFixture.TextPlacementId.ToString(CultureInfo.InvariantCulture)
                && e.InstructionString.Contains("TextInstruction:", StringComparison.Ordinal));
    }

    private static bool HasText(EmittedInstruction instruction, string text) =>
        instruction.InstructionString.Contains("TextInstruction:" + text, StringComparison.Ordinal);

    private static string ContourLines(IReadOnlyList<EmittedInstruction> emitted, uint featureId)
    {
        var id = featureId.ToString(CultureInfo.InvariantCulture);
        var lines = emitted
            .Where(e => e.FeatureRef == id && e.InstructionString.Contains("LineInstruction:", StringComparison.Ordinal))
            .Select(e => e.InstructionString)
            .ToList();
        Assert.NotEmpty(lines);
        return string.Join('\n', lines);
    }

    private static async Task<IReadOnlyList<EmittedInstruction>> PortrayAsync(string edition)
    {
        var version = SpecVersion.Parse(edition);
        var dataset = S101Dataset.Open(FixturePath());

        await using var fcStream = Specification.TryOpenFeatureCatalogue("S-101", version)
            ?? throw new InvalidOperationException($"S-101 feature catalogue {edition} not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);

        using var pcSource = Specification.CreatePortrayalCatalogueSource("S-101", version);
        var pcProvider = await PortrayalCatalogueProvider.OpenAsync(pcSource);
        var catalogue = new VectorPortrayalCatalogue(pcProvider, "S-101");
        await catalogue.SwitchPaletteAsync(PaletteType.Day);

        var executor = S101LuaPortrayal.CreateRuleExecutor(TestLuaEngine.Create(), dataset, catalogue, fc);
        return await executor.ExecuteRawAsync(MarinerSettings.Default);
    }

    private static string FixturePath([CallerFilePath] string callerFilePath = "") =>
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(callerFilePath) ?? ".", "..", "datasets", S101HostAssociationFixture.RelativePath));
}
