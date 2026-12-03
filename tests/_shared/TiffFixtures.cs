using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace EncDotNet.S100.TestSupport;

/// <summary>
/// Writes small synthetic GeoTIFFs for the GeoTIFF reader and
/// <c>s100 s102 convert</c> tests: classic TIFF or BigTIFF, either byte
/// order, strips or tiles, no compression, LZW, Deflate or PackBits,
/// predictors 1 to 3, integer or floating-point samples, one or more bands
/// interleaved (chunky) or planar, and the GeoTIFF tags and GeoKeys the
/// reader uses.
/// </summary>
public static class TiffFixtures
{
    /// <summary>The sample types the writer can produce.</summary>
    public enum SampleType
    {
        Float32,
        Float64,
        Float16,
        Int8,
        UInt8,
        Int16,
        UInt16,
        Int32,
        UInt32,
    }

    /// <summary>What to write. Values are row-major, the first row first (north for a north-up file).</summary>
    internal sealed record GeoTiff
    {
        public int Width { get; init; } = 4;

        public int Height { get; init; } = 3;

        /// <summary>Width × Height values; NaN is written as NaN (floats) or left to <see cref="NoData"/>.</summary>
        public double[] Values { get; init; } = [];

        public SampleType Type { get; init; } = SampleType.Float32;

        public bool BigEndian { get; init; }

        public bool BigTiff { get; init; }

        /// <summary>The TIFF compression code: 1 none, 5 LZW, 8 Deflate, 32773 PackBits; others are written raw, for refusal tests.</summary>
        public int Compression { get; init; } = 1;

        public int Predictor { get; init; } = 1;

        /// <summary>Rows per strip; ignored when <see cref="TileWidth"/> is set.</summary>
        public int RowsPerStrip { get; init; } = 1;

        public int? TileWidth { get; init; }

        public int? TileHeight { get; init; }

        public int SamplesPerPixel { get; init; } = 1;

        /// <summary>
        /// Each band's values, Width × Height each, for a file of
        /// <see cref="SamplesPerPixel"/> bands; null writes <see cref="Values"/> in every band.
        /// </summary>
        public double[][]? Bands { get; init; }

        /// <summary>Each band's sample type; null writes <see cref="Type"/> in every band.</summary>
        public SampleType[]? BandTypes { get; init; }

        /// <summary>PlanarConfiguration: 1 interleaves the bands in each pixel (chunky), 2 stores one plane per band.</summary>
        public int PlanarConfiguration { get; init; } = 1;

        /// <summary>SampleFormat values written in place of the band types' own, for refusal tests.</summary>
        public int[]? SampleFormats { get; init; }

        /// <summary>ExtraSamples values (tag 338), such as [2] for one unassociated alpha band; null leaves it out.</summary>
        public int[]? ExtraSamples { get; init; }

        public double[]? PixelScale { get; init; } = [2, 2, 0];

        public double[]? Tiepoint { get; init; } = [0, 0, 0, 500_000, 4_500_000, 0];

        public double[]? Transformation { get; init; }

        /// <summary>GTModelTypeGeoKey; null leaves it out.</summary>
        public int? ModelType { get; init; } = 1;

        /// <summary>GTRasterTypeGeoKey; null leaves it out (PixelIsArea by default).</summary>
        public int? RasterType { get; init; } = 1;

        public int? ProjectedCrs { get; init; } = 32618;

        public int? GeographicCrs { get; init; }

        public int? VerticalCrs { get; init; }

        public int? VerticalUnits { get; init; }

        public string? Citation { get; init; }

        public string? NoData { get; init; }

        public string? GdalMetadata { get; init; }

        /// <summary>An ImageWidth to write in place of <see cref="Width"/>, for size-limit tests.</summary>
        public long? DeclaredWidth { get; init; }

        /// <summary>An ImageLength to write in place of <see cref="Height"/>.</summary>
        public long? DeclaredHeight { get; init; }

        /// <summary>Leave out the GeoKey directory entirely.</summary>
        public bool NoGeoKeys { get; init; }
    }

    /// <summary>A north-up 4 × 3 grid of elevations on UTM 18N, 2 m pixels, PixelIsArea: the reader tests' base case.</summary>
    internal static GeoTiff Elevations() => new()
    {
        Values = [-10, -11, -12, -13, -9, double.NaN, -8, -7, -5, -4, -3, -2],
    };

