namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Reads XYZ text files (one point per line) and turns them into a
/// <see cref="SurveyGrid"/>, either as the regular grid the points lie on
/// or by binning scattered soundings with <see cref="SoundingBinner"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lines.</b> Each line is <c>x y z</c>, or <c>x y z uncertainty</c>,
/// separated by whitespace, commas or semicolons; x is the easting or
/// longitude and y the northing or latitude. Blank lines and lines that
/// start with <c>#</c> are skipped. The first other line may be a header
/// (any line that isn't all numbers); after it, every line must have
/// numbers only, and as many as the first data line: 3 or 4. A point whose
/// z is <c>NaN</c> is skipped.
/// </para>
/// <para>
/// <b>Two passes.</b> <see cref="Scan(string, CancellationToken)"/> reads the
/// file once for its extent, point count and lattice; the
/// <see cref="XyzScan"/> methods read it a second time to fill a grid. Lines
/// are streamed, so memory is proportional to the grid, not to the file.
/// </para>
/// <para>
/// <b>Lattice.</b> The points lie on a lattice when the distinct x values,
/// and the distinct y values, are each at least two and each within 5% of
/// a spacing of the nodes <c>min + k * spacing</c>, where the spacing is
/// the span divided by the whole number of smallest gaps that fits in it;
/// when there are at least as many nodes as points and no more than ten
/// times as many; and when there are no more than 262,144 distinct values
/// on each axis. Two points on one node are found only on the second pass.
/// </para>
/// </remarks>
public static class XyzReader
{
    /// <summary>
    /// The largest offset of a coordinate from its lattice node, as a
    /// fraction of the spacing, for the points to count as a lattice.
    /// </summary>
    public const double LatticeTolerance = 0.05;

    /// <summary>The most distinct x or y values a lattice can have; more and the points are scattered.</summary>
    public const int MaxDistinctCoordinates = 262_144;

    /// <summary>The least fraction of a lattice's nodes the points must fill: one in ten.</summary>
    public const double MinLatticeOccupancy = 0.1;

    internal const string Format = "XYZ";

    /// <summary>Scans an XYZ file, and reads its sidecar <c>.prj</c>, if any.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The scan, which reads the file again to make a grid.</returns>
    /// <exception cref="GridFileFormatException">A line is malformed, or the file has no points.</exception>
    public static XyzScan Scan(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var (text, epsg) = PrjFile.Read(path);
        return Scan(() => File.OpenText(path), text, epsg, cancellationToken);
    }

    /// <summary>
    /// Scans XYZ text. <paramref name="open"/> is called once now and once
    /// more for each grid made from the scan, and must return the same text
    /// each time.
    /// </summary>
    /// <param name="open">Opens the text; the reader is disposed after use.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The scan.</returns>
    /// <exception cref="GridFileFormatException">A line is malformed, or the text has no points.</exception>
    public static XyzScan Scan(Func<TextReader> open, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(open);
        return Scan(open, null, null, cancellationToken);
    }

    private static XyzScan Scan(Func<TextReader> open, string? prjText, int? prjEpsg, CancellationToken cancellationToken)
    {
        long count = 0;
        int columns = 0;
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        HashSet<double>? xs = [];
        HashSet<double>? ys = [];
        foreach (var point in ReadPoints(open, cancellationToken))
        {
            columns = point.Columns;
            count++;
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
            if (xs is not null && ys is not null)
            {
                xs.Add(point.X);
                ys.Add(point.Y);
                if (xs.Count > MaxDistinctCoordinates || ys.Count > MaxDistinctCoordinates)
                {
                    // Scattered: stop collecting.
                    xs = null;
                    ys = null;
                }
            }
        }

        if (count == 0)
        {
            throw new GridFileFormatException(Format, null, "The file has no points.");
        }

        return new XyzScan(open)
        {
            PointCount = count,
            HasUncertainty = columns == 4,
            MinX = minX,
            MinY = minY,
            MaxX = maxX,
            MaxY = maxY,
            Lattice = xs is not null && ys is not null ? FindLattice(xs, ys, count) : null,
            HorizontalCrs = prjEpsg,
            HorizontalReferenceSystem = prjText,
        };
    }

