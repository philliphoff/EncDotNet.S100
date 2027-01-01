using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The dataset inspector explains each portrayal workaround in the language of
/// the user interface. The libraries keep the English reason, for the logs and MCP.
/// </summary>
public class PortrayalWorkaroundTextTests
{
    [Fact]
    public void Every_registered_workaround_has_its_reason_in_Strings()
    {
        var workarounds = S100Products.All
            .SelectMany(p => p.PortrayalProfile?.Workarounds ?? [])
            .DistinctBy(w => w.Id)
            .ToList();

        Assert.NotEmpty(workarounds);
        Assert.All(workarounds, w => Assert.Equal(w.Reason, Strings.WorkaroundReason(w.Id)));
    }

    [Fact]
    public void A_workaround_without_text_has_none()
        => Assert.Null(Strings.WorkaroundReason("s999.not-there"));
}
