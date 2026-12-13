using System.Buffers.Binary;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Reads one band of a GeoTIFF depth or elevation grid, and optionally a
/// second band of uncertainties, into a <see cref="SurveyGrid"/>, with
/// managed code only.
/// </summary>
/// <remarks>
/// <para>
/// <b>Container.</b> Classic TIFF and BigTIFF, little- or big-endian; the
/// first image only. Strips or tiles, compressed with none, LZW, Deflate
/// (8 or 32946) or PackBits, with predictor 1 (none), 2 (horizontal) or 3
/// (floating point). Samples are float16, float32 or float64, or signed or
/// unsigned 8-, 16- or 32-bit integers. JPEG and other compressions, and
/// other sample types throw <see cref="NotSupportedException"/>.
/// </para>
/// <para>
/// <b>Bands.</b> A file with more than one sample per pixel is read one band
/// at a time: the caller names the band, numbered from 1 as GDAL numbers
/// them (<see cref="CountBands(Stream)"/> says how many there are). Without a
/// band, such a file throws <see cref="NotSupportedException"/>. The samples
/// may be interleaved (<c>PlanarConfiguration</c> 1, "chunky") or stored as
/// one plane per band (2, "planar"). <c>BitsPerSample</c> and
/// <c>SampleFormat</c> are read per sample, and only the chosen band's type
/// has to be one of the above; in interleaved data every sample must be a
/// whole number of bytes, and with predictor 2 or 3 every sample the same
/// size. An extra sample such as alpha (<c>ExtraSamples</c>) is just another
/// band. Predictor 2 and 3 run across each pixel's samples as libtiff does:
/// a sample is differenced against the same sample of the pixel before.
/// </para>
/// <para>
/// <b>Uncertainty.</b> A second band can hold each cell's vertical
/// uncertainty, which becomes the <c>uncertainty</c> member of S-102's
/// <c>BathymetryCoverage</c> values (S-102 Ed 3.0.0 §4.4.2.1, §10.2.7):
/// metres, positive. That band gets its own sample type, GDAL scale, offset
/// and unit, and the same conversion to metres, but not the sign: the
/// <see cref="ZPositive"/> applies to depths only. A NaN or
/// <c>GDAL_NODATA</c> value has no uncertainty (<see cref="float.NaN"/>,
/// written as the fill value). Other values are kept as read, negative ones
/// included: <see cref="Writing.S102DatasetWriter"/> refuses a negative
/// uncertainty (Table 10-3: lower bound 0), so a caller can check them first
/// and name the band. In interleaved data both bands come from one decoding
/// of each strip or tile; in planar data each band has its own strips or
/// tiles, which are decoded in turn.
/// </para>
/// <para>
/// <b>Values.</b> A NaN, or a value equal to <c>GDAL_NODATA</c> (tag
/// 42113, which GDAL applies to every band), has no depth. The chosen band's
/// GDAL scale and offset (<c>GDAL_METADATA</c>, tag 42112, items whose
/// zero-based <c>sample</c> is the band's, or that have no <c>sample</c>)
/// are applied. Values in feet or US survey feet
/// (<c>VerticalUnitsGeoKey</c> 9002 or 9003, or GDAL's unit type) are
/// converted to metres; with no unit stated, values are taken as metres.
/// The caller gives the sign as a <see cref="ZPositive"/>: a GeoTIFF doesn't
/// reliably say whether its values are elevations or depths.
/// </para>
/// <para>
/// <b>Georeferencing.</b> ModelPixelScale (33550) and one ModelTiepoint
/// (33922), or a ModelTransformation (34264) without rotation or shear. The
/// origin is the south-west pixel's centre. For <c>PixelIsArea</c> (the
/// default) a pixel spans raster coordinates (i, j) to (i + 1, j + 1), so its
/// centre is (i + ½, j + ½); for <c>PixelIsPoint</c> the pixel is at (i, j)
/// (OGC GeoTIFF 1.1 §7.4.1). North-first rows are flipped so row 0 is south.
/// </para>
/// <para>
/// <b>CRS and datum.</b> <c>ProjectedCSTypeGeoKey</c> or
/// <c>GeographicTypeGeoKey</c> gives the EPSG code. <c>VerticalCSTypeGeoKey</c>
/// gives the vertical datum only when it is an EPSG tidal-datum CRS that
/// names one S-102 datum, such as 5866 (MLLW depth); see
/// <see cref="GeoTiffGrid.VerticalDatum"/>.
/// </para>
/// <para>
/// <b>Memory.</b> The grid is the only large allocation: the pixels are read
/// one strip or tile at a time. A grid of more than
/// <see cref="SurveyGrid.MaxCells"/> pixels is refused.
/// </para>
/// </remarks>
public static class GeoTiffReader
{
    private const ushort ImageWidth = 256;
    private const ushort ImageLength = 257;
    private const ushort BitsPerSample = 258;
    private const ushort CompressionTag = 259;
    private const ushort StripOffsets = 273;
    private const ushort SamplesPerPixel = 277;
    private const ushort RowsPerStrip = 278;
    private const ushort StripByteCounts = 279;
    private const ushort PlanarConfiguration = 284;
    private const ushort PredictorTag = 317;
    private const ushort TileWidth = 322;
    private const ushort TileLength = 323;
    private const ushort TileOffsets = 324;
    private const ushort TileByteCounts = 325;
    private const ushort SampleFormat = 339;
    private const ushort ModelPixelScale = 33550;
    private const ushort ModelTiepoint = 33922;
    private const ushort ModelTransformation = 34264;
    private const ushort GdalMetadata = 42112;
    private const ushort GdalNoData = 42113;

