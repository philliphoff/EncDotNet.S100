using System.Globalization;
using System.Text;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// A GeoTIFF's GeoKey directory (OGC GeoTIFF 1.1 §7.1: tag 34735, with
/// values in GeoDoubleParams 34736 and GeoAsciiParams 34737), and the keys
/// <see cref="GeoTiffReader"/> uses.
/// </summary>
internal sealed class GeoKeys
{
    /// <summary>GeoKeyDirectoryTag.</summary>
    public const ushort DirectoryTag = 34735;

    /// <summary>GeoDoubleParamsTag.</summary>
    public const ushort DoubleParamsTag = 34736;

    /// <summary>GeoAsciiParamsTag.</summary>
    public const ushort AsciiParamsTag = 34737;

    /// <summary>GTModelTypeGeoKey: 1 projected, 2 geographic, 3 geocentric.</summary>
    public const ushort ModelType = 1024;

    /// <summary>GTRasterTypeGeoKey: 1 PixelIsArea, 2 PixelIsPoint.</summary>
    public const ushort RasterType = 1025;

    /// <summary>GTCitationGeoKey.</summary>
    public const ushort Citation = 1026;

    /// <summary>GeodeticCRSGeoKey (GeographicTypeGeoKey in GeoTIFF 1.0).</summary>
    public const ushort GeographicType = 2048;

    /// <summary>ProjectedCRSGeoKey (ProjectedCSTypeGeoKey in GeoTIFF 1.0).</summary>
    public const ushort ProjectedType = 3072;

    /// <summary>ProjLinearUnitsGeoKey.</summary>
    public const ushort ProjectedLinearUnits = 3076;

    /// <summary>VerticalGeoKey (VerticalCSTypeGeoKey in GeoTIFF 1.0).</summary>
    public const ushort VerticalType = 4096;

    /// <summary>VerticalCitationGeoKey.</summary>
    public const ushort VerticalCitation = 4097;

    /// <summary>VerticalDatumGeoKey.</summary>
    public const ushort VerticalDatum = 4098;

    /// <summary>VerticalUnitsGeoKey.</summary>
    public const ushort VerticalUnits = 4099;

    /// <summary>The value GeoTIFF uses for "user-defined".</summary>
    public const int UserDefined = 32767;

    private readonly Dictionary<ushort, object> _keys;

    private GeoKeys(Dictionary<ushort, object> keys) => _keys = keys;

    /// <summary>No keys: a TIFF without a GeoKey directory.</summary>
    public static GeoKeys Empty { get; } = new([]);

    /// <summary>Reads the directory, or returns <see cref="Empty"/> when there's none.</summary>
    /// <exception cref="GridFileFormatException">The directory is malformed.</exception>
    public static GeoKeys Read(TiffImage image)
    {
        var directory = image.Integers(DirectoryTag);
        if (directory is null)
        {
            return Empty;
        }

        if (directory.Length < 4 || directory[0] != 1)
        {
            throw TiffImage.Malformed("The GeoKey directory's header is malformed.");
        }

        long count = directory[3];
        if (directory.Length < 4 + (count * 4))
        {
            throw TiffImage.Malformed($"The GeoKey directory says it has {count} keys but holds {(directory.Length - 4) / 4}.");
        }

        var doubles = image.Doubles(DoubleParamsTag);
        var ascii = image.Ascii(AsciiParamsTag);
        var keys = new Dictionary<ushort, object>();
        for (int k = 0; k < count; k++)
        {
            int entry = 4 + (k * 4);
            var id = (ushort)directory[entry];
            long location = directory[entry + 1];
            int valueCount = (int)directory[entry + 2];
            long valueOffset = directory[entry + 3];
            object value = location switch
            {
                0 => (int)valueOffset,
                DirectoryTag when valueOffset >= 0 && valueOffset < directory.Length => (int)directory[valueOffset],
                DoubleParamsTag when doubles is not null && valueOffset >= 0 && valueOffset < doubles.Length => doubles[valueOffset],
                AsciiParamsTag when ascii is not null && valueOffset >= 0 && valueOffset + valueCount <= ascii.Length + 1 =>
                    ascii.Substring((int)valueOffset, Math.Min(valueCount, ascii.Length - (int)valueOffset)).TrimEnd('|', '\0'),
                _ => throw TiffImage.Malformed($"GeoKey {id}'s value isn't where the directory says (tag {location}, offset {valueOffset})."),
            };
            keys.TryAdd(id, value);
        }

        return new GeoKeys(keys);
    }

    /// <summary>A SHORT key's value, or <c>null</c> when the directory doesn't have it.</summary>
    public int? Short(ushort key) => _keys.TryGetValue(key, out var value) && value is int number ? number : null;

    /// <summary>An ASCII key's value, or <c>null</c> when the directory doesn't have it.</summary>
    public string? Text(ushort key) => _keys.TryGetValue(key, out var value) ? value as string : null;

    /// <summary>The keys as <c>Name value</c> pairs, for messages and the summary.</summary>
    public string Describe(params ushort[] keys)
    {
        var builder = new StringBuilder();
        foreach (var key in keys)
        {
            if (!_keys.TryGetValue(key, out var value))
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(", ");
            }

            builder.Append(Name(key)).Append(' ').Append(value switch
            {
                string text => $"'{text}'",
                double number => number.ToString("G", CultureInfo.InvariantCulture),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture),
            });
        }

        return builder.ToString();
    }

    private static string Name(ushort key) => key switch
    {
        ModelType => "GTModelTypeGeoKey",
        RasterType => "GTRasterTypeGeoKey",
        Citation => "GTCitationGeoKey",
        GeographicType => "GeographicTypeGeoKey",
        ProjectedType => "ProjectedCSTypeGeoKey",
        ProjectedLinearUnits => "ProjLinearUnitsGeoKey",
        VerticalType => "VerticalCSTypeGeoKey",
        VerticalCitation => "VerticalCitationGeoKey",
        VerticalDatum => "VerticalDatumGeoKey",
        VerticalUnits => "VerticalUnitsGeoKey",
        _ => $"GeoKey {key}",
    };
}
