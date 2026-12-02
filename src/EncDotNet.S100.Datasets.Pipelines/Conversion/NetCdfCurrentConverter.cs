using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// Converts surface currents on a regular latitude/longitude grid in a
/// NetCDF-CF model file (<see cref="NetCdfCurrentGrid"/>) to an S-111
/// Edition 2.0.0 regular-grid dataset (data coding format 2) for
/// <see cref="S111GriddedWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// It keeps the times and nodes asked for (<see cref="S111ConversionOptions"/>)
/// and writes the speeds in knots, rounded to 0.01 kn, and the directions
/// toward which the current flows, in degrees true rounded to 0.1° (S-111
/// Ed 2.0.0 Annex A: the maximum resolutions), as
/// <see cref="NetCdfCurrentGrid.ReadCurrents"/> gives them. A node missing in
/// the file is written as the fill value.
/// </para>
/// <para>
/// The depth is the level the grid read: <c>depthTypeIndex</c> 1 (height or
/// depth, S-111 Ed 2.0.0 Table 12-11), <c>surfaceCurrentDepth</c> the
/// negative of <see cref="NetCdfCurrentGrid.Depth"/> (a height on an axis
/// directed up, Annex E-6.1), measured from <c>verticalDatum</c> 48, the sea
/// surface (Table 12-8). A grid whose depth is unknown is refused rather
/// than guessed. S-111 has no datum for the values themselves.
/// </para>
/// <para>
/// The metadata: the issue time from the options, else the file's
/// <c>forecast_reference_time</c>, <c>date_issued</c> or <c>date_created</c>,
/// else now (<see cref="S111ConversionResult.IssueTimeSource"/> says which);
/// <c>methodCurrentsProduct</c> naming the model, source, variables, level
/// and <see cref="S111ConversionOptions.ConvertedBy"/>, starting with
/// <see cref="MethodPrefix"/> and saying the output is not an official
/// product and not for navigation; EPSG:4326.
/// </para>
/// </remarks>
public static class NetCdfCurrentConverter
{
    /// <summary>The start of a converted dataset's <c>methodCurrentsProduct</c> (S-111 Table 12-2).</summary>
    public const string MethodPrefix = "Surface currents converted from NetCDF model output";

    private const string Product = "S-111";

