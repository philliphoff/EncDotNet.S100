using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Datasets panel's by-source tree with a source of hundreds of datasets:
/// only the rows on screen are built, and selecting, scrolling and the arrow
/// keys work as if all of them were.
/// </summary>
public sealed class DatasetsTreeViewTests
{
    private const int Cells = 300;

    private static ViewHost Show(DatasetsViewModel datasets)
        => ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);

    /// <summary>A source of <paramref name="cells"/> datasets, then a loose dataset.</summary>
    private static (DatasetsViewModel Datasets, ExchangeSetHeader Header, DatasetEntry Loose) Create(int cells = Cells)
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var loose = datasets.Add("/data/LOOSE.000", "S-57");
        return (datasets, AddSource(datasets, "US5A", cells), loose);
    }

    private static ExchangeSetHeader AddSource(DatasetsViewModel datasets, string prefix, int cells = Cells)
    {
        var source = new EmptyAssetSource();
        var header = datasets.RegisterExchangeSetHeader(source, "/data/" + prefix, null, null, cells, _ => { });
        datasets.AddRangeFromExchangeSet([.. Enumerable.Range(0, cells)
            .Select(i => new ExchangeSetCellRegistration(source, $"{prefix}{i:D3}.000", "S-57", $"{prefix}{i:D3}"))]);
        return header;
    }

    private static List<TreeViewItem> Rows(ViewHost host) =>
        [.. host.All<TreeViewItem>().Where(r => r.IsEffectivelyVisible && r.DataContext is not null)];

    private static TreeViewItem Row(ViewHost host, object item) => host.Find<TreeViewItem>(r => ReferenceEquals(r.DataContext, item));

    private static ScrollViewer Scroller(ViewHost host) =>
        host.Find<TreeView>("Datasets.Sources").GetVisualDescendants().OfType<ScrollViewer>().First();

    private static void AssertOnScreen(ViewHost host, object item)
    {
        var scroller = Scroller(host);
        var header = Row(host, item).GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PART_Header");
        var top = header.TranslatePoint(default, scroller)!.Value.Y;
        Assert.InRange(top, -1, scroller.Bounds.Height - header.Bounds.Height + 1);
    }

    private static void AssertOnlySelected(ViewHost host, DatasetsViewModel datasets, object item)
    {
        Assert.Same(item, datasets.SelectedSourceNode);
        Assert.All(Rows(host), r => Assert.Equal(ReferenceEquals(r.DataContext, item), r.IsSelected));
    }

    [AvaloniaFact]
    public void Only_the_rows_on_screen_are_built()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);

        Assert.Equal(Cells, header.Datasets.Count);
        Assert.InRange(Rows(host).Count, 5, 60);
    }

    [AvaloniaFact]
    public void Arrow_keys_walk_through_every_row_and_back()
    {
        const int cells = 60; // about three screens
        var (datasets, header, loose) = Create(cells);
        using var host = Show(datasets);
        host.Click(Row(host, header.Datasets[0]).GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PART_Header"));
        Assert.Same(header.Datasets[0], datasets.SelectedSourceNode);

        for (var i = 1; i < cells; i++)
        {
            host.Press(PhysicalKey.ArrowDown);
            Assert.Same(header.Datasets[i], datasets.SelectedSourceNode);
        }
        AssertOnScreen(host, header.Datasets[^1]);
        host.Press(PhysicalKey.ArrowDown);
        AssertOnlySelected(host, datasets, loose);

        for (var i = cells - 1; i >= 0; i--)
        {
            host.Press(PhysicalKey.ArrowUp);
            Assert.Same(header.Datasets[i], datasets.SelectedSourceNode);
        }
        host.Press(PhysicalKey.ArrowUp);
        AssertOnlySelected(host, datasets, header);
    }

    [AvaloniaFact]
    public void Scrolling_away_and_back_keeps_the_selection_and_the_scroll_position()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);
        var cell = header.Datasets[2];
        host.Click(Row(host, cell).GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PART_Header"));
        var scroller = Scroller(host);
        var bottom = scroller.Extent.Height;

        // Away and back in steps, so rows are reused for other datasets.
        for (var y = 0.0; y < bottom; y += 300)
            ScrollTo(y);
        for (var y = bottom; y >= 0; y -= 300)
            ScrollTo(y);
        ScrollTo(0);

        AssertOnlySelected(host, datasets, cell);

        void ScrollTo(double y)
        {
            scroller.Offset = new Vector(0, y);
            host.Settle();
            Assert.Same(cell, datasets.SelectedSourceNode);
            Assert.All(Rows(host), r => Assert.Equal(ReferenceEquals(r.DataContext, cell), r.IsSelected));
        }
    }

    [AvaloniaFact]
    public void Scrolling_to_where_the_selected_row_appears_does_not_jump_to_it()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);
        datasets.SelectDataset(header.Datasets[100]);
        host.Settle();
        var scroller = Scroller(host);
        var selectedAt = scroller.Offset.Y;
        scroller.Offset = default;
        host.Settle();

        // The selected row is just cut off at the top.
        var target = selectedAt + scroller.Viewport.Height - 10;
        scroller.Offset = new Vector(0, target);
        host.Settle();

        Assert.InRange(scroller.Offset.Y, target - 60, target + 60);
    }

    [AvaloniaFact]
    public void The_arrow_keys_work_after_the_selected_row_is_scrolled_off_screen()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);
        host.Click(Row(host, header.Datasets[3]).GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PART_Header"));

        Scroller(host).ScrollToEnd();
        host.Settle();
        host.Press(PhysicalKey.ArrowUp);
        AssertOnlySelected(host, datasets, header.Datasets[2]);
        AssertOnScreen(host, header.Datasets[2]);

        Scroller(host).ScrollToEnd();
        host.Settle();
        host.Press(PhysicalKey.ArrowDown);
        AssertOnlySelected(host, datasets, header.Datasets[3]);
        AssertOnScreen(host, header.Datasets[3]);
    }

    [AvaloniaFact]
    public void A_dataset_selected_elsewhere_is_scrolled_to()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);

        datasets.SelectDataset(header.Datasets[250]);
        host.Settle();
        AssertOnlySelected(host, datasets, header.Datasets[250]);
        AssertOnScreen(host, header.Datasets[250]);

        datasets.SelectDataset(header.Datasets[10]);
        host.Settle();
        AssertOnScreen(host, header.Datasets[10]);
    }

    [AvaloniaFact]
    public void The_panel_opens_at_the_selected_dataset()
    {
        var (datasets, header, _) = Create();
        datasets.SelectDataset(header.Datasets[250]);

        using var host = Show(datasets);
        host.Settle();

        AssertOnlySelected(host, datasets, header.Datasets[250]);
        AssertOnScreen(host, header.Datasets[250]);
    }

    [AvaloniaFact]
    public void Adding_a_source_keeps_the_selection_and_the_collapsed_sources()
    {
        var (datasets, header, _) = Create();
        using var host = Show(datasets);
        Row(host, header).IsExpanded = false;
        datasets.SelectedSourceNode = header;
        host.Settle();

        var added = AddSource(datasets, "US4B");
        host.Settle();

        Assert.False(Row(host, header).IsExpanded);
        Assert.True(Row(host, added).IsExpanded);
        AssertOnlySelected(host, datasets, header);
    }

    private sealed class EmptyAssetSource : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());
        public void Dispose() { }
    }
}
