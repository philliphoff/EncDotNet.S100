using System.Buffers.Binary;
using System.IO.Compression;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// The TIFF compressions and predictors <see cref="GeoTiffReader"/> undoes:
/// LZW (5), Deflate (8 and the older 32946), PackBits (32773), and the
/// horizontal (2) and floating-point (3) predictors.
/// </summary>
internal static class TiffCodecs
{
    /// <summary>TIFF 6.0 §8: no compression.</summary>
    public const int None = 1;

    /// <summary>TIFF 6.0 §13: LZW.</summary>
    public const int Lzw = 5;

    /// <summary>TIFF Technical Note 2 (Adobe): Deflate.</summary>
    public const int Deflate = 8;

    /// <summary>The Deflate code libtiff wrote before Adobe registered 8.</summary>
    public const int DeflateOld = 32946;

    /// <summary>TIFF 6.0 §9: PackBits.</summary>
    public const int PackBits = 32773;

    /// <summary>The name of a compression code, for messages.</summary>
    public static string Name(long compression) => compression switch
    {
        None => "none",
        2 => "CCITT modified Huffman",
        3 => "CCITT Group 3",
        4 => "CCITT Group 4",
        Lzw => "LZW",
        6 or 7 => "JPEG",
        Deflate or DeflateOld => "Deflate",
        PackBits => "PackBits",
        34887 => "LERC",
        34925 => "LZMA",
        50000 => "Zstandard",
        50001 => "WebP",
        50002 => "JPEG XL",
        _ => $"code {compression}",
    };

    /// <summary>
    /// Decompresses one strip or tile into <paramref name="output"/>, which
    /// is exactly the size the block's pixels need.
    /// </summary>
    /// <exception cref="GridFileFormatException">The data is corrupt or too short.</exception>
    public static void Decompress(long compression, ReadOnlySpan<byte> input, Span<byte> output, string block)
    {
        int written = compression switch
        {
            None => CopyRaw(input, output),
            Lzw => DecodeLzw(input, output, block),
            Deflate or DeflateOld => Inflate(input, output, block),
            PackBits => DecodePackBits(input, output),
            _ => throw new NotSupportedException($"TIFF compression {Name(compression)} isn't supported."),
        };

        if (written < output.Length)
        {
            throw TiffImage.Malformed($"{block} decodes to {written} bytes; its pixels need {output.Length}.");
        }
    }

    /// <summary>
    /// Undoes horizontal differencing (predictor 2) on one row in place:
    /// each sample, as an unsigned integer in the file's byte order, is the
    /// difference from the same sample of the pixel before (TIFF 6.0 §14).
    /// libtiff applies it to the bits of any 8-, 16-, 32- or 64-bit sample,
    /// floating point too.
    /// </summary>
    /// <param name="row">One row of one block.</param>
    /// <param name="bytesPerSample">1, 2, 4 or 8.</param>
    /// <param name="stride">
    /// The samples per pixel in the row: <c>SamplesPerPixel</c> for chunky
    /// data (PlanarConfiguration 1), 1 for one plane of planar data (2).
    /// </param>
    /// <param name="bigEndian">Whether the file is big-endian.</param>
    public static void UndoHorizontalPredictor(Span<byte> row, int bytesPerSample, int stride, bool bigEndian)
    {
        int samples = row.Length / bytesPerSample;
        switch (bytesPerSample)
        {
            case 1:
                for (int i = stride; i < samples; i++)
                {
                    row[i] += row[i - stride];
                }

                break;
            case 2:
                for (int i = stride; i < samples; i++)
                {
                    ushort value = (ushort)(TiffImage.U16(row[(i * 2)..], bigEndian) + TiffImage.U16(row[((i - stride) * 2)..], bigEndian));
                    if (bigEndian)
                    {
                        BinaryPrimitives.WriteUInt16BigEndian(row[(i * 2)..], value);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], value);
                    }
                }

