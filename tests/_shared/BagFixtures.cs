using System.Globalization;
using System.Security;
using System.Text;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using PureHDF;

namespace EncDotNet.S100.TestSupport;

/// <summary>
/// Synthetic single-resolution BAG files (Open Navigation Surface BAG
/// 1.6/2.0 layout) for the BAG reader and <c>s100 s102 convert</c> (#1846):
/// <c>/BAG_root</c> with a <c>Bag Version</c> attribute, two-dimensional
/// <c>elevation</c> and <c>uncertainty</c> layers (row 0 south), a
/// <c>tracking_list</c>, and ISO 19115/19139 metadata shaped like libbag's
/// export (<c>gmi:MI_Metadata</c>, corner points as cell centres,
/// <c>gmd:referenceSystemInfo</c> horizontal then vertical). No real survey
/// data: values are made up.
/// </summary>
internal static class BagFixtures
{
    /// <summary>The BAG null value.</summary>
    public const float Null = 1_000_000f;

    /// <summary>NAD83 / UTM zone 18N as libbag writes it from GDAL, with no EPSG authority.</summary>
    public const string Nad83Utm18Wkt =
        "PROJCS[\"NAD83 / UTM zone 18N\",GEOGCS[\"NAD83\",DATUM[\"North_American_Datum_1983\"," +
        "SPHEROID[\"GRS 1980\",6378137,298.257222101]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]," +
        "PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",-75]," +
        "PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",0]," +
        "UNIT[\"metre\",1]]";

    /// <summary>WGS 84 / UTM zone 18N with its EPSG authority, as GDAL writes it.</summary>
    public const string Wgs84Utm18Wkt =
        "PROJCS[\"WGS 84 / UTM zone 18N\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563," +
        "AUTHORITY[\"EPSG\",\"7030\"]],AUTHORITY[\"EPSG\",\"6326\"]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]," +
        "AUTHORITY[\"EPSG\",\"4326\"]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0]," +
        "PARAMETER[\"central_meridian\",-75],PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000]," +
        "PARAMETER[\"false_northing\",0],UNIT[\"metre\",1],AUTHORITY[\"EPSG\",\"32618\"]]";

    /// <summary>WGS 84 geographic, with its EPSG authority.</summary>
    public const string Wgs84Wkt =
        "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563,AUTHORITY[\"EPSG\",\"7030\"]]," +
        "AUTHORITY[\"EPSG\",\"6326\"]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433],AUTHORITY[\"EPSG\",\"4326\"]]";

    /// <summary>A vertical CRS for mean lower low water, as libbag writes a legacy datum name.</summary>
    public const string MllwWkt = "VERT_CS[\"MLLW\",VERT_DATUM[\"MLLW\",2000]]";

    /// <summary>What a fixture holds.</summary>
    public sealed class Bag
    {
        public int Rows { get; init; } = 3;

        public int Columns { get; init; } = 4;

        /// <summary>The south-west cell centre.</summary>
        public double OriginX { get; init; } = 320_000;

        public double OriginY { get; init; } = 4_500_000;

        public double SpacingX { get; init; } = 2;

        public double SpacingY { get; init; } = 2;

        /// <summary>Elevations, row-major from the south row; defaults to <see cref="DefaultElevation"/>.</summary>
        public float[]? Elevation { get; init; }

        public float[]? Uncertainty { get; init; }

        public string HorizontalCode { get; init; } = Nad83Utm18Wkt;

        public string HorizontalCodeSpace { get; init; } = "WKT";

        public string? VerticalCode { get; init; } = MllwWkt;

        public string VerticalCodeSpace { get; init; } = "WKT";

        /// <summary>The citation date (<c>gco:Date</c>), or <c>null</c> for none.</summary>
        public string? CitationDate { get; init; } = "2024-06-15";

        /// <summary>The metadata date stamp, or <c>null</c> for none.</summary>
        public string? DateStamp { get; init; } = "2024-07-01";

        public string? Version { get; init; } = "1.6.2";

        /// <summary>Adds the variable-resolution datasets of a BAG 2.0 VR surface.</summary>
        public bool VariableResolution { get; init; }

        /// <summary>The row resolution the metadata states, when it differs from <see cref="SpacingY"/>.</summary>
        public double? StatedRowResolution { get; init; }
    }

    /// <summary>
    /// A south-to-north sloping seabed: elevation −(10 + row + column / 10)
    /// metres, with the cell at row 1, column 2 null.
    /// </summary>
    public static float[] DefaultElevation(int rows, int columns)
    {
        var values = new float[rows * columns];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                values[(row * columns) + column] = -(10 + row + (column / 10f));
            }
        }

        if (rows > 1 && columns > 2)
        {
            values[columns + 2] = Null;
        }

        return values;
    }

    /// <summary>Uncertainty 0.5 m, null where the elevation is null.</summary>
    public static float[] DefaultUncertainty(float[] elevation) =>
        elevation.Select(e => e == Null ? Null : 0.5f).ToArray();

    /// <summary>Writes a BAG with its metadata as an 8-bit integer character array.</summary>
    /// <param name="path">The file to write.</param>
    /// <param name="bag">What it holds.</param>
    /// <param name="layerShape">The layers' shape, when it should differ from the metadata's grid.</param>
    public static string Write(string path, Bag bag, (int Rows, int Columns)? layerShape = null)
    {
        var (layerRows, layerColumns) = layerShape ?? (bag.Rows, bag.Columns);
        var elevation = bag.Elevation ?? DefaultElevation(bag.Rows, bag.Columns);
        var uncertainty = bag.Uncertainty ?? DefaultUncertainty(elevation);
        var root = new Hdf5WriteGroup();
        var bagRoot = root.Group("BAG_root");
        if (bag.Version is { } version)
        {
            bagRoot.SetAttribute("Bag Version", version);
        }

        bagRoot
            .SetDataset("metadata", Encoding.UTF8.GetBytes(MetadataXml(bag)))
            .SetDataset("elevation", elevation, (ulong)layerRows, (ulong)layerColumns)
            .SetDataset("uncertainty", uncertainty, (ulong)layerRows, (ulong)layerColumns)
            .SetDataset("tracking_list", new TrackingListItem[] { new() { Row = 0, Column = 0, Depth = 10, Uncertainty = 0.5f, TrackCode = 1, ListSeries = 0 } });

        if (bag.VariableResolution)
        {
            bagRoot
                .SetDataset("varres_metadata", new uint[bag.Rows * bag.Columns], (ulong)bag.Rows, (ulong)bag.Columns)
                .SetDataset("varres_refinements", new float[2])
                .SetDataset("varres_tracking_list", new uint[1]);
        }

        PureHdfWriter.Write(root, path);
        return path;
    }

    /// <summary>
    /// Writes a BAG whose metadata is an array of one-character fixed-length
    /// strings (<c>H5T_C_S1</c>), as libbag writes it. PureHDF can only make
    /// every string in the file that length, so this variant has no
    /// <c>Bag Version</c> attribute; the metadata must be ASCII.
    /// </summary>
    public static string WriteWithCharacterMetadata(string path, Bag bag)
    {
        var elevation = bag.Elevation ?? DefaultElevation(bag.Rows, bag.Columns);
        var uncertainty = bag.Uncertainty ?? DefaultUncertainty(elevation);
        var characters = MetadataXml(bag).Select(c => c.ToString()).ToArray();
        var file = new H5File
        {
            ["BAG_root"] = new H5Group
            {
                ["metadata"] = characters,
                ["elevation"] = new H5Dataset(elevation, fileDims: [(ulong)bag.Rows, (ulong)bag.Columns]),
                ["uncertainty"] = new H5Dataset(uncertainty, fileDims: [(ulong)bag.Rows, (ulong)bag.Columns]),
            },
        };
        file.Write(path, new H5WriteOptions(DefaultStringLength: 1));
        return path;
    }

    /// <summary>The ISO 19115/19139 metadata, shaped like libbag's export.</summary>
    public static string MetadataXml(Bag bag)
    {
        var c = CultureInfo.InvariantCulture;
        double urX = bag.OriginX + (bag.SpacingX * (bag.Columns - 1));
        double urY = bag.OriginY + (bag.SpacingY * (bag.Rows - 1));
        double rowResolution = bag.StatedRowResolution ?? bag.SpacingY;
        string vertical = bag.VerticalCode is null ? string.Empty : ReferenceSystem(bag.VerticalCode, bag.VerticalCodeSpace);
        string citationDate = bag.CitationDate is null ? string.Empty : $"""
                  <gmd:date>
                    <gmd:CI_Date>
                      <gmd:date><gco:Date>{bag.CitationDate}</gco:Date></gmd:date>
                      <gmd:dateType><gmd:CI_DateTypeCode codeList="http://www.isotc211.org/2005/resources/Codelist/gmxCodelists.xml#CI_DateTypeCode" codeListValue="creation">creation</gmd:CI_DateTypeCode></gmd:dateType>
                    </gmd:CI_Date>
                  </gmd:date>
            """;
        string dateStamp = bag.DateStamp is null ? string.Empty : $"<gmd:dateStamp><gco:Date>{bag.DateStamp}</gco:Date></gmd:dateStamp>";

        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <gmi:MI_Metadata xmlns:gmi="http://www.isotc211.org/2005/gmi" xmlns:gmd="http://www.isotc211.org/2005/gmd" xmlns:gco="http://www.isotc211.org/2005/gco" xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:bag="http://www.opennavsurf.org/schema/bag" xmlns:xlink="http://www.w3.org/1999/xlink">
              <gmd:fileIdentifier><gco:CharacterString>synthetic-bag</gco:CharacterString></gmd:fileIdentifier>
              <gmd:language><gmd:LanguageCode codeList="http://www.loc.gov/standards/iso639-2/" codeListValue="eng">eng</gmd:LanguageCode></gmd:language>
              {dateStamp}
              <gmd:metadataStandardName><gco:CharacterString>ISO 19115</gco:CharacterString></gmd:metadataStandardName>
              <gmd:spatialRepresentationInfo>
                <gmd:MD_Georectified>
                  <gmd:numberOfDimensions><gco:Integer>2</gco:Integer></gmd:numberOfDimensions>
                  <gmd:axisDimensionProperties>
                    <gmd:MD_Dimension>
                      <gmd:dimensionName><gmd:MD_DimensionNameTypeCode codeList="http://www.isotc211.org/2005/resources/Codelist/gmxCodelists.xml#MD_DimensionNameTypeCode" codeListValue="row">row</gmd:MD_DimensionNameTypeCode></gmd:dimensionName>
                      <gmd:dimensionSize><gco:Integer>{bag.Rows}</gco:Integer></gmd:dimensionSize>
                      <gmd:resolution><gco:Measure uom="m">{rowResolution.ToString(c)}</gco:Measure></gmd:resolution>
                    </gmd:MD_Dimension>
                  </gmd:axisDimensionProperties>
                  <gmd:axisDimensionProperties>
                    <gmd:MD_Dimension>
                      <gmd:dimensionName><gmd:MD_DimensionNameTypeCode codeList="http://www.isotc211.org/2005/resources/Codelist/gmxCodelists.xml#MD_DimensionNameTypeCode" codeListValue="column">column</gmd:MD_DimensionNameTypeCode></gmd:dimensionName>
                      <gmd:dimensionSize><gco:Integer>{bag.Columns}</gco:Integer></gmd:dimensionSize>
                      <gmd:resolution><gco:Measure uom="m">{bag.SpacingX.ToString(c)}</gco:Measure></gmd:resolution>
                    </gmd:MD_Dimension>
                  </gmd:axisDimensionProperties>
                  <gmd:cellGeometry><gmd:MD_CellGeometryCode codeList="http://www.isotc211.org/2005/resources/Codelist/gmxCodelists.xml#MD_CellGeometryCode" codeListValue="point">point</gmd:MD_CellGeometryCode></gmd:cellGeometry>
                  <gmd:transformationParameterAvailability><gco:Boolean>1</gco:Boolean></gmd:transformationParameterAvailability>
                  <gmd:checkPointAvailability><gco:Boolean>0</gco:Boolean></gmd:checkPointAvailability>
                  <gmd:cornerPoints>
                    <gml:Point gml:id="id1">
                      <gml:coordinates decimal="." cs="," ts=" ">{bag.OriginX.ToString("F12", c)},{bag.OriginY.ToString("F12", c)} {urX.ToString("F12", c)},{urY.ToString("F12", c)}</gml:coordinates>
                    </gml:Point>
                  </gmd:cornerPoints>
                  <gmd:pointInPixel><gmd:MD_PixelOrientationCode>center</gmd:MD_PixelOrientationCode></gmd:pointInPixel>
                </gmd:MD_Georectified>
              </gmd:spatialRepresentationInfo>
              {ReferenceSystem(bag.HorizontalCode, bag.HorizontalCodeSpace)}
              {vertical}
              <gmd:identificationInfo>
                <bag:BAG_DataIdentification>
                  <gmd:citation>
                    <gmd:CI_Citation>
                      <gmd:title><gco:CharacterString>Synthetic survey</gco:CharacterString></gmd:title>
                      {citationDate}
                    </gmd:CI_Citation>
                  </gmd:citation>
                  <gmd:abstract><gco:CharacterString>Made-up values for tests.</gco:CharacterString></gmd:abstract>
                  <bag:verticalUncertaintyType><bag:BAG_VertUncertCode codeList="http://www.opennavsurf.org/schema/bag/bagCodelists.xml#BAG_VertUncertCode" codeListValue="productUncert">productUncert</bag:BAG_VertUncertCode></bag:verticalUncertaintyType>
                </bag:BAG_DataIdentification>
              </gmd:identificationInfo>
            </gmi:MI_Metadata>
            """;
    }

    private static string ReferenceSystem(string code, string codeSpace) => $"""
        <gmd:referenceSystemInfo>
          <gmd:MD_ReferenceSystem>
            <gmd:referenceSystemIdentifier>
              <gmd:RS_Identifier>
                <gmd:code><gco:CharacterString>{SecurityElement.Escape(code)}</gco:CharacterString></gmd:code>
                <gmd:codeSpace><gco:CharacterString>{SecurityElement.Escape(codeSpace)}</gco:CharacterString></gmd:codeSpace>
              </gmd:RS_Identifier>
            </gmd:referenceSystemIdentifier>
          </gmd:MD_ReferenceSystem>
        </gmd:referenceSystemInfo>
        """;

    /// <summary>A BAG tracking list entry (row, column, depth, uncertainty, track code, list series).</summary>
    private struct TrackingListItem
    {
        [Hdf5Member("row")] public uint Row;
        [Hdf5Member("col")] public uint Column;
        [Hdf5Member("depth")] public float Depth;
        [Hdf5Member("uncertainty")] public float Uncertainty;
        [Hdf5Member("track_code")] public byte TrackCode;
        [Hdf5Member("list_series")] public ushort ListSeries;
    }
}