    // The largest strip or tile, decompressed: 256 MB.
    private const long MaxBlockBytes = 1L << 28;

    /// <summary>
    /// EPSG vertical CRSs that name one S-102 vertical datum (S-102 Ed 3.0.0
    /// Table 10-2; S-100 vertical datum codes), and their axis direction. Only
    /// tidal datums are listed: a geodetic datum such as NAVD88 (5703) isn't
    /// one S-102 allows.
    /// </summary>
    private static readonly Dictionary<int, (int Datum, ZPositive Axis)> VerticalCrsDatums = new()
    {
        [5714] = (3, ZPositive.Up),      // MSL height: mean sea level
        [5715] = (3, ZPositive.Down),    // MSL depth
        [5861] = (23, ZPositive.Down),   // LAT depth: lowest astronomical tide
        [5862] = (27, ZPositive.Down),   // LLWLT depth: lower low water large tide
        [5863] = (8, ZPositive.Down),    // ISLW depth: Indian spring low water
        [5864] = (2, ZPositive.Down),    // MLLWS depth: mean lower low water springs
        [5865] = (1, ZPositive.Down),    // MLWS depth: mean low water springs
        [5866] = (12, ZPositive.Down),   // MLLW depth: mean lower low water
        [5867] = (5, ZPositive.Down),    // MLW depth: mean low water
        [5868] = (16, ZPositive.Up),     // MHW height: mean high water
        [5869] = (21, ZPositive.Up),     // MHHW height: mean higher high water
        [5870] = (17, ZPositive.Up),     // MHWS height: mean high water springs
        [5871] = (28, ZPositive.Up),     // HHWLT height: higher high water large tide
        [5872] = (30, ZPositive.Up),     // HAT height: highest astronomical tide
    };

    /// <summary>
    /// EPSG vertical CRSs whose axis direction is known but that name no
    /// S-102 datum: geodetic heights and instantaneous water level.
    /// </summary>
    private static readonly Dictionary<int, ZPositive> VerticalCrsAxes = new()
    {
        [5703] = ZPositive.Up,   // NAVD88 height
        [5829] = ZPositive.Up,   // Instantaneous Water Level height
        [5831] = ZPositive.Down, // Instantaneous Water Level depth
        [5873] = ZPositive.Down, // Low Water depth
        [5874] = ZPositive.Up,   // High Water height
    };

    /// <summary>Reads a single-band GeoTIFF file.</summary>
    /// <param name="path">The <c>.tif</c> file.</param>
    /// <param name="positive">Whether the file's values are elevations (up) or depths (down).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down, in metres.</returns>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">
    /// The file has more than one band, or uses a feature outside the supported subset.
    /// </exception>
    public static GeoTiffGrid Read(string path, ZPositive positive, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return ReadCore(stream, positive, band: null, uncertaintyBand: null, cancellationToken);
    }

    /// <summary>Reads one band of a GeoTIFF file.</summary>
    /// <param name="path">The <c>.tif</c> file.</param>
    /// <param name="positive">Whether the band's values are elevations (up) or depths (down).</param>
    /// <param name="band">The band to read, numbered from 1 as GDAL numbers them.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down, in metres.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="band"/> is less than 1 or more than the file's bands.
    /// </exception>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">The file uses a feature outside the supported subset.</exception>
    public static GeoTiffGrid Read(string path, ZPositive positive, int band, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(band, 1);
        using var stream = File.OpenRead(path);
        return ReadCore(stream, positive, band, uncertaintyBand: null, cancellationToken);
    }

    /// <summary>Reads a single-band GeoTIFF from a seekable stream.</summary>
    /// <param name="stream">The file's bytes; it must be seekable.</param>
    /// <param name="positive">Whether the file's values are elevations (up) or depths (down).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down, in metres.</returns>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">
    /// The file has more than one band, or uses a feature outside the supported subset.
    /// </exception>
    public static GeoTiffGrid Read(Stream stream, ZPositive positive, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ReadCore(stream, positive, band: null, uncertaintyBand: null, cancellationToken);
    }

    /// <summary>Reads one band of a GeoTIFF from a seekable stream.</summary>
    /// <param name="stream">The file's bytes; it must be seekable.</param>
    /// <param name="positive">Whether the band's values are elevations (up) or depths (down).</param>
    /// <param name="band">The band to read, numbered from 1 as GDAL numbers them.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The grid, with depths positive down, in metres.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="band"/> is less than 1 or more than the file's bands.
    /// </exception>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">The file uses a feature outside the supported subset.</exception>
    public static GeoTiffGrid Read(Stream stream, ZPositive positive, int band, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(band, 1);
        return ReadCore(stream, positive, band, uncertaintyBand: null, cancellationToken);
    }

