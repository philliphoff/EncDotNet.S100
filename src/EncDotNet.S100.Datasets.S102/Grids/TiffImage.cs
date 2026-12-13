using System.Buffers.Binary;
using System.Text;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// The first image file directory (IFD) of a classic TIFF or a BigTIFF, and
/// the seekable stream its values and pixel data are read from.
/// </summary>
/// <remarks>
/// <para>
/// Classic TIFF (TIFF 6.0 §2): an 8-byte header (<c>II</c> or <c>MM</c>,
/// 42, a 4-byte IFD offset), IFDs with a 2-byte entry count and 12-byte
/// entries. BigTIFF: the header has 43, an offset size of 8 and an 8-byte
/// IFD offset; IFDs have an 8-byte count and 20-byte entries. A value that
/// fits in an entry's last 4 (8) bytes is stored there, else the entry holds
/// its offset.
/// </para>
/// <para>
/// Only the first IFD is read: it is the full-resolution image, and the
/// later ones are overviews or masks. Entries of an unknown field type are
/// skipped, as TIFF 6.0 requires.
/// </para>
/// </remarks>
internal sealed class TiffImage
{
    /// <summary>The format name used in exception messages.</summary>
    internal const string Format = "GeoTIFF";

    private const int MaxEntries = 4096;

    private readonly Stream _stream;
    private readonly Dictionary<ushort, Field> _fields;

    private TiffImage(Stream stream, bool bigEndian, bool bigTiff, Dictionary<ushort, Field> fields)
    {
        _stream = stream;
        BigEndian = bigEndian;
        BigTiff = bigTiff;
        _fields = fields;
    }

    /// <summary>Whether the file is big-endian (<c>MM</c>).</summary>
    public bool BigEndian { get; }

    /// <summary>Whether the file is a BigTIFF (version 43).</summary>
    public bool BigTiff { get; }

    /// <summary>Reads the header and the first IFD.</summary>
    /// <exception cref="GridFileFormatException">The header or the IFD is malformed.</exception>
    public static TiffImage Open(Stream stream)
    {
        if (!stream.CanSeek || !stream.CanRead)
        {
            throw new ArgumentException("The stream must be readable and seekable.", nameof(stream));
        }

        Span<byte> header = stackalloc byte[16];
        stream.Position = 0;
        if (stream.ReadAtLeast(header[..8], 8, throwOnEndOfStream: false) < 8)
        {
            throw Malformed("The file is shorter than a TIFF header.");
        }

        bool bigEndian = header[0] == 'M' && header[1] == 'M';
        if (!bigEndian && !(header[0] == 'I' && header[1] == 'I'))
        {
            throw Malformed("The file doesn't start with a TIFF byte-order mark (II or MM).");
        }

        ushort version = U16(header[2..], bigEndian);
        bool bigTiff;
        long ifdOffset;
        if (version == 42)
        {
            bigTiff = false;
            ifdOffset = U32(header[4..], bigEndian);
        }
        else if (version == 43)
        {
            bigTiff = true;
            if (stream.ReadAtLeast(header[8..16], 8, throwOnEndOfStream: false) < 8)
            {
                throw Malformed("The file is shorter than a BigTIFF header.");
            }

            if (U16(header[4..], bigEndian) != 8 || U16(header[6..], bigEndian) != 0)
            {
                throw Malformed("The BigTIFF header doesn't give an offset size of 8.");
            }

            ifdOffset = (long)U64(header[8..], bigEndian);
        }
        else
        {
            throw Malformed($"The TIFF version is {version}; expected 42 (TIFF) or 43 (BigTIFF).");
        }

        if (ifdOffset < 8 || ifdOffset >= stream.Length)
        {
            throw Malformed($"The first image directory's offset ({ifdOffset}) is outside the file.");
        }

        return new TiffImage(stream, bigEndian, bigTiff, ReadDirectory(stream, ifdOffset, bigEndian, bigTiff));
    }

    /// <summary>Whether the IFD has <paramref name="tag"/>.</summary>
    public bool Has(ushort tag) => _fields.ContainsKey(tag);

    /// <summary>
    /// The values of an integer field (BYTE, SHORT, LONG, LONG8 or their
    /// signed forms), or <c>null</c> when the IFD doesn't have it.
    /// </summary>
    public long[]? Integers(ushort tag)
    {
        if (!_fields.TryGetValue(tag, out var field))
        {
            return null;
        }

        var bytes = Bytes(field);
        var values = new long[field.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = field.Type switch
            {
                1 or 7 => bytes[i],
                6 => (sbyte)bytes[i],
                3 => U16(bytes[(i * 2)..], BigEndian),
                8 => (short)U16(bytes[(i * 2)..], BigEndian),
                4 or 13 => U32(bytes[(i * 4)..], BigEndian),
                9 => (int)U32(bytes[(i * 4)..], BigEndian),
                16 or 17 or 18 => (long)U64(bytes[(i * 8)..], BigEndian),
                _ => throw Malformed($"Tag {tag} has field type {field.Type}; expected an integer type."),
            };
        }

        return values;
    }

    /// <summary>The single value of an integer field, or <paramref name="fallback"/> when the IFD doesn't have it.</summary>
    public long Integer(ushort tag, long fallback)
    {
        var values = Integers(tag);
        return values is null ? fallback
            : values.Length >= 1 ? values[0]
            : throw Malformed($"Tag {tag} has no value.");
    }