                break;
            case 4:
                for (int i = stride; i < samples; i++)
                {
                    uint value = TiffImage.U32(row[(i * 4)..], bigEndian) + TiffImage.U32(row[((i - stride) * 4)..], bigEndian);
                    if (bigEndian)
                    {
                        BinaryPrimitives.WriteUInt32BigEndian(row[(i * 4)..], value);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], value);
                    }
                }

                break;
            case 8:
                for (int i = stride; i < samples; i++)
                {
                    ulong value = TiffImage.U64(row[(i * 8)..], bigEndian) + TiffImage.U64(row[((i - stride) * 8)..], bigEndian);
                    if (bigEndian)
                    {
                        BinaryPrimitives.WriteUInt64BigEndian(row[(i * 8)..], value);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt64LittleEndian(row[(i * 8)..], value);
                    }
                }

                break;
            default:
                throw new NotSupportedException($"The horizontal predictor needs 8-, 16-, 32- or 64-bit samples, not {bytesPerSample * 8}-bit.");
        }
    }

    /// <summary>
    /// Undoes the floating-point predictor (predictor 3, Adobe Photoshop TIFF
    /// Technical Note 3) on one row in place. The row's samples, in pixel
    /// order (every sample of a chunky pixel in turn), are split into byte
    /// planes: each sample's most significant byte first, then the next
    /// bytes, and so on. Each byte is the difference from the byte
    /// <paramref name="stride"/> places before it, so in chunky data a byte
    /// is differenced against the same sample of the previous pixel, as
    /// libtiff's <c>fpAcc</c> does. Afterwards every sample is big-endian,
    /// whatever the file's byte order.
    /// </summary>
    /// <param name="row">One row of one block.</param>
    /// <param name="bytesPerSample">2, 4 or 8.</param>
    /// <param name="stride">
    /// The samples per pixel in the row: <c>SamplesPerPixel</c> for chunky
    /// data (PlanarConfiguration 1), 1 for one plane of planar data (2).
    /// </param>
    /// <param name="scratch">A buffer at least as long as <paramref name="row"/>.</param>
    public static void UndoFloatingPointPredictor(Span<byte> row, int bytesPerSample, int stride, Span<byte> scratch)
    {
        for (int i = stride; i < row.Length; i++)
        {
            row[i] += row[i - stride];
        }

        int samples = row.Length / bytesPerSample;
        var planes = scratch[..row.Length];
        row.CopyTo(planes);
        for (int i = 0; i < samples; i++)
        {
            for (int b = 0; b < bytesPerSample; b++)
            {
                row[(i * bytesPerSample) + b] = planes[(b * samples) + i];
            }
        }
    }

    private static int CopyRaw(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int length = Math.Min(input.Length, output.Length);
        input[..length].CopyTo(output);
        return length;
    }

    private static int Inflate(ReadOnlySpan<byte> input, Span<byte> output, string block)
    {
        try
        {
            using var compressed = new MemoryStream(input.ToArray(), writable: false);
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            return zlib.ReadAtLeast(output, output.Length, throwOnEndOfStream: false);
        }
        catch (InvalidDataException ex)
        {
            throw TiffImage.Malformed($"{block}'s Deflate data is corrupt: {ex.Message}");
        }
    }

    // TIFF 6.0 §9.
    private static int DecodePackBits(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int read = 0;
        int written = 0;
        while (read < input.Length && written < output.Length)
        {
            int n = (sbyte)input[read++];
            if (n >= 0)
            {
                int count = Math.Min(Math.Min(n + 1, input.Length - read), output.Length - written);
                input.Slice(read, count).CopyTo(output[written..]);
                read += n + 1;
                written += count;
            }
            else if (n != -128 && read < input.Length)
            {
                int count = Math.Min(1 - n, output.Length - written);
                output.Slice(written, count).Fill(input[read++]);
                written += count;
            }
        }

        return written;
    }

    /// <summary>
    /// TIFF 6.0 §13 LZW: codes are packed most significant bit first and
    /// start at 9 bits; 256 clears the table and 257 ends the data. The code
    /// width grows one code early (at 511, 1023 and 2047), as every TIFF
    /// writer since TIFF 5.0 does.
    /// </summary>
    private static int DecodeLzw(ReadOnlySpan<byte> input, Span<byte> output, string block)
    {
        const int clear = 256;
        const int end = 257;
        const int tableSize = 4096;

        if (input.Length >= 2 && input[0] == 0 && (input[1] & 1) != 0)
        {
            throw new NotSupportedException($"{block} uses the pre-TIFF 5.0 LZW variant, which isn't supported.");
        }

        var prefix = new short[tableSize];
        var suffix = new byte[tableSize];
        var first = new byte[tableSize];
        var length = new short[tableSize];
        for (int code = 0; code < 256; code++)
        {
            prefix[code] = -1;
            suffix[code] = (byte)code;
            first[code] = (byte)code;
            length[code] = 1;
        }

        int next = 258;
        int width = 9;
        int previous = -1;
        long bitPosition = 0;
        long totalBits = (long)input.Length * 8;
        int written = 0;

        while (written < output.Length && bitPosition + width <= totalBits)
        {
            int code = ReadCode(input, bitPosition, width);
            bitPosition += width;
            if (code == end)
            {
                break;
            }

            if (code == clear)
            {
                next = 258;
                width = 9;
                previous = -1;
                continue;
            }

            int emitted;
            if (code < next && (code < 256 || code >= 258))
            {
                emitted = code;
                if (previous >= 0 && next < tableSize)
                {
                    Add(previous, first[code]);
                }
            }
            else if (code == next && previous >= 0 && next < tableSize)
            {
                Add(previous, first[previous]);
                emitted = code;
            }
            else
            {
                throw TiffImage.Malformed($"{block}'s LZW data has an invalid code {code}.");
            }

            written += Write(emitted, output[written..]);
            previous = code;
            if (next >= (1 << width) - 1 && width < 12)
            {
                width++;
            }
        }

        return written;

        void Add(int previousCode, byte last)
        {
            prefix[next] = (short)previousCode;
            suffix[next] = last;
            first[next] = first[previousCode];
            length[next] = (short)(length[previousCode] + 1);
            next++;
        }

        int Write(int code, Span<byte> destination)
        {
            int count = length[code];
            int kept = Math.Min(count, destination.Length);
            for (int position = count - 1; position >= 0; position--)
            {
                if (position < kept)
                {
                    destination[position] = suffix[code];
                }

                code = prefix[code];
            }

            return kept;
        }
    }

    private static int ReadCode(ReadOnlySpan<byte> input, long bitPosition, int width)
    {
        int byteIndex = (int)(bitPosition >> 3);
        int bitOffset = (int)(bitPosition & 7);
        int bits = 0;
        for (int i = 0; i < 3 && byteIndex + i < input.Length; i++)
        {
            bits |= input[byteIndex + i] << (16 - (8 * i));
        }

        return (bits >> (24 - bitOffset - width)) & ((1 << width) - 1);
    }
}