    /// <summary>Reads a band of depths or elevations and a band of uncertainties from a GeoTIFF file.</summary>
    /// <param name="path">The <c>.tif</c> file.</param>
    /// <param name="positive">Whether <paramref name="band"/>'s values are elevations (up) or depths (down); it doesn't apply to uncertainties.</param>
    /// <param name="band">The band of depths or elevations, numbered from 1 as GDAL numbers them.</param>
    /// <param name="uncertaintyBand">The band of uncertainties, numbered from 1; not <paramref name="band"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The grid, with depths positive down, in metres, and
    /// <see cref="SurveyGrid.Uncertainty"/> in metres.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="band"/> or <paramref name="uncertaintyBand"/> is less than 1 or more than the file's bands.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="uncertaintyBand"/> is <paramref name="band"/>.</exception>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">The file uses a feature outside the supported subset.</exception>
    public static GeoTiffGrid Read(string path, ZPositive positive, int band, int uncertaintyBand, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        CheckBands(band, uncertaintyBand);
        using var stream = File.OpenRead(path);
        return ReadCore(stream, positive, band, uncertaintyBand, cancellationToken);
    }

    /// <summary>Reads a band of depths or elevations and a band of uncertainties from a GeoTIFF in a seekable stream.</summary>
    /// <param name="stream">The file's bytes; it must be seekable.</param>
    /// <param name="positive">Whether <paramref name="band"/>'s values are elevations (up) or depths (down); it doesn't apply to uncertainties.</param>
    /// <param name="band">The band of depths or elevations, numbered from 1 as GDAL numbers them.</param>
    /// <param name="uncertaintyBand">The band of uncertainties, numbered from 1; not <paramref name="band"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The grid, with depths positive down, in metres, and
    /// <see cref="SurveyGrid.Uncertainty"/> in metres.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="band"/> or <paramref name="uncertaintyBand"/> is less than 1 or more than the file's bands.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="uncertaintyBand"/> is <paramref name="band"/>.</exception>
    /// <exception cref="GridFileFormatException">The file is malformed or isn't georeferenced.</exception>
    /// <exception cref="NotSupportedException">The file uses a feature outside the supported subset.</exception>
    public static GeoTiffGrid Read(Stream stream, ZPositive positive, int band, int uncertaintyBand, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        CheckBands(band, uncertaintyBand);
        return ReadCore(stream, positive, band, uncertaintyBand, cancellationToken);
    }

    /// <summary>
    /// Counts the bands (samples per pixel) of a GeoTIFF file's first image,
    /// reading only its header and image directory.
    /// </summary>
    /// <param name="path">The <c>.tif</c> file.</param>
    /// <returns>The number of bands, at least 1.</returns>
    /// <exception cref="GridFileFormatException">The header or the image directory is malformed.</exception>
    public static int CountBands(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return CountBands(stream);
    }

    /// <summary>
    /// Counts the bands (samples per pixel) of a GeoTIFF's first image,
    /// reading only its header and image directory.
    /// </summary>
    /// <param name="stream">The file's bytes; it must be seekable.</param>
    /// <returns>The number of bands, at least 1.</returns>
    /// <exception cref="GridFileFormatException">The header or the image directory is malformed.</exception>
    public static int CountBands(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return BandCount(TiffImage.Open(stream));
    }

    private static void CheckBands(int band, int uncertaintyBand)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(band, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(uncertaintyBand, 1);
        if (uncertaintyBand == band)
        {
            throw new ArgumentException(
                $"The uncertainty band ({uncertaintyBand}) is the band of depths or elevations; name another band.", nameof(uncertaintyBand));
        }
    }

