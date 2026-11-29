using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Pipelines.Tests.Reference;

/// <summary>
/// A plain line in the probe results is a pen part with its colour, width
/// and dash, so the chart reference can draw it (#1750).
/// </summary>
public sealed class PenPartTests
{
    [Fact]
    public void A_pen_part_reads_as_its_pen()
    {
        var pen = Assert.IsType<PenUse>(PenUse.FromPart("pen:DEPCN,0.32,solid"));
        Assert.Equal(("DEPCN", 0.32, "solid"), (pen.Token, pen.Width, pen.Dash));

        var dashed = Assert.IsType<PenUse>(PenUse.FromPart("pen:CHGRD,0.64,dash"));
        Assert.Equal("dash", dashed.Dash);

        // Older results recorded a plain line without its pen: a grey line.
        var legacy = Assert.IsType<PenUse>(PenUse.FromPart("line:_simple_"));
        Assert.Equal(PenUse.UnknownColour, legacy.Token);

        Assert.Null(PenUse.FromPart("line:CBLSUB06"));
        Assert.Null(PenUse.FromPart("symbol:SAFCON00"));
        Assert.Null(PenUse.FromPart("pen:"));
    }

    [Fact]
    public async Task The_committed_S101_probes_record_plain_lines_as_pens()
    {
        using var source = Specification.CreatePortrayalCatalogueSource("S-101");
        await using var stream = await source.OpenAsync(RuleProbeStore.FileName, TestContext.Current.CancellationToken);
        var set = RuleProbeStore.Read(stream);

        Assert.DoesNotContain(set.FeatureTypes.SelectMany(f => f.Outcomes).SelectMany(o => o.Parts), p => p == "line:_simple_");
        var contour = Assert.Single(set.FeatureTypes, f => f.Code == "DepthContour");
        Assert.All(contour.Outcomes, o => Assert.Contains("pen:DEPCN,0.32,solid", o.Parts));
    }
}
