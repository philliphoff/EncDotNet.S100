using System.Globalization;
using System.Xml;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// Reads a single-resolution BAG (Bathymetric Attributed Grid, the Open
/// Navigation Surface Working Group's HDF5 format) into a
/// <see cref="BagSurface"/>, through the <see cref="IHdf5File"/> abstraction.
/// </summary>
/// <remarks>
/// <para>
/// The reader uses <c>/BAG_root/elevation</c> and
/// <c>/BAG_root/uncertainty</c> (two-dimensional <c>float32</c>, rows by
/// columns, row 0 south), the <c>Bag Version</c> attribute, and the
/// ISO 19115/19139 XML in <c>/BAG_root/metadata</c> (a one-dimensional
/// character array) for the grid size, resolution, corner points (cell
/// centres), reference systems and date. Optional layers and the tracking
/// list aren't read. A variable-resolution BAG (one with
/// <c>varres_metadata</c>, <c>varres_refinements</c> or
/// <c>varres_tracking_list</c>) is refused.
/// </para>
/// <para>
/// The corner points fix the grid: the origin is the lower-left corner
/// point and the spacing is the distance between corner points over the
/// number of intervals. The metadata's row and column resolutions must
/// agree with them; they're used alone only for a grid one point wide.
/// </para>
/// </remarks>
public static class BagReader
{
    /// <summary>The BAG null value for elevation and uncertainty: a cell without data.</summary>
    public const float NullValue = 1_000_000f;

    private const string Product = "BAG";
    private const string SpecReference = "ONS BAG Format Specification";
    private const string RootPath = "/BAG_root";

    // Relative tolerance between the metadata's resolution and the spacing
    // the corner points give.
    private const double ResolutionTolerance = 1e-3;

    private static readonly string[] VariableResolutionDatasets = ["varres_metadata", "varres_refinements", "varres_tracking_list", "varres_nodes"];

    /// <summary>Reads a BAG.</summary>
    /// <param name="file">The open HDF5 file.</param>
    /// <returns>The surface.</returns>
    /// <exception cref="S100DatasetSchemaException">
    /// The file isn't a BAG, or its layers or metadata are missing or malformed.
    /// </exception>
    /// <exception cref="S100DatasetNotSupportedException">The BAG is variable-resolution.</exception>
    public static BagSurface Read(IHdf5File file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!file.Root.GroupNames.Contains("BAG_root"))
        {
            throw Schema("/", "BAG_root", "The file has no /BAG_root group, so it isn't a BAG.");
        }

        var root = file.Root.OpenGroup("BAG_root");
        var datasets = root.DatasetNames;
        if (VariableResolutionDatasets.FirstOrDefault(datasets.Contains) is { } varres)
        {
            throw new S100DatasetNotSupportedException(
                Product,
                null,
                "variable-resolution BAG",
                SpecReference,
                $"The BAG is variable-resolution (it has /BAG_root/{varres}); only single-resolution BAGs can be read.");
        }

        foreach (var required in (string[])["metadata", "elevation", "uncertainty"])
        {
            if (!datasets.Contains(required))
            {
                throw Schema(RootPath, required, $"The BAG has no /BAG_root/{required} dataset.");
            }
        }

        var xml = root.ReadStringDataset("metadata");
        BagMetadata metadata;
        try
        {
            metadata = BagMetadata.Parse(xml);
        }
        catch (XmlException ex)
        {
            throw Schema(RootPath, "metadata", $"The BAG's XML metadata isn't well-formed: {ex.Message}", ex);
        }

        var (rows, columns) = (
            metadata.Rows ?? throw Schema(RootPath, "metadata", "The metadata has no row dimension size (gmd:MD_Dimension 'row')."),
            metadata.Columns ?? throw Schema(RootPath, "metadata", "The metadata has no column dimension size (gmd:MD_Dimension 'column')."));
        if (rows < 1 || columns < 1)
        {
            throw Schema(RootPath, "metadata", $"The metadata gives a {rows} x {columns} grid.");
        }

        var corners = metadata.Corners ?? throw Schema(RootPath, "metadata", "The metadata has no corner points (gmd:cornerPoints).");
        double spacingX = Spacing(corners.X1, corners.X2, columns, metadata.ColumnResolution, "column");
        double spacingY = Spacing(corners.Y1, corners.Y2, rows, metadata.RowResolution, "row");

        var elevation = ReadLayer(root, "elevation", rows, columns);
        var uncertainty = ReadLayer(root, "uncertainty", rows, columns);

        return new BagSurface
        {
            Version = root.AttributeExists("Bag Version") ? root.ReadStringAttribute("Bag Version").Trim() : null,
            Rows = rows,
            Columns = columns,
            OriginX = corners.X1,
            OriginY = corners.Y1,
            SpacingX = spacingX,
            SpacingY = spacingY,
            Elevation = elevation,
            Uncertainty = uncertainty,
            HorizontalReferenceSystem = metadata.Horizontal,
            VerticalReferenceSystem = metadata.Vertical,
            HorizontalCrs = BagReferenceSystems.ResolveHorizontal(metadata.Horizontal, metadata.TransformationDimensionDescription),
            VerticalDatum = BagReferenceSystems.ResolveVertical(metadata.Vertical, metadata.LegacyVerticalDatum),
            Date = metadata.Date,
            MetadataXml = xml,
        };
    }

    private static double Spacing(double lower, double upper, int count, double? resolution, string dimension)
    {
        if (count == 1)
        {
            return resolution is > 0 and var single
                ? single
                : throw Schema(RootPath, "metadata", $"The grid has one {dimension} and the metadata gives no positive {dimension} resolution.");
        }

        double spacing = (upper - lower) / (count - 1);
        if (!(spacing > 0) || !double.IsFinite(spacing))
        {
            throw Schema(RootPath, "metadata", $"The corner points don't run south-west to north-east along the {dimension}s ({Format(lower)} to {Format(upper)}).");
        }

        if (resolution is { } stated && Math.Abs(stated - spacing) > ResolutionTolerance * spacing)
        {
            throw Schema(
                RootPath,
                "metadata",
                $"The {dimension} resolution {Format(stated)} doesn't match the corner points, which are {Format(spacing)} apart over {count - 1} intervals.");
        }

        return spacing;
    }

    private static float[] ReadLayer(IHdf5Group root, string name, int rows, int columns)
    {
        var values = root.ReadDataset<float>(name);
        if (values.LongLength != (long)rows * columns)
        {
            throw Schema(RootPath, name, $"/BAG_root/{name} has {values.LongLength} values; the metadata gives {rows} rows x {columns} columns.");
        }

        return values;
    }

    private static string Format(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    private static S100DatasetSchemaException Schema(string groupPath, string? name, string message, Exception? inner = null) =>
        new(Product, null, groupPath, name, SpecReference, message, inner);
}