    private static GeoTiffGrid ReadCore(Stream stream, ZPositive positive, int? band, int? uncertaintyBand, CancellationToken cancellationToken)
    {
        var image = TiffImage.Open(stream);
        var keys = GeoKeys.Read(image);

        long width = image.Integer(ImageWidth, 0);
        long height = image.Integer(ImageLength, 0);
        if (width < 1 || height < 1 || width > int.MaxValue || height > int.MaxValue)
        {
            throw TiffImage.Malformed($"The image is {width} x {height} pixels.");
        }

        if (width * height > SurveyGrid.MaxCells)
        {
            throw TiffImage.Malformed($"The grid has {height} rows x {width} columns, more than {SurveyGrid.MaxCells} cells.");
        }

        var sample = ReadSampleLayout(image, band, nameof(band));
        var uncertaintySample = uncertaintyBand is { } other ? ReadSampleLayout(image, other, nameof(uncertaintyBand)) : (SampleLayout?)null;
        var georeference = ReadGeoreference(image, keys, (int)width, (int)height);
        var (scale, offset, metres, description) = ReadValueTransform(image, keys, sample.Band - 1);
        var noData = ReadNoData(image);

        var depth = new float[width * height];
        var targets = new List<(SampleLayout Sample, Action<int, int, double> Store)>
        {
            (sample, (row, column, value) =>
            {
                depth[((long)row * width) + column] = double.IsNaN(value) || IsNoData(value, noData, sample)
                    ? float.NaN
                    : SurveyGrid.ToDepth(((value * scale) + offset) * metres, positive);
            }),
        };

        float[]? uncertainty = null;
        ValueTransform? uncertaintyTransform = null;
        if (uncertaintySample is { } u)
        {
            var transform = ReadValueTransform(image, keys, u.Band - 1);
            uncertaintyTransform = transform;
            var values = new float[width * height];
            uncertainty = values;

            // Uncertainty is a magnitude in metres (S-102 Ed 3.0.0 §4.4.2.1): never negated.
            targets.Add((u, (row, column, value) =>
            {
                values[((long)row * width) + column] = double.IsNaN(value) || IsNoData(value, noData, u)
                    ? float.NaN
                    : (float)(((value * transform.Scale) + transform.Offset) * transform.Metres);
            }
            ));
        }

        ReadPixels(image, targets, (int)width, (int)height, georeference.FlipRows, cancellationToken);

        var (horizontalCrs, horizontalText) = ResolveHorizontal(keys);
        var (verticalCrs, verticalDatum, verticalAxis, verticalText) = ResolveVertical(keys);

        return new GeoTiffGrid
        {
            Grid = new SurveyGrid
            {
                Rows = (int)height,
                Columns = (int)width,
                OriginX = georeference.OriginX,
                OriginY = georeference.OriginY,
                SpacingX = georeference.SpacingX,
                SpacingY = georeference.SpacingY,
                Depth = depth,
                Uncertainty = uncertainty,
                HorizontalCrs = horizontalCrs,
                HorizontalReferenceSystem = horizontalText,
            },
            RasterType = georeference.RasterType,
            Band = sample.Band,
            BandCount = sample.Bands,
            BandDescription = description,
            UncertaintyBand = uncertaintySample?.Band,
            UncertaintyBandDescription = uncertaintyTransform?.Description,
            UncertaintySampleType = uncertaintySample?.Name,
            UncertaintyMetresPerUnit = uncertaintyTransform?.Metres ?? 1,
            SampleType = sample.Name,
            Compression = TiffCodecs.Name(sample.Compression),
            IsTiled = image.Has(TileWidth),
            IsBigTiff = image.BigTiff,
            NoDataValue = noData,
            MetresPerUnit = metres,
            VerticalCrs = verticalCrs,
            VerticalDatum = verticalDatum,
            VerticalAxis = verticalAxis,
            VerticalReferenceSystem = verticalText,
        };
    }

    private static int BandCount(TiffImage image)
    {
        long samplesPerPixel = image.Integer(SamplesPerPixel, 1);
        if (samplesPerPixel is < 1 or > ushort.MaxValue)
        {
            throw TiffImage.Malformed($"SamplesPerPixel is {samplesPerPixel}.");
        }

        return (int)samplesPerPixel;
    }