    /// <summary>Encodes <paramref name="tiff"/>.</summary>
    internal static byte[] Write(GeoTiff tiff)
    {
        bool tiled = tiff.TileWidth is not null;
        int blockWidth = tiff.TileWidth ?? tiff.Width;
        int blockHeight = tiled ? tiff.TileHeight ?? tiff.TileWidth ?? 16 : tiff.RowsPerStrip;
        int across = (tiff.Width + blockWidth - 1) / blockWidth;
        int down = (tiff.Height + blockHeight - 1) / blockHeight;
        int spp = tiff.SamplesPerPixel;
        var types = tiff.BandTypes ?? Enumerable.Repeat(tiff.Type, spp).ToArray();
        bool planar = tiff.PlanarConfiguration == 2;

        // Planar data has one set of blocks per band, the first band's first.
        var blocks = new List<byte[]>();
        for (int plane = 0; plane < (planar ? spp : 1); plane++)
        {
            int[] bands = planar ? [plane] : [.. Enumerable.Range(0, spp)];
            int pixelBytes = bands.Sum(b => Size(types[b]));
            for (int by = 0; by < down; by++)
            {
                for (int bx = 0; bx < across; bx++)
                {
                    int rows = tiled ? blockHeight : Math.Min(blockHeight, tiff.Height - (by * blockHeight));
                    int rowBytes = blockWidth * pixelBytes;
                    var raw = new byte[rows * rowBytes];
                    for (int r = 0; r < rows; r++)
                    {
                        var row = raw.AsSpan(r * rowBytes, rowBytes);
                        for (int c = 0; c < blockWidth; c++)
                        {
                            int y = (by * blockHeight) + r;
                            int x = (bx * blockWidth) + c;
                            int offset = c * pixelBytes;
                            foreach (int band in bands)
                            {
                                var source = tiff.Bands?[band] ?? tiff.Values;
                                double value = y < tiff.Height && x < tiff.Width ? source[(y * tiff.Width) + x] : 0;
                                WriteSample(row[offset..], types[band], value, tiff.Predictor == 3 || tiff.BigEndian);
                                offset += Size(types[band]);
                            }
                        }

                        // In chunky data a sample is differenced against the same sample of the pixel before.
                        if (tiff.Predictor == 2)
                        {
                            ApplyHorizontalPredictor(row, Size(types[bands[0]]), bands.Length, tiff.BigEndian);
                        }
                        else if (tiff.Predictor == 3)
                        {
                            ApplyFloatingPointPredictor(row, Size(types[bands[0]]), bands.Length);
                        }
                    }

                    blocks.Add(tiff.Compression switch
                    {
                        5 => Lzw(raw),
                        8 or 32946 => Deflate(raw),
                        32773 => PackBits(raw),
                        _ => raw,
                    });
                }
            }
        }

        // Fields, sorted by tag when written.
        var fields = new List<(ushort Tag, ushort Type, byte[] Data, int Count)>();
        var e = new Encoder(tiff.BigEndian);
        void Short(ushort tag, params int[] values) => fields.Add((tag, 3, e.Shorts(values), values.Length));
        void Long(ushort tag, params long[] values) =>
            fields.Add(tiff.BigTiff ? (tag, (ushort)16, e.Longs8(values), values.Length) : (tag, (ushort)4, e.Longs(values), values.Length));
        void Doubles(ushort tag, double[] values) => fields.Add((tag, 12, e.Doubles(values), values.Length));
        void Ascii(ushort tag, string text)
        {
            var data = Encoding.ASCII.GetBytes(text + "\0");
            fields.Add((tag, 2, data, data.Length));
        }

        Long(256, tiff.DeclaredWidth ?? tiff.Width);
        Long(257, tiff.DeclaredHeight ?? tiff.Height);
        Short(258, types.Select(t => Size(t) * 8).ToArray());
        Short(259, tiff.Compression);
        Short(262, 1);
        Short(277, spp);
        Short(284, tiff.PlanarConfiguration);
        if (tiff.Predictor != 1)
        {
            Short(317, tiff.Predictor);
        }

        if (tiff.ExtraSamples is { } extra)
        {
            Short(338, extra);
        }

        Short(339, tiff.SampleFormats ?? types.Select(Format).ToArray());

        // Offsets are filled in once the layout is known; reserve the fields now.
        var placeholder = new long[blocks.Count];
        if (tiled)
        {
            Long(322, blockWidth);
            Long(323, blockHeight);
            Long(324, placeholder);
            Long(325, blocks.Select(b => (long)b.Length).ToArray());
        }
        else
        {
            Long(273, placeholder);
            Long(278, blockHeight);
            Long(279, blocks.Select(b => (long)b.Length).ToArray());
        }

        if (tiff.PixelScale is { } scale)
        {
            Doubles(33550, scale);
        }

        if (tiff.Tiepoint is { } tiepoint)
        {
            Doubles(33922, tiepoint);
        }

        if (tiff.Transformation is { } transformation)
        {
            Doubles(34264, transformation);
        }

        if (!tiff.NoGeoKeys)
        {
            var keys = new List<int[]>();
            string asciiParams = string.Empty;
            if (tiff.ModelType is { } model) keys.Add([1024, 0, 1, model]);
            if (tiff.RasterType is { } raster) keys.Add([1025, 0, 1, raster]);
            if (tiff.Citation is { } citation)
            {
                keys.Add([1026, 34737, citation.Length + 1, asciiParams.Length]);
                asciiParams += citation + "|";
            }

            if (tiff.GeographicCrs is { } geographic) keys.Add([2048, 0, 1, geographic]);
            if (tiff.ProjectedCrs is { } projected) keys.Add([3072, 0, 1, projected]);
            if (tiff.VerticalCrs is { } vertical) keys.Add([4096, 0, 1, vertical]);
            if (tiff.VerticalUnits is { } units) keys.Add([4099, 0, 1, units]);
            Short(34735, [1, 1, 0, keys.Count, .. keys.SelectMany(k => k)]);
            if (asciiParams.Length > 0)
            {
                Ascii(34737, asciiParams);
            }
        }

        if (tiff.GdalMetadata is { } metadata)
        {
            Ascii(42112, metadata);
        }

        if (tiff.NoData is { } noData)
        {
            Ascii(42113, noData);
        }

        fields.Sort((x, y) => x.Tag.CompareTo(y.Tag));

        // Layout: header, pixel data, IFD, out-of-line values.
        int headerSize = tiff.BigTiff ? 16 : 8;
        int entrySize = tiff.BigTiff ? 20 : 12;
        int inlineSize = tiff.BigTiff ? 8 : 4;
        var offsets = new long[blocks.Count];
        long position = headerSize;
        for (int i = 0; i < blocks.Count; i++)
        {
            offsets[i] = position;
            position += blocks[i].Length;
        }

        position += position % 2;
        long ifdOffset = position;
        long ifdSize = (tiff.BigTiff ? 8 : 2) + (fields.Count * entrySize) + (tiff.BigTiff ? 8 : 4);
        long valuesOffset = ifdOffset + ifdSize;

        // Now the offsets are known, rewrite the offsets field.
        int offsetsIndex = fields.FindIndex(f => f.Tag == (tiled ? 324 : 273));
        var offsetsField = fields[offsetsIndex];
        fields[offsetsIndex] = (offsetsField.Tag, offsetsField.Type, tiff.BigTiff ? e.Longs8(offsets) : e.Longs(offsets), offsets.Length);

        using var stream = new MemoryStream();
        var header = new byte[headerSize];
        header[0] = header[1] = (byte)(tiff.BigEndian ? 'M' : 'I');
        e.Put16(header.AsSpan(2), tiff.BigTiff ? 43 : 42);
        if (tiff.BigTiff)
        {
            e.Put16(header.AsSpan(4), 8);
            e.Put64(header.AsSpan(8), ifdOffset);
        }
        else
        {
            e.Put32(header.AsSpan(4), ifdOffset);
        }

        stream.Write(header);
        foreach (var block in blocks)
        {
            stream.Write(block);
        }

        while (stream.Length < ifdOffset)
        {
            stream.WriteByte(0);
        }

        var ifd = new byte[ifdSize];
        var values = new MemoryStream();
        int at = 0;
        if (tiff.BigTiff)
        {
            e.Put64(ifd, fields.Count);
            at = 8;
        }
        else
        {
            e.Put16(ifd, fields.Count);
            at = 2;
        }

        foreach (var (tag, type, data, count) in fields)
        {
            var entry = ifd.AsSpan(at, entrySize);
            e.Put16(entry, tag);
            e.Put16(entry[2..], type);
            if (tiff.BigTiff)
            {
                e.Put64(entry[4..], count);
            }
            else
            {
                e.Put32(entry[4..], count);
            }

            var valueField = entry[(tiff.BigTiff ? 12 : 8)..];
            if (data.Length <= inlineSize)
            {
                data.CopyTo(valueField);
            }
            else
            {
                long offset = valuesOffset + values.Length;
                if (tiff.BigTiff)
                {
                    e.Put64(valueField, offset);
                }
                else
                {
                    e.Put32(valueField, offset);
                }

                values.Write(data);
                if (values.Length % 2 == 1)
                {
                    values.WriteByte(0);
                }
            }

            at += entrySize;
        }

        stream.Write(ifd);
        values.Position = 0;
        values.CopyTo(stream);
        return stream.ToArray();
    }

