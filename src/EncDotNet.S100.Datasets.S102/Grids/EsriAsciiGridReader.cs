using System.Globalization;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Reads an ESRI ASCII grid (Arc/Info ASCII Grid, <c>.asc</c>) into a
/// <see cref="SurveyGrid"/>.
/// </summary>
/// <remarks>
/// <para>
/// The header is one <c>key value</c> pair per line, keys in any case:
/// <c>ncols</c>, <c>nrows</c>, <c>xllcorner</c> or <c>xllcenter</c>,
/// <c>yllcorner</c> or <c>yllcenter</c>, <c>cellsize</c> (or <c>dx</c> and
/// <c>dy</c>) and an optional <c>NODATA_value</c>. The header ends at the
/// first line that starts with a number. The values follow, whitespace
/// separated over any number of lines, row by row from the northern row.
/// </para>
/// <para>
/// The reader flips the rows so row 0 is the southern row, and moves a
/// <c>xllcorner</c>/<c>yllcorner</c> origin half a cell in, so the origin is
/// the south-west cell centre as in S-102. A value equal to
/// <c>NODATA_value</c>, or <c>NaN</c>, has no depth.
/// </para>
/// <para>
/// The format states neither a CRS nor a sign. The path overload reads a
/// sidecar <c>.prj</c> file and identifies its CRS when it can; the caller
/// gives the sign as a <see cref="ZPositive"/>.
/// </para>
/// </remarks>
public static class EsriAsciiGridReader
{
    private const string Format = "ESRI ASCII grid";

    private static readonly string[] Keys = ["ncols", "nrows", "xllcorner", "xllcenter", "yllcorner", "yllcenter", "cellsize", "dx", "dy", "nodata_value"];

    /// <summary>Reads a grid file and its sidecar <c>.prj</c>, if any.</summary>
    /// <param name="path">The <c>.asc</c> file.</param>
    /// <param name="positive">Whether the file's values are elevations (up) or depths (down).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down.</returns>
    /// <exception cref="GridFileFormatException">The header or the values are malformed.</exception>
    public static SurveyGrid Read(string path, ZPositive positive, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SurveyGrid grid;
        using (var reader = File.OpenText(path))
        {
            grid = Read(reader, positive, cancellationToken);
        }

        var (text, epsg) = PrjFile.Read(path);
        return text is null ? grid : new SurveyGrid
        {
            Rows = grid.Rows,
            Columns = grid.Columns,
            OriginX = grid.OriginX,
            OriginY = grid.OriginY,
            SpacingX = grid.SpacingX,
            SpacingY = grid.SpacingY,
            Depth = grid.Depth,
            HorizontalCrs = epsg,
            HorizontalReferenceSystem = text,
        };
    }

    /// <summary>Reads a grid from text. There's no <c>.prj</c>, so the grid has no CRS.</summary>
    /// <param name="reader">The text.</param>
    /// <param name="positive">Whether the values are elevations (up) or depths (down).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down.</returns>
    /// <exception cref="GridFileFormatException">The header or the values are malformed.</exception>
    public static SurveyGrid Read(TextReader reader, ZPositive positive, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var header = new Dictionary<string, double>(StringComparer.Ordinal);
        Span<Range> tokens = stackalloc Range[3];
        long lineNumber = 0;
        string? line;
        while (true)
        {
            line = reader.ReadLine();
            lineNumber++;
            if (line is null)
            {
                throw new GridFileFormatException(Format, null, "The file has a header but no values.");
            }

            int count = GridText.Split(line, tokens, commas: false);
            if (count == 0)
            {
                continue;
            }

            var first = line.AsSpan()[tokens[0]];
            if (GridText.TryParse(first, out _))
            {
                break;
            }

            var key = first.ToString().ToLowerInvariant();
            if (!Keys.Contains(key))
            {
                throw new GridFileFormatException(Format, lineNumber, $"'{first}' isn't an ESRI ASCII grid header key.");
            }

            if (count != 2 || !GridText.TryParse(line.AsSpan()[tokens[1]], out double value) || !double.IsFinite(value))
            {
                throw new GridFileFormatException(Format, lineNumber, $"The header line '{line.Trim()}' isn't a key and one number.");
            }

            if (!header.TryAdd(key, value))
            {
                throw new GridFileFormatException(Format, lineNumber, $"The header gives {key} twice.");
            }
        }

        var layout = Layout(header);
        int rows = layout.Rows;
        int columns = layout.Columns;
        double? noData = header.TryGetValue("nodata_value", out double nd) ? nd : null;

        var depth = new float[(long)rows * columns];
        long total = depth.LongLength;
        long read = 0;
        Span<Range> valueTokens = stackalloc Range[64];
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var span = line.AsSpan();
            int offset = 0;
            while (true)
            {
                int count = GridText.Split(span[offset..], valueTokens, commas: false);
                int stored = Math.Min(count, valueTokens.Length);
                for (int t = 0; t < stored; t++)
                {
                    var token = span[offset..][valueTokens[t]];
                    if (read == total)
                    {
                        throw new GridFileFormatException(Format, lineNumber, $"The file has more than the {total} values the header gives ({rows} rows x {columns} columns).");
                    }

                    if (!GridText.TryParse(token, out double value))
                    {
                        throw new GridFileFormatException(Format, lineNumber, $"'{token}' isn't a number.");
                    }

                    // The file is north-first; S-102 row 0 is south.
                    long fileRow = read / columns;
                    long column = read % columns;
                    long index = ((rows - 1 - fileRow) * columns) + column;
                    depth[index] = double.IsNaN(value) || value == noData ? float.NaN : SurveyGrid.ToDepth(value, positive);
                    read++;
                }

                if (count <= valueTokens.Length)
                {
                    break;
                }

                // More tokens than fit: continue after the last one stored.
                offset += valueTokens[stored - 1].End.Value;
            }

            line = reader.ReadLine();
            lineNumber++;
        }
        while (line is not null);