    private static SampleLayout ReadSampleLayout(TiffImage image, int? band, string parameter)
    {
        int bands = BandCount(image);
        if (band is null && bands != 1)
        {
            throw new NotSupportedException(
                $"The GeoTIFF has {bands} bands (samples per pixel); one band of depths or elevations is read at a time. Name the band to read, numbered from 1 as GDAL numbers them, or extract it first, for example with gdal_translate -b 1.");
        }

        int chosen = band ?? 1;
        if (chosen > bands)
        {
            throw new ArgumentOutOfRangeException(
                parameter, chosen, $"The GeoTIFF has {bands} band{(bands == 1 ? "" : "s")}, numbered from 1; there's no band {chosen}.");
        }

        int index = chosen - 1;
        long[] bits = PerSample(image, BitsPerSample, "BitsPerSample", bands, 1);
        long[] formats = PerSample(image, SampleFormat, "SampleFormat", bands, 1);
        long planar = image.Integer(PlanarConfiguration, 1);
        if (planar is not (1 or 2))
        {
            throw TiffImage.Malformed($"PlanarConfiguration is {planar}; expected 1 (chunky) or 2 (planar).");
        }

        // One band is stored the same way whatever PlanarConfiguration says.
        bool interleaved = planar == 1 && bands > 1;
        string which = bands == 1 ? "The GeoTIFF has" : $"Band {chosen} of the GeoTIFF has";
        long bitCount = bits[index];
        long format = formats[index];
        string? name = (format, bitCount) switch
        {
            (1, 8) => "uint8",
            (1, 16) => "uint16",
            (1, 32) => "uint32",
            (2, 8) => "int8",
            (2, 16) => "int16",
            (2, 32) => "int32",
            (3, 16) => "float16",
            (3, 32) => "float32",
            (3, 64) => "float64",
            _ => null,
        };
        if (name is null)
        {
            string kind = format switch
            {
                1 => "unsigned integer",
                2 => "signed integer",
                3 => "floating-point",
                5 => "complex integer",
                6 => "complex floating-point",
                _ => $"sample format {format}",
            };
            throw new NotSupportedException(
                $"{which} {bitCount}-bit {kind} samples; only float16, float32, float64 and 8-, 16- or 32-bit integers are read.");
        }

        long compression = image.Integer(CompressionTag, TiffCodecs.None);
        if (compression is not (TiffCodecs.None or TiffCodecs.Lzw or TiffCodecs.Deflate or TiffCodecs.DeflateOld or TiffCodecs.PackBits))
        {
            throw new NotSupportedException(
                $"The GeoTIFF is compressed with {TiffCodecs.Name(compression)}; only none, LZW, Deflate and PackBits are read. Rewrite it, for example with gdal_translate -co COMPRESS=DEFLATE.");
        }

        long predictor = image.Integer(PredictorTag, 1);
        if (predictor is not (1 or 2 or 3) || (predictor == 3 && format != 3))
        {
            throw new NotSupportedException($"The GeoTIFF uses predictor {predictor} with {name} samples; only predictor 1 or 2, or 3 with floating-point samples, is read.");
        }

        int bytes = (int)bitCount / 8;
        int pixelBytes = bytes;
        int sampleOffset = 0;
        if (interleaved)
        {
            // Each pixel holds every band's sample in turn (TIFF 6.0 §8, PlanarConfiguration = 1).
            if (bits.Any(b => b is < 8 or > 64 || b % 8 != 0))
            {
                throw new NotSupportedException(
                    $"The GeoTIFF interleaves samples of {string.Join(", ", bits.Distinct())} bits; only whole-byte samples of up to 64 bits are read from an interleaved (chunky) file. Extract the band first, for example with gdal_translate -b {chosen}.");
            }

            if (predictor != 1 && bits.Any(b => b != bitCount))
            {
                throw new NotSupportedException(
                    $"The GeoTIFF uses predictor {predictor} on interleaved samples of different sizes ({string.Join(", ", bits)} bits); only samples of one size are read with a predictor.");
            }

            pixelBytes = (int)(bits.Sum() / 8);
            sampleOffset = (int)(bits.Take(index).Sum() / 8);
        }

        return new SampleLayout(
            Name: name,
            Format: (int)format,
            Bytes: bytes,
            Compression: compression,
            Predictor: (int)predictor,
            Band: chosen,
            Bands: bands,
            Interleaved: interleaved,
            PixelBytes: pixelBytes,
            SampleOffset: sampleOffset);
    }

    // A per-sample field (TIFF 6.0 §8: N = SamplesPerPixel). One value for all samples is also accepted.
    private static long[] PerSample(TiffImage image, ushort tag, string name, int bands, long fallback)
    {
        var values = image.Integers(tag);
        if (values is null)
        {
            return Enumerable.Repeat(fallback, bands).ToArray();
        }

        if (values.Length == bands)
        {
            return values;
        }

        if (values.Length == 1)
        {
            return Enumerable.Repeat(values[0], bands).ToArray();
        }

        throw TiffImage.Malformed($"{name} has {values.Length} values; the image has {bands} samples per pixel.");
    }

    private static Georeference ReadGeoreference(TiffImage image, GeoKeys keys, int width, int height)
    {
        int? rasterKey = keys.Short(GeoKeys.RasterType);
        var rasterType = rasterKey switch
        {
            null or 1 => GeoTiffRasterType.PixelIsArea,
            2 => GeoTiffRasterType.PixelIsPoint,
            _ => throw TiffImage.Malformed($"GTRasterTypeGeoKey is {rasterKey}; expected 1 (PixelIsArea) or 2 (PixelIsPoint)."),
        };

        // Model x = a·i + b·j + c, y = d·i + e·j + f for raster coordinates (i, j).
        double a, b, c, d, e, f;
        var transformation = image.Doubles(ModelTransformation);
        var pixelScale = image.Doubles(ModelPixelScale);
        var tiepoints = image.Doubles(ModelTiepoint);
        if (transformation is not null)
        {
            if (transformation.Length != 16)
            {
                throw TiffImage.Malformed($"ModelTransformation has {transformation.Length} values; expected 16.");
            }

            (a, b, c) = (transformation[0], transformation[1], transformation[3]);
            (d, e, f) = (transformation[4], transformation[5], transformation[7]);
            if (b != 0 || d != 0)
            {
                throw new NotSupportedException(
                    "The GeoTIFF's ModelTransformation rotates or shears the grid; S-102 grids are aligned with the CRS's axes. Warp it to a north-up grid first, for example with gdalwarp.");
            }
        }
        else if (pixelScale is not null && tiepoints is not null)
        {
            if (pixelScale.Length < 2 || tiepoints.Length < 6)
            {
                throw TiffImage.Malformed("ModelPixelScale needs at least 2 values and ModelTiepoint 6.");
            }

            if (tiepoints.Length > 6)
            {
                throw new NotSupportedException(
                    $"The GeoTIFF has {tiepoints.Length / 6} tie points (ground control points); only a grid with one tie point and a pixel scale is read. Warp it first, for example with gdalwarp.");
            }

            double i0 = tiepoints[0];
            double j0 = tiepoints[1];
            (a, b, c) = (pixelScale[0], 0, tiepoints[3] - (i0 * pixelScale[0]));
            (d, e, f) = (0, -pixelScale[1], tiepoints[4] + (j0 * pixelScale[1]));
        }
        else
        {
            throw TiffImage.Malformed(
                "The TIFF isn't georeferenced: it has neither ModelPixelScale and ModelTiepoint nor ModelTransformation.");
        }

        if (!double.IsFinite(a) || !double.IsFinite(c) || !double.IsFinite(e) || !double.IsFinite(f) || a == 0 || e == 0)
        {
            throw TiffImage.Malformed($"The pixel size ({Text(a)} by {Text(-e)}) or the tie point isn't usable.");
        }

        if (a < 0)
        {
            throw new NotSupportedException("The GeoTIFF's columns run east to west; only grids whose columns run west to east are read.");
        }

        // Where a pixel's value lies, in raster coordinates from its corner.
        double centre = rasterType == GeoTiffRasterType.PixelIsArea ? 0.5 : 0;

        // e < 0: the first row is the northern one, and S-102's row 0 is the last.
        bool flipRows = e < 0;
        double southRow = flipRows ? height - 1 : 0;
        return new Georeference(
            OriginX: (a * centre) + c,
            OriginY: (e * (southRow + centre)) + f,
            SpacingX: a,
            SpacingY: Math.Abs(e),
            FlipRows: flipRows,
            RasterType: rasterType);
    }