    /// <summary>TIFF LZW (MSB-first codes, early change), as libtiff writes it.</summary>
    internal static byte[] Lzw(byte[] data)
    {
        var output = new List<byte>();
        long bitBuffer = 0;
        int bitCount = 0;
        int width = 9;
        void Emit(int code)
        {
            bitBuffer = (bitBuffer << width) | (uint)code;
            bitCount += width;
            while (bitCount >= 8)
            {
                output.Add((byte)(bitBuffer >> (bitCount - 8)));
                bitCount -= 8;
            }

            bitBuffer &= (1L << bitCount) - 1;
        }

        var table = new Dictionary<(int, byte), int>();
        int next = 258;
        Emit(256);
        int current = -1;
        foreach (byte value in data)
        {
            if (current < 0)
            {
                current = value;
                continue;
            }

            if (table.TryGetValue((current, value), out int code))
            {
                current = code;
                continue;
            }

            Emit(current);
            table[(current, value)] = next++;
            if (next == 1 << width && width < 12)
            {
                width++;
            }

            current = value;
            if (next >= 4093)
            {
                Emit(current);
                current = -1;
                Emit(256);
                table.Clear();
                next = 258;
                width = 9;
            }
        }

        if (current >= 0)
        {
            Emit(current);
            next++;
            if (next == 1 << width && width < 12)
            {
                width++;
            }
        }

        Emit(257);
        if (bitCount > 0)
        {
            output.Add((byte)(bitBuffer << (8 - bitCount)));
        }

        return [.. output];
    }