    /// <summary>The values of a DOUBLE or FLOAT field, or <c>null</c> when the IFD doesn't have it.</summary>
    public double[]? Doubles(ushort tag)
    {
        if (!_fields.TryGetValue(tag, out var field))
        {
            return null;
        }

        var bytes = Bytes(field);
        var values = new double[field.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = field.Type switch
            {
                12 => BigEndian ? BinaryPrimitives.ReadDoubleBigEndian(bytes[(i * 8)..]) : BinaryPrimitives.ReadDoubleLittleEndian(bytes[(i * 8)..]),
                11 => BigEndian ? BinaryPrimitives.ReadSingleBigEndian(bytes[(i * 4)..]) : BinaryPrimitives.ReadSingleLittleEndian(bytes[(i * 4)..]),
                _ => throw Malformed($"Tag {tag} has field type {field.Type}; expected DOUBLE."),
            };
        }

        return values;
    }

    /// <summary>The text of an ASCII field without its trailing NULs, or <c>null</c> when the IFD doesn't have it.</summary>
    public string? Ascii(ushort tag)
    {
        if (!_fields.TryGetValue(tag, out var field))
        {
            return null;
        }

        if (field.Type is not (2 or 1 or 7))
        {
            throw Malformed($"Tag {tag} has field type {field.Type}; expected ASCII.");
        }

        return Encoding.Latin1.GetString(Bytes(field)).TrimEnd('\0');
    }

    /// <summary>Reads <paramref name="buffer"/>.Length bytes at <paramref name="offset"/>.</summary>
    /// <exception cref="GridFileFormatException">The range runs past the end of the file.</exception>
    public void ReadAt(long offset, Span<byte> buffer, string what)
    {
        if (offset < 0 || offset > _stream.Length - buffer.Length)
        {
            throw Malformed($"{what} at offset {offset} ({buffer.Length} bytes) runs past the end of the file.");
        }

        _stream.Position = offset;
        _stream.ReadExactly(buffer);
    }

    /// <summary>The length of the file.</summary>
    public long Length => _stream.Length;

    internal static GridFileFormatException Malformed(string message) => new(Format, null, message);

    internal static ushort U16(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : BinaryPrimitives.ReadUInt16LittleEndian(bytes);

    internal static uint U32(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    internal static ulong U64(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(bytes) : BinaryPrimitives.ReadUInt64LittleEndian(bytes);

    private static Dictionary<ushort, Field> ReadDirectory(Stream stream, long offset, bool bigEndian, bool bigTiff)
    {
        int countSize = bigTiff ? 8 : 2;
        int entrySize = bigTiff ? 20 : 12;
        Span<byte> countBytes = stackalloc byte[8];
        stream.Position = offset;
        if (stream.ReadAtLeast(countBytes[..countSize], countSize, throwOnEndOfStream: false) < countSize)
        {
            throw Malformed("The image directory runs past the end of the file.");
        }

        ulong count = bigTiff ? U64(countBytes, bigEndian) : U16(countBytes, bigEndian);
        if (count == 0 || count > MaxEntries)
        {
            throw Malformed($"The image directory has {count} entries.");
        }

        var entries = new byte[(int)count * entrySize];
        if (stream.ReadAtLeast(entries, entries.Length, throwOnEndOfStream: false) < entries.Length)
        {
            throw Malformed("The image directory runs past the end of the file.");
        }

        var fields = new Dictionary<ushort, Field>();
        for (int i = 0; i < (int)count; i++)
        {
            var entry = entries.AsSpan(i * entrySize, entrySize);
            ushort tag = U16(entry, bigEndian);
            ushort type = U16(entry[2..], bigEndian);
            int typeSize = TypeSize(type);
            if (typeSize == 0)
            {
                continue;
            }

            ulong valueCount = bigTiff ? U64(entry[4..], bigEndian) : U32(entry[4..], bigEndian);
            var valueField = bigTiff ? entry[12..20] : entry[8..12];
            ulong size = valueCount * (ulong)typeSize;
            if (valueCount > int.MaxValue / 8 || size > (ulong)stream.Length)
            {
                throw Malformed($"Tag {tag} has {valueCount} values, more than the file holds.");
            }

            byte[]? inline = null;
            long valueOffset = 0;
            if (size <= (ulong)valueField.Length)
            {
                inline = valueField[..(int)size].ToArray();
            }
            else
            {
                valueOffset = bigTiff ? (long)U64(valueField, bigEndian) : U32(valueField, bigEndian);
                if (valueOffset < 0 || (ulong)valueOffset > (ulong)stream.Length - size)
                {
                    throw Malformed($"Tag {tag}'s values at offset {valueOffset} run past the end of the file.");
                }
            }

            fields.TryAdd(tag, new Field(type, (int)valueCount, valueOffset, inline));
        }

        return fields;
    }

    private byte[] Bytes(Field field)
    {
        if (field.Inline is { } inline)
        {
            return inline;
        }

        var bytes = new byte[field.Count * TypeSize(field.Type)];
        _stream.Position = field.Offset;
        _stream.ReadExactly(bytes);
        return bytes;
    }

    // TIFF 6.0 §2 field types, plus BigTIFF's LONG8 (16), SLONG8 (17) and IFD8 (18).
    private static int TypeSize(ushort type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 or 13 => 4,
        5 or 10 or 12 or 16 or 17 or 18 => 8,
        _ => 0,
    };

    private readonly record struct Field(ushort Type, int Count, long Offset, byte[]? Inline);
}
