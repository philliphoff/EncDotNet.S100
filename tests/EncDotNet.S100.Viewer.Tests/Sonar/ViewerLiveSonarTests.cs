using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.McpTools.Groups;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>The sonar tools (#2140) over SoundCharts' own sonar.</summary>
public sealed class ViewerLiveSonarTests
{
    private static ViewerLiveSonar Adapter(SonarRig rig) => new(rig.Service, rig.Time, () => null);

    private static T Value<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var e) ? e.Message : "");
        return value!;
    }

    [Fact]
    public void Status_is_the_panels()
    {
        using var rig = SonarRig.Running();

        var status = Value(new GetSonarStatusTool(Adapter(rig)).Invoke());

        Assert.Equal(("running", "simulator", "waterline"), (status.Status, status.Source, status.VerticalReference));
        Assert.NotNull(status.LastPingAt);
        Assert.InRange(status.Time - status.LastPingAt.Value, TimeSpan.Zero, TimeSpan.FromSeconds(2));
        Assert.True(status.Bounds?.NorthLatitude > SonarRig.Start.Latitude);
        Assert.InRange(status.CellSizeOnGroundMeters ?? 0, 3.9, 4);
        Assert.Null(status.WaterLevel);
    }

    [Fact]
    public void Status_says_which_water_level_reduced_the_depths()
    {
        using var rig = SonarRig.Running(c => c with { Vertical = EncDotNet.S100.DynamicSources.Sonar.SonarVerticalReductionMode.ReduceToChartDatum });

        var status = Value(new GetSonarStatusTool(Adapter(rig)).Invoke());

        Assert.Equal(("vertical_datum", SonarRig.Mllw), (status.VerticalReference, status.VerticalDatum?.Code));
        Assert.Equal(("applied", "104TEST", 2), (status.WaterLevel?.Status, status.WaterLevel?.DatasetId, status.WaterLevel?.HeightMeters));
    }

    [Fact]
    public void Off_and_a_failure_are_told_apart()
    {
        using var rig = new SonarRig();
        Assert.Equal("off", Value(new GetSonarStatusTool(Adapter(rig)).Invoke()).Status);

        rig.ReportPosition();
        rig.State.Update(c => c.WithInput(SonarRig.Sonar("1") with { Address = "somewhere" }) with { IsOn = true });
        rig.Run(1);

        var failed = Value(new GetSonarStatusTool(Adapter(rig)).Invoke());
        Assert.Equal(("input_failed", "live"), (failed.Status, failed.Source));
        Assert.Null(failed.LastPingAt);
    }

    [Fact]
    public void Findings_and_samples_are_the_look_aheads_the_panel_shows()
    {
        using var rig = SonarRig.Running();
        rig.Service.AddSimulatedShoal();
        rig.Run(5);
        var sonar = Adapter(rig);

        var listed = Value(new ListSonarFindingsTool(sonar).Invoke());

        var shown = rig.Service.Current.Report?.Findings ?? [];
        Assert.Equal(
            shown.Select(f => f.Kind == LookAheadFindingKind.UkcBreach ? "ukc_breach" : "chart_discrepancy"),
            listed.Findings.Select(f => f.Kind));
        Assert.Equal(2, listed.Findings.Count);
        Assert.Equal((double)rig.State.Current.Draught, listed.DraughtMeters);
        foreach (var finding in listed.Findings)
        {
            var sample = Value(new SampleSonarDepthTool(sonar).Invoke(new(finding.Position.Latitude, finding.Position.Longitude)));
            Assert.Equal(finding.ObservedDepthMeters, sample.ObservedDepthMeters);
            Assert.Equal(finding.DifferenceMeters, sample.DifferenceMeters);
            Assert.Equal(22, sample.AdjustedChartedDepthMeters);
        }
    }

    [Fact]
    public void Nothing_is_sampled_outside_the_swath()
    {
        using var rig = SonarRig.Running();

        var result = new SampleSonarDepthTool(Adapter(rig)).Invoke(Wgs84Geodesy.GeodesicDestination(SonarRig.Start, 180, 2000));

        Assert.True(result.TryGetError(out var error));
        Assert.IsType<NoSonarDepth>(error);
    }
}