    private static byte[] Deflate(byte[] data)
    {
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return stream.ToArray();
    }

    private static byte[] PackBits(byte[] data)
    {
        var output = new List<byte>();
        int i = 0;
        while (i < data.Length)
        {
            int run = 1;
            while (i + run < data.Length && run < 128 && data[i + run] == data[i])
            {
                run++;
            }

            if (run >= 2)
            {
                output.Add((byte)(sbyte)(1 - run));
                output.Add(data[i]);
                i += run;
                continue;
            }

            int start = i;
            while (i < data.Length && i - start < 128 && !(i + 1 < data.Length && data[i + 1] == data[i]))
            {
                i++;
            }

            if (i == start)
            {
                i++;
            }

            output.Add((byte)(i - start - 1));
            output.AddRange(data.AsSpan(start, i - start).ToArray());
        }

        return [.. output];
    }

    // TIFF 6.0 §14; stride is the samples per pixel in the row.
    private static void ApplyHorizontalPredictor(Span<byte> row, int bytes, int stride, bool bigEndian)
    {
        int samples = row.Length / bytes;
        var e = new Encoder(bigEndian);
        for (int i = samples - 1; i >= stride; i--)
        {
            int j = i - stride;
            switch (bytes)
            {
                case 1:
                    row[i] -= row[j];
                    break;
                case 2:
                    e.Put16(row[(i * 2)..], (ushort)(e.Get16(row[(i * 2)..]) - e.Get16(row[(j * 2)..])));
                    break;
                case 4:
                    e.Put32(row[(i * 4)..], (uint)(e.Get32(row[(i * 4)..]) - e.Get32(row[(j * 4)..])));
                    break;
                default:
                    e.Put64(row[(i * 8)..], (long)(e.Get64(row[(i * 8)..]) - e.Get64(row[(j * 8)..])));
                    break;
            }
        }
    }