    private static ValueTransform ReadValueTransform(TiffImage image, GeoKeys keys, int sampleIndex)
    {
        double scale = 1;
        double offset = 0;
        string? unitType = null;
        string? description = null;
        string sampleText = sampleIndex.ToString(CultureInfo.InvariantCulture);
        if (image.Ascii(GdalMetadata) is { Length: > 0 } xml)
        {
            XElement root;
            try
            {
                root = XElement.Parse(xml);
            }
            catch (XmlException ex)
            {
                throw TiffImage.Malformed($"GDAL_METADATA isn't XML: {ex.Message}");
            }

            foreach (var item in root.Elements("Item"))
            {
                // GDAL numbers the samples from 0; an item without one is the dataset's.
                var band = ((string?)item.Attribute("sample"))?.Trim();
                if (band is not null && band != sampleText)
                {
                    continue;
                }

                var text = item.Value.Trim();
                switch (((string?)item.Attribute("role"))?.ToLowerInvariant())
                {
                    case "scale":
                        scale = Number(text, "the GDAL scale");
                        break;
                    case "offset":
                        offset = Number(text, "the GDAL offset");
                        break;
                    case "unittype":
                        unitType = text;
                        break;
                    case "description":
                        description = text.Length == 0 ? null : text;
                        break;
                }
            }
        }

        double? fromKey = keys.Short(GeoKeys.VerticalUnits) switch
        {
            null => null,
            9001 => 1,
            9002 => 0.3048,
            9003 => 1200d / 3937,
            int code => throw new NotSupportedException(
                $"VerticalUnitsGeoKey is {code}; only metres (9001), feet (9002) and US survey feet (9003) are read."),
        };
        double? fromGdal = unitType?.ToLowerInvariant() switch
        {
            null or "" => null,
            "m" or "metre" or "meter" or "metres" or "meters" => 1,
            "ft" or "foot" or "feet" or "international foot" => 0.3048,
            "us-ft" or "ftus" or "us survey foot" or "us survey feet" => 1200d / 3937,
            _ => throw new NotSupportedException($"The GDAL unit type is '{unitType}'; only metres, feet and US survey feet are read."),
        };
        if (fromKey is { } key && fromGdal is { } gdal && key != gdal)
        {
            throw TiffImage.Malformed($"VerticalUnitsGeoKey and the GDAL unit type ('{unitType}') disagree.");
        }

        return new ValueTransform(scale, offset, fromKey ?? fromGdal ?? 1, description);
    }

    private static double? ReadNoData(TiffImage image)
    {
        var text = image.Ascii(GdalNoData)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.ToLowerInvariant() is "nan" or "-nan" ? double.NaN : Number(text, "GDAL_NODATA");
    }

    private static bool IsNoData(double value, double? noData, SampleLayout sample) => noData switch
    {
        null => false,
        double nd when sample.Format == 3 && sample.Bytes <= 4 => (float)value == (float)nd,
        double nd => value == nd,
    };