    /// <summary>The lattice the distinct coordinates lie on, or <c>null</c>.</summary>
    internal static XyzLattice? FindLattice(IReadOnlyCollection<double> xs, IReadOnlyCollection<double> ys, long pointCount)
    {
        if (FitAxis(xs) is not { } x || FitAxis(ys) is not { } y)
        {
            return null;
        }

        long nodes = (long)x.Count * y.Count;
        if (nodes > SurveyGrid.MaxCells || pointCount > nodes || pointCount < nodes * MinLatticeOccupancy)
        {
            return null;
        }

        return new XyzLattice(x.Origin, y.Origin, x.Spacing, y.Spacing, x.Count, y.Count);
    }

    private static (double Origin, double Spacing, int Count)? FitAxis(IReadOnlyCollection<double> values)
    {
        if (values.Count < 2)
        {
            return null;
        }

        var sorted = values.Order().ToArray();
        double smallestGap = double.PositiveInfinity;
        for (int i = 1; i < sorted.Length; i++)
        {
            smallestGap = Math.Min(smallestGap, sorted[i] - sorted[i - 1]);
        }

        double min = sorted[0];
        double span = sorted[^1] - min;
        double intervals = Math.Round(span / smallestGap);
        if (!double.IsFinite(intervals) || intervals < 1 || intervals >= SurveyGrid.MaxCells)
        {
            return null;
        }

        double spacing = span / intervals;
        foreach (double value in sorted)
        {
            double position = (value - min) / spacing;
            if (Math.Abs(position - Math.Round(position)) > LatticeTolerance)
            {
                return null;
            }
        }

        return (min, spacing, (int)intervals + 1);
    }

    /// <summary>Streams the points of XYZ text, skipping comments, a header and NaN depths.</summary>
    internal static IEnumerable<XyzPoint> ReadPoints(Func<TextReader> open, CancellationToken cancellationToken)
    {
        using var reader = open();
        long lineNumber = 0;
        int columns = 0;
        bool seenLine = false;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if ((lineNumber & 0xFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var parsed = ParseLine(line, lineNumber, ref columns, ref seenLine);
            if (parsed is { } point)
            {
                yield return point;
            }
        }
    }

    private static XyzPoint? ParseLine(string line, long lineNumber, ref int columns, ref bool seenLine)
    {
        var span = line.AsSpan().Trim();
        if (span.IsEmpty || span[0] == '#')
        {
            return null;
        }

        Span<Range> tokens = stackalloc Range[5];
        int count = GridText.Split(span, tokens, commas: true);
        Span<double> values = stackalloc double[5];
        bool numeric = true;
        for (int i = 0; i < Math.Min(count, tokens.Length) && numeric; i++)
        {
            numeric = GridText.TryParse(span[tokens[i]], out values[i]);
        }

        bool first = !seenLine;
        seenLine = true;
        if (!numeric)
        {
            if (first)
            {
                // A header line, such as "x,y,z" or "Easting Northing Depth".
                return null;
            }

            throw new GridFileFormatException(Format, lineNumber, $"'{line.Trim()}' isn't all numbers.");
        }

        if (count is < 3 or > 4)
        {
            throw new GridFileFormatException(Format, lineNumber, $"'{line.Trim()}' has {count} values; an XYZ line has 3 (x y z) or 4 (x y z uncertainty).");
        }

        if (columns == 0)
        {
            columns = count;
        }
        else if (count != columns)
        {
            throw new GridFileFormatException(Format, lineNumber, $"'{line.Trim()}' has {count} values; the lines before it have {columns}.");
        }

        if (!double.IsFinite(values[0]) || !double.IsFinite(values[1]) || double.IsInfinity(values[2]))
        {
            throw new GridFileFormatException(Format, lineNumber, $"'{line.Trim()}' has an x, y or z that isn't a finite number.");
        }

        return double.IsNaN(values[2])
            ? null
            : new XyzPoint(lineNumber, values[0], values[1], values[2], count == 4 ? values[3] : double.NaN, count);
    }

    /// <summary>One point of an XYZ file, as written (z not yet converted to depth).</summary>
    internal readonly record struct XyzPoint(long LineNumber, double X, double Y, double Z, double Uncertainty, int Columns);
}