        if (read < total)
        {
            throw new GridFileFormatException(Format, null, $"The file has {read} values; the header gives {rows} rows x {columns} columns ({total}).");
        }

        return new SurveyGrid
        {
            Rows = rows,
            Columns = columns,
            OriginX = layout.OriginX,
            OriginY = layout.OriginY,
            SpacingX = layout.SpacingX,
            SpacingY = layout.SpacingY,
            Depth = depth,
        };
    }

    private static (int Rows, int Columns, double OriginX, double OriginY, double SpacingX, double SpacingY) Layout(Dictionary<string, double> header)
    {
        int columns = Count(header, "ncols");
        int rows = Count(header, "nrows");
        if ((long)rows * columns > SurveyGrid.MaxCells)
        {
            throw new GridFileFormatException(Format, null, $"The grid has {rows} rows x {columns} columns, more than {SurveyGrid.MaxCells} cells.");
        }

        double spacingX;
        double spacingY;
        bool hasCellSize = header.TryGetValue("cellsize", out double cellSize);
        bool hasDx = header.TryGetValue("dx", out double dx);
        bool hasDy = header.TryGetValue("dy", out double dy);
        if (hasCellSize && !hasDx && !hasDy)
        {
            (spacingX, spacingY) = (cellSize, cellSize);
        }
        else if (!hasCellSize && hasDx && hasDy)
        {
            (spacingX, spacingY) = (dx, dy);
        }
        else
        {
            throw new GridFileFormatException(Format, null, "The header needs either cellsize, or dx and dy.");
        }

        if (spacingX <= 0 || spacingY <= 0)
        {
            throw new GridFileFormatException(Format, null, $"The cell size ({Text(spacingX)} by {Text(spacingY)}) must be positive.");
        }

        double originX = Origin(header, "xllcorner", "xllcenter", spacingX);
        double originY = Origin(header, "yllcorner", "yllcenter", spacingY);
        return (rows, columns, originX, originY, spacingX, spacingY);
    }

    private static int Count(Dictionary<string, double> header, string key)
    {
        if (!header.TryGetValue(key, out double value))
        {
            throw new GridFileFormatException(Format, null, $"The header has no {key}.");
        }

        if (value < 1 || value > int.MaxValue || value != Math.Floor(value))
        {
            throw new GridFileFormatException(Format, null, $"{key} {Text(value)} isn't a positive whole number.");
        }

        return (int)value;
    }

    // The south-west cell centre: a corner moves half a cell in.
    private static double Origin(Dictionary<string, double> header, string cornerKey, string centreKey, double spacing)
    {
        bool hasCorner = header.TryGetValue(cornerKey, out double corner);
        bool hasCentre = header.TryGetValue(centreKey, out double centre);
        return (hasCorner, hasCentre) switch
        {
            (true, false) => corner + (spacing / 2),
            (false, true) => centre,
            _ => throw new GridFileFormatException(Format, null, $"The header needs exactly one of {cornerKey} and {centreKey}."),
        };
    }

    private static string Text(double value) => value.ToString("G", CultureInfo.InvariantCulture);
}