    // Reads the targets' bands. Interleaved (chunky) blocks hold every band, so
    // each block is decoded once for all the targets; planar data has one set
    // of blocks per band, read a band at a time.
    private static void ReadPixels(
        TiffImage image,
        IReadOnlyList<(SampleLayout Sample, Action<int, int, double> Store)> targets,
        int width,
        int height,
        bool flipRows,
        CancellationToken cancellationToken)
    {
        var layout = targets[0].Sample;
        bool tiled = image.Has(TileWidth);
        int blockWidth;
        int blockHeight;
        long[]? offsets;
        long[]? counts;
        if (tiled)
        {
            blockWidth = (int)Math.Clamp(image.Integer(TileWidth, 0), 0, int.MaxValue);
            blockHeight = (int)Math.Clamp(image.Integer(TileLength, 0), 0, int.MaxValue);
            offsets = image.Integers(TileOffsets);
            counts = image.Integers(TileByteCounts);
        }
        else
        {
            blockWidth = width;
            blockHeight = (int)Math.Min(image.Integer(RowsPerStrip, height), height);
            offsets = image.Integers(StripOffsets);
            counts = image.Integers(StripByteCounts);
        }

        string kind = tiled ? "tile" : "strip";
        if (blockWidth < 1 || blockHeight < 1)
        {
            throw TiffImage.Malformed($"The {kind} size is {blockWidth} x {blockHeight}.");
        }

        // Chunky data holds every band's samples in each block; planar data has
        // one set of blocks per band, the first band's first (TIFF 6.0 §8), and
        // the bands' samples may differ in size.
        long largestBlock = 0;
        foreach (var (sample, _) in targets)
        {
            long bytes = (long)blockWidth * sample.PixelBytes * blockHeight;
            if (bytes > MaxBlockBytes)
            {
                throw new NotSupportedException($"A {kind} is {bytes} bytes decompressed, more than {MaxBlockBytes}.");
            }

            largestBlock = Math.Max(largestBlock, bytes);
        }

        int across = (int)((width + (long)blockWidth - 1) / blockWidth);
        int down = (int)((height + (long)blockHeight - 1) / blockHeight);
        long blocks = (long)across * down;
        long planes = layout.Interleaved ? 1 : layout.Bands;
        long needed = blocks * planes;
        int stride = layout.Interleaved ? layout.Bands : 1;
        if (offsets is null || offsets.Length < needed)
        {
            throw TiffImage.Malformed($"The TIFF needs {needed} {kind} offsets and has {offsets?.Length ?? 0}.");
        }

        if (counts is not null && counts.Length < needed)
        {
            throw TiffImage.Malformed($"The TIFF needs {needed} {kind} byte counts and has {counts.Length}.");
        }

        if (counts is null && layout.Compression != TiffCodecs.None)
        {
            throw TiffImage.Malformed($"A compressed TIFF has no {kind} byte counts.");
        }

        var passes = layout.Interleaved
            ? [targets]
            : targets.Select(target => (IReadOnlyList<(SampleLayout Sample, Action<int, int, double> Store)>)[target]).ToArray();

        var decoded = new byte[largestBlock];
        var scratch = layout.Predictor == 3 ? new byte[largestBlock / blockHeight] : [];
        byte[] compressed = [];

        // After predictor 3 the samples are big-endian, whatever the file's order.
        bool bigEndian = layout.Predictor == 3 || image.BigEndian;
        foreach (var pass in passes)
        {
            long first = layout.Interleaved ? 0 : blocks * (pass[0].Sample.Band - 1);
            long rowBytes = (long)blockWidth * pass[0].Sample.PixelBytes;
            for (int block = 0; block < blocks; block++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int top = block / across * blockHeight;
                int left = block % across * blockWidth;

                // A strip at the bottom holds only the rows left; a tile is always whole.
                int rows = tiled ? blockHeight : Math.Min(blockHeight, height - top);
                var output = decoded.AsSpan(0, (int)(rowBytes * rows));
                long stored = first + block;
                string name = $"{(tiled ? "Tile" : "Strip")} {stored}";

                long count = counts?[stored] ?? output.Length;
                if (count < 0 || count > image.Length || count > int.MaxValue)
                {
                    throw TiffImage.Malformed($"{name}'s byte count ({count}) is larger than the file.");
                }

                if (offsets[stored] == 0 && count == 0)
                {
                    // A sparse block (GDAL SPARSE_OK): no data.
                    output.Clear();
                    StoreBlock(output, rows, null);
                    continue;
                }

                if (compressed.Length < count)
                {
                    compressed = new byte[count];
                }

                var input = compressed.AsSpan(0, (int)count);
                image.ReadAt(offsets[stored], input, name);
                TiffCodecs.Decompress(layout.Compression, input, output, name);
                for (int r = 0; r < rows; r++)
                {
                    var row = output.Slice((int)(r * rowBytes), (int)rowBytes);
                    if (layout.Predictor == 2)
                    {
                        TiffCodecs.UndoHorizontalPredictor(row, pass[0].Sample.Bytes, stride, image.BigEndian);
                    }
                    else if (layout.Predictor == 3)
                    {
                        TiffCodecs.UndoFloatingPointPredictor(row, pass[0].Sample.Bytes, stride, scratch.AsSpan(0, (int)rowBytes));
                    }
                }

                StoreBlock(output, rows, bigEndian);

                void StoreBlock(ReadOnlySpan<byte> pixels, int blockRows, bool? order)
                {
                    foreach (var (sample, store) in pass)
                    {
                        for (int r = 0; r < blockRows && top + r < height; r++)
                        {
                            int y = top + r;
                            int target = flipRows ? height - 1 - y : y;
                            var row = pixels.Slice((int)(r * rowBytes), (int)rowBytes);
                            for (int x = 0; x < blockWidth && left + x < width; x++)
                            {
                                store(target, left + x, order is { } be ? Sample(row[((x * sample.PixelBytes) + sample.SampleOffset)..], sample, be) : double.NaN);
                            }
                        }
                    }
                }
            }
        }
    }