    // TIFF Technical Note 3, as libtiff's fpDiff: samples arrive big-endian; split
    // the row's samples into byte planes, most significant first, then difference
    // each byte against the one stride (samples per pixel) bytes before it.
    private static void ApplyFloatingPointPredictor(Span<byte> row, int bytes, int stride)
    {
        int samples = row.Length / bytes;
        var copy = row.ToArray();
        for (int i = 0; i < samples; i++)
        {
            for (int b = 0; b < bytes; b++)
            {
                row[(b * samples) + i] = copy[(i * bytes) + b];
            }
        }

        for (int i = row.Length - 1; i >= stride; i--)
        {
            row[i] -= row[i - stride];
        }
    }

    private static void WriteSample(Span<byte> target, SampleType type, double value, bool bigEndian)
    {
        var e = new Encoder(bigEndian);
        switch (type)
        {
            case SampleType.Float32:
                e.Put32(target, BitConverter.SingleToUInt32Bits((float)value));
                break;
            case SampleType.Float64:
                e.Put64(target, (long)BitConverter.DoubleToUInt64Bits(value));
                break;
            case SampleType.Float16:
                e.Put16(target, BitConverter.HalfToUInt16Bits((Half)value));
                break;
            case SampleType.Int8:
                target[0] = (byte)(sbyte)value;
                break;
            case SampleType.UInt8:
                target[0] = (byte)value;
                break;
            case SampleType.Int16:
                e.Put16(target, (ushort)(short)value);
                break;
            case SampleType.UInt16:
                e.Put16(target, (ushort)value);
                break;
            case SampleType.Int32:
                e.Put32(target, (uint)(int)value);
                break;
            default:
                e.Put32(target, (uint)value);
                break;
        }
    }

    private static int Size(SampleType type) => type switch
    {
        SampleType.Float64 => 8,
        SampleType.Float32 or SampleType.Int32 or SampleType.UInt32 => 4,
        SampleType.Float16 or SampleType.Int16 or SampleType.UInt16 => 2,
        _ => 1,
    };

    private static int Format(SampleType type) => type switch
    {
        SampleType.Float32 or SampleType.Float64 or SampleType.Float16 => 3,
        SampleType.Int8 or SampleType.Int16 or SampleType.Int32 => 2,
        _ => 1,
    };

    private readonly struct Encoder(bool bigEndian)
    {
        public void Put16(Span<byte> target, long value)
        {
            if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(target, (ushort)value);
            else BinaryPrimitives.WriteUInt16LittleEndian(target, (ushort)value);
        }

        public void Put32(Span<byte> target, long value)
        {
            if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(target, (uint)value);
            else BinaryPrimitives.WriteUInt32LittleEndian(target, (uint)value);
        }

        public void Put64(Span<byte> target, long value)
        {
            if (bigEndian) BinaryPrimitives.WriteUInt64BigEndian(target, (ulong)value);
            else BinaryPrimitives.WriteUInt64LittleEndian(target, (ulong)value);
        }

        public ushort Get16(ReadOnlySpan<byte> source) =>
            bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(source) : BinaryPrimitives.ReadUInt16LittleEndian(source);

        public uint Get32(ReadOnlySpan<byte> source) =>
            bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(source) : BinaryPrimitives.ReadUInt32LittleEndian(source);

        public ulong Get64(ReadOnlySpan<byte> source) =>
            bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(source) : BinaryPrimitives.ReadUInt64LittleEndian(source);

        public byte[] Shorts(int[] values)
        {
            var data = new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++) Put16(data.AsSpan(i * 2), values[i]);
            return data;
        }

        public byte[] Longs(long[] values)
        {
            var data = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++) Put32(data.AsSpan(i * 4), values[i]);
            return data;
        }

        public byte[] Longs8(long[] values)
        {
            var data = new byte[values.Length * 8];
            for (int i = 0; i < values.Length; i++) Put64(data.AsSpan(i * 8), values[i]);
            return data;
        }

        public byte[] Doubles(double[] values)
        {
            var data = new byte[values.Length * 8];
            for (int i = 0; i < values.Length; i++) Put64(data.AsSpan(i * 8), (long)BitConverter.DoubleToUInt64Bits(values[i]));
            return data;
        }
    }
}