    /// <summary>
    /// Builds the S-111 dataset. Synchronous: it reads the currents of the
    /// times kept from the file; the token cancels between reads.
    /// </summary>
    /// <param name="grid">The current grid.</param>
    /// <param name="options">What to keep and the metadata to write.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The dataset and what was chosen.</returns>
    /// <exception cref="ArgumentException">
    /// An option is out of range: a data dynamicity other than 1 to 10, a
    /// step that isn't positive, or a box or time range the wrong way round.
    /// </exception>
    /// <exception cref="GridConversionException">
    /// The times or area chosen hold nothing, the times are uneven or the
    /// step can't be kept, every current chosen is missing, or the depth of
    /// the currents is unknown.
    /// </exception>
    public static S111ConversionResult Convert(
        NetCdfCurrentGrid grid,
        S111ConversionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        if (grid.Depth is not { } depth)
        {
            var message = $"The file doesn't say at what depth the currents in '{grid.VariableNames[0]}' and '{grid.VariableNames[1]}' are " +
                "(no vertical coordinate), and S-111 must state it (surfaceCurrentDepth); give the depth in metres below the sea surface.";
            throw new GridConversionException(GridConversionError.UnknownDepth, message, message);
        }

        var from = options.From is { } f ? GridConversion.AsUtc(f) : (DateTime?)null;
        var to = options.To is { } t ? GridConversion.AsUtc(t) : (DateTime?)null;
        var indices = GridConversion.SelectTimes(grid.Times, from, to, options.Step, Product);
        var window = GridConversion.WindowFor(grid.Grid, options.Bounds);
        var kept = window.Of(grid.Grid);

        var coverages = new List<SurfaceCurrentCoverage>(indices.Count);
        bool anyCurrent = false;
        foreach (int index in indices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = grid.ReadCurrents(index, cancellationToken);
            var speeds = GridConversion.Crop(step.Speeds.ToArray(), grid.Grid, window);
            var directions = GridConversion.Crop(step.Directions.ToArray(), grid.Grid, window);

            var values = new SurfaceCurrentValue[speeds.Length];
            for (int node = 0; node < values.Length; node++)
            {
                values[node] = Rounded(speeds[node], directions[node]);
                anyCurrent |= !float.IsNaN(values[node].Speed);
            }

            coverages.Add(new SurfaceCurrentCoverage
            {
                OriginLatitude = kept.OriginLatitude,
                OriginLongitude = kept.OriginLongitude,
                SpacingLatitudinal = kept.SpacingLatitudinal,
                SpacingLongitudinal = kept.SpacingLongitudinal,
                NumPointsLatitudinal = kept.NumRows,
                NumPointsLongitudinal = kept.NumColumns,
                TimePoint = DateTime.SpecifyKind(grid.Times[index], DateTimeKind.Utc),
                Values = values,
            });
        }

        if (!anyCurrent)
        {
            var message = $"Variables '{grid.VariableNames[0]}' and '{grid.VariableNames[1]}' have no current in the selected times and area: every value is missing (land or fill values).";
            throw new GridConversionException(GridConversionError.NoValues, message, message);
        }

        var (issued, issueSource) = GridConversion.ResolveIssueTime(
            options.IssueTime, grid.ReferenceTime, grid.DateIssued, grid.DateCreated, options.TimeProvider);
        var dataset = new S111Dataset
        {
            HorizontalCRS = 4326,
            IssueDate = issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            IssueTime = issued.ToString("HHmmss'Z'", CultureInfo.InvariantCulture),
            DataCodingFormat = 2,
            DataDynamicity = options.DataDynamicity,
            DepthTypeIndex = 1,
            // An upward axis from the sea surface: a depth below it is negative (S-111 Annex E-6.1).
            SurfaceCurrentDepth = depth == 0 ? 0f : (float)-depth,
            VerticalDatum = (int)VerticalDatum.SeaSurface,
            MethodCurrentsProduct = MethodText(grid, depth, options),
            Coverages = coverages,
        };

        return new S111ConversionResult(
            dataset,
            issued,
            issueSource,
            coverages.Select(c => c.TimePoint).ToList(),
            kept,
            depth);
    }

    // S-111 Ed 2.0.0 Annex A: speed to 0.01 kn, direction to 0.1°, which
    // wraps 359.95° and above to 0°.
    private static SurfaceCurrentValue Rounded(float speed, float direction)
    {
        if (float.IsNaN(speed) || float.IsNaN(direction))
        {
            return new SurfaceCurrentValue(float.NaN, float.NaN);
        }

        var roundedDirection = Math.Round(direction, 1, MidpointRounding.AwayFromZero);
        return new SurfaceCurrentValue(
            (float)Math.Round(speed, 2, MidpointRounding.AwayFromZero),
            roundedDirection >= 360 ? 0f : (float)roundedDirection);
    }

    private static void Validate(S111ConversionOptions options)
    {
        // S-111 Edition 2.0.0 Table 12-10.
        if (options.DataDynamicity is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), options.DataDynamicity, "The data dynamicity must be 1 to 10 (S-111 Edition 2.0.0 Table 12-10).");
        }

        GridConversion.ValidateSelection(options.From, options.To, options.Step, options.Bounds, nameof(options));
    }

    private static string MethodText(NetCdfCurrentGrid grid, double depth, S111ConversionOptions options)
    {
        var sourceName = options.SourceName;
        var model = grid.Title ?? grid.Source ?? grid.Institution;
        var source = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"{sourceName}, ";
        var standardNames = grid.StandardNames.All(name => name is not null)
            ? $" ({string.Join(", ", grid.StandardNames)})"
            : string.Empty;
        var from = grid.Components == NetCdfCurrentComponents.Velocity ? "eastward and northward velocity" : "speed and direction";
        return $"{MethodPrefix}{(model is null ? string.Empty : $" ({model})")}: {source}variables {string.Join(", ", grid.VariableNames)}{standardNames}, " +
            string.Create(CultureInfo.InvariantCulture, $"level {depth:0.###} m below the sea surface, ") +
            $"from {from} to speed in knots and the direction the current flows toward ({options.ConvertedBy}). " +
            "Not an official product; not for navigation.";
    }
}