    private static double Sample(ReadOnlySpan<byte> bytes, SampleLayout sample, bool bigEndian) => (sample.Format, sample.Bytes) switch
    {
        (1, 1) => bytes[0],
        (2, 1) => (sbyte)bytes[0],
        (1, 2) => TiffImage.U16(bytes, bigEndian),
        (2, 2) => (short)TiffImage.U16(bytes, bigEndian),
        (1, 4) => TiffImage.U32(bytes, bigEndian),
        (2, 4) => (int)TiffImage.U32(bytes, bigEndian),
        (3, 2) => (double)(bigEndian ? BinaryPrimitives.ReadHalfBigEndian(bytes) : BinaryPrimitives.ReadHalfLittleEndian(bytes)),
        (3, 4) => bigEndian ? BinaryPrimitives.ReadSingleBigEndian(bytes) : BinaryPrimitives.ReadSingleLittleEndian(bytes),
        _ => bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(bytes) : BinaryPrimitives.ReadDoubleLittleEndian(bytes),
    };

    private static (int? Epsg, string? Text) ResolveHorizontal(GeoKeys keys)
    {
        var text = keys.Describe(GeoKeys.ModelType, GeoKeys.ProjectedType, GeoKeys.GeographicType, GeoKeys.Citation);
        int? model = keys.Short(GeoKeys.ModelType);
        if (model == 3)
        {
            throw new NotSupportedException("The GeoTIFF is in a geocentric CRS (GTModelTypeGeoKey 3); S-102 grids are geographic or projected.");
        }

        int? code = model switch
        {
            1 => keys.Short(GeoKeys.ProjectedType),
            2 => keys.Short(GeoKeys.GeographicType),
            _ => keys.Short(GeoKeys.ProjectedType) ?? keys.Short(GeoKeys.GeographicType),
        };
        int? epsg = code is > 0 and < GeoKeys.UserDefined ? code : null;
        return (epsg, text.Length == 0 ? null : text);
    }

    private static (int? Crs, int? Datum, ZPositive? Axis, string? Text) ResolveVertical(GeoKeys keys)
    {
        var text = keys.Describe(GeoKeys.VerticalType, GeoKeys.VerticalCitation, GeoKeys.VerticalDatum, GeoKeys.VerticalUnits);
        int? code = keys.Short(GeoKeys.VerticalType);
        int? crs = code is > 0 and < GeoKeys.UserDefined ? code : null;
        int? datum = null;
        ZPositive? axis = null;
        if (crs is { } epsg)
        {
            if (VerticalCrsDatums.TryGetValue(epsg, out var known))
            {
                (datum, axis) = (known.Datum, known.Axis);
            }
            else if (VerticalCrsAxes.TryGetValue(epsg, out var direction))
            {
                axis = direction;
            }
        }

        return (crs, datum, axis, text.Length == 0 ? null : text);
    }

    private static double Number(string text, string what) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : throw TiffImage.Malformed($"{what} '{text}' isn't a number.");

    private static string Text(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    /// <summary>The chosen band's sample type and where its samples are in a block.</summary>
    /// <param name="Name">The sample type, such as <c>float32</c>.</param>
    /// <param name="Format">The band's SampleFormat: 1 unsigned, 2 signed, 3 floating point.</param>
    /// <param name="Bytes">The band's bytes per sample.</param>
    /// <param name="Compression">The TIFF compression code.</param>
    /// <param name="Predictor">The TIFF predictor: 1, 2 or 3.</param>
    /// <param name="Band">The band, from 1.</param>
    /// <param name="Bands">The samples per pixel.</param>
    /// <param name="Interleaved">Whether each block holds every band's samples (chunky, with more than one band).</param>
    /// <param name="PixelBytes">The bytes from one pixel to the next in a block's row.</param>
    /// <param name="SampleOffset">The band's byte offset within a pixel.</param>
    private readonly record struct SampleLayout(
        string Name, int Format, int Bytes, long Compression, int Predictor, int Band, int Bands, bool Interleaved, int PixelBytes, int SampleOffset);

    /// <summary>A band's GDAL scale and offset, its factor to metres and its description.</summary>
    /// <param name="Scale">The GDAL scale, 1 when none.</param>
    /// <param name="Offset">The GDAL offset, 0 when none.</param>
    /// <param name="Metres">The factor from the file's z units to metres.</param>
    /// <param name="Description">The band's GDAL description, or <c>null</c>.</param>
    private readonly record struct ValueTransform(double Scale, double Offset, double Metres, string? Description);

    private readonly record struct Georeference(
        double OriginX, double OriginY, double SpacingX, double SpacingY, bool FlipRows, GeoTiffRasterType RasterType);
}
