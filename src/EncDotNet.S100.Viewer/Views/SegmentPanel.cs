using Avalonia;
using Avalonia.Controls;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// Lays out the segments of a segmented control. They are in one row and
/// equally wide while every label fits its share. A translated label can be
/// longer than that: then each segment is as wide as its own label, and the
/// space left over is shared out. Labels that don't fit in one row go on two,
/// so that none is cut off.
/// </summary>
internal sealed class SegmentPanel : Panel
{
    private double[] _desired = [];

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var child in Children)
            child.Measure(unbounded);

        Control[] shown = [.. Children.Where(c => c.IsVisible)];
        _desired = [.. shown.Select(c => c.DesiredSize.Width)];
        if (shown.Length == 0)
            return default;

        var width = Math.Min(_desired.Max() * shown.Length, availableSize.Width);
        var rows = Rows(_desired, width);
        return new Size(width, shown.Max(c => c.DesiredSize.Height) * rows.Count);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        Control[] shown = [.. Children.Where(c => c.IsVisible)];
        if (shown.Length != _desired.Length || shown.Length == 0)
            return finalSize;

        var rows = Rows(_desired, finalSize.Width);
        var height = finalSize.Height / rows.Count;
        var index = 0;
        for (var row = 0; row < rows.Count; row++)
        {
            var x = 0.0;
            foreach (var width in rows[row])
            {
                shown[index++].Arrange(new Rect(x, row * height, width, height));
                x += width;
            }
        }

        return finalSize;
    }

    /// <summary>The width of each segment, row by row, in a panel <paramref name="width"/> wide.</summary>
    /// <param name="desired">The width each segment's label needs.</param>
    /// <param name="width">The panel's width.</param>
    internal static IReadOnlyList<double[]> Rows(IReadOnlyList<double> desired, double width)
    {
        ArgumentNullException.ThrowIfNull(desired);
        if (desired.Count == 0)
            return [];

        // Room for rounding, so that a panel as wide as its labels keeps them on one row.
        const double tolerance = 0.5;
        if (desired.Sum() > width + tolerance && desired.Count > 1)
        {
            var first = (desired.Count + 1) / 2;
            double[] top = [.. desired.Take(first)];
            double[] bottom = [.. desired.Skip(first)];
            if (top.Sum() <= width + tolerance && bottom.Sum() <= width + tolerance)
                return [Row(top, width), Row(bottom, width)];
        }

        return [Row(desired, width)];
    }

    private static double[] Row(IReadOnlyList<double> desired, double width)
    {
        var share = width / desired.Count;
        if (desired.Max() <= share)
            return [.. desired.Select(_ => share)];

        var total = desired.Sum();
        return total <= width
            ? [.. desired.Select(d => d + (width - total) / desired.Count)]
            : [.. desired.Select(d => d * width / total)];
    }
}
