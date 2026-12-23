namespace EncDotNet.S100.Hdf5;

/// <summary>
/// The class of an HDF5 datatype (<c>H5T_class_t</c>). Fixed-length and
/// variable-length text are both <see cref="String"/>.
/// </summary>
public enum Hdf5TypeClass
{
    /// <summary>A fixed-point number (<c>H5T_INTEGER</c>).</summary>
    Integer,

    /// <summary>A floating-point number (<c>H5T_FLOAT</c>).</summary>
    Float,

    /// <summary>Text, of fixed or variable length (<c>H5T_STRING</c>).</summary>
    String,

    /// <summary>An enumeration over an integer type (<c>H5T_ENUM</c>).</summary>
    Enumeration,

    /// <summary>A record of named members (<c>H5T_COMPOUND</c>).</summary>
    Compound,

    /// <summary>A string of bits (<c>H5T_BITFIELD</c>).</summary>
    Bitfield,

    /// <summary>Any other class: array, reference, opaque, time or a variable-length sequence.</summary>
    Other,
}

/// <summary>
/// Describes the datatype of an HDF5 attribute, dataset or compound member as
/// the file declares it, without reading any data.
/// </summary>
/// <param name="Class">The datatype's class.</param>
/// <param name="Size">
/// The size of one element in bytes. For variable-length text it is the size
/// of the reference to the text, not of the text.
/// </param>
public sealed record Hdf5TypeInfo(Hdf5TypeClass Class, int Size)
{
    /// <summary>
    /// Whether an integer, or an enumeration's base integer, is signed.
    /// <see langword="null"/> for other classes.
    /// </summary>
    public bool? IsSigned { get; init; }

    /// <summary>A compound type's members, in file order; empty for other classes.</summary>
    public IReadOnlyList<Hdf5TypeMember> Members { get; init; } = [];
}

/// <summary>A named member of a compound HDF5 datatype.</summary>
/// <param name="Name">The member's name.</param>
/// <param name="Type">The member's datatype.</param>
public sealed record Hdf5TypeMember(string Name, Hdf5TypeInfo Type);
