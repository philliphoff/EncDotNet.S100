using Avalonia.Controls;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>How a row of segments shares its width when a translation's labels are longer.</summary>
public class SegmentPanelTests
{
    [Fact]
    public void Segments_are_equal_while_every_label_fits()
        => Assert.Equal([100, 100, 100], Assert.Single(SegmentPanel.Rows([40, 100, 60], 300)));

    [Fact]
    public void A_long_label_gets_the_room_it_needs_and_the_rest_is_shared()
        => Assert.Equal([60, 160, 80], Assert.Single(SegmentPanel.Rows([40, 140, 60], 300)));

    [Fact]
    public void Labels_that_dont_fit_on_one_row_go_on_two()
    {
        var rows = SegmentPanel.Rows([80, 120, 90], 200);

        Assert.Equal(2, rows.Count);
        Assert.Equal([80, 120], rows[0]);
        Assert.Equal([200], rows[1]);
    }

    [Fact]
    public void Labels_that_dont_fit_on_two_rows_either_shrink_on_one()
        => Assert.Equal([50, 100], Assert.Single(SegmentPanel.Rows([100, 200], 150)));

    [Fact]
    public void No_segments_need_no_rows() => Assert.Empty(SegmentPanel.Rows([], 100));

    [AvaloniaFact]
    public void A_hidden_segment_takes_no_room()
    {
        var hidden = new Border { Width = 50, IsVisible = false };
        var first = new Border { MinWidth = 20, Height = 10 };
        var second = new Border { MinWidth = 150, Height = 10 };
        using var host = ViewHost.Show(new SegmentPanel { Children = { first, hidden, second } }, width: 200, height: 40);
        host.Settle();

        Assert.Equal(35, first.Bounds.Width);
        Assert.Equal((35, 165), (second.Bounds.X, second.Bounds.Width));
    }
}
