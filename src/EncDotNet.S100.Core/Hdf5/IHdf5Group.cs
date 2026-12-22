namespace EncDotNet.S100.Hdf5;

/// <summary>
/// Abstraction over an HDF5 group, providing navigation and typed data access.
/// </summary>
public interface IHdf5Group
{
    /// <summary>Opens a child group by name.</summary>
    IHdf5Group OpenGroup(string name);

    /// <summary>Gets the names of all child groups.</summary>
    IReadOnlyList<string> GroupNames { get; }

    /// <summary>
    /// Gets the names of all child datasets. The default implementation
    /// throws <see cref="NotSupportedException"/>; a backend that can list
    /// a group's datasets overrides it.
    /// </summary>
    /// <exception cref="NotSupportedException">The backend can't list datasets.</exception>
    IReadOnlyList<string> DatasetNames =>
        throw new NotSupportedException($"{GetType().Name} can't list a group's datasets.");

    /// <summary>
    /// Gets a child dataset's dimensions from its dataspace, without reading
    /// its data: one length per axis, slowest-varying first (row-major, as
    /// HDF5 stores them), or an empty list for a scalar dataset.
    /// </summary>
    /// <remarks>
    /// Readers use the shape to tell layouts apart before (or instead of)
    /// reading the values, for example a regular grid whose <c>values</c>
    /// array is one row and one column smaller than
    /// <c>numPointsLatitudinal</c> × <c>numPointsLongitudinal</c> because the
    /// data are at cell centres (<c>dataOffsetCode</c> 5; S-100 Part 10c
    /// Table 10c-10, S-104 Ed 2.0.0 §10.2.2.7).
    /// </remarks>
    /// <param name="name">The dataset's name in this group.</param>
    /// <returns>
    /// The dimensions, or <c>null</c> when the group has no dataset with that
    /// name or the backend can't report a shape (the default implementation).
    /// </returns>
    IReadOnlyList<ulong>? TryGetDatasetShape(string name) => null;

    /// <summary>Returns <c>true</c> if an attribute with the given name exists on this group.</summary>
    bool AttributeExists(string name);

    /// <summary>Reads a scalar unmanaged attribute value.</summary>
    T ReadAttribute<T>(string name) where T : unmanaged;

    /// <summary>
    /// Reads a floating-point attribute as <see cref="double"/>, accepting
    /// either <c>H5T_IEEE_F32*</c> or <c>H5T_IEEE_F64*</c> on disk. The
    /// S-100 specs leave the on-disk width of many grid-georef attributes
    /// (origin, spacing) to producer choice, so readers should not hard-code
    /// the width.
    /// </summary>
    double ReadDoubleAttribute(string name);

    /// <summary>
    /// Reads a fixed-point attribute as <see cref="long"/>, accepting any
    /// of the 8/16/32/64-bit signed or unsigned integer types on disk. The
    /// S-100 specs leave the on-disk width of many count attributes
    /// (<c>numPointsLatitudinal</c>, <c>numberOfTimes</c>, …) to producer
    /// choice, so readers should not hard-code the width.
    /// </summary>
    long ReadInt64Attribute(string name);

    /// <summary>
    /// Reads a string attribute value. Trailing <c>NUL</c> characters from
    /// fixed-length <c>H5T_STR_NULLPAD</c> strings are stripped so that the
    /// returned value is suitable for direct parsing.
    /// </summary>
    string ReadStringAttribute(string name);

    /// <summary>
    /// Reads an entire dataset as a flat array of unmanaged values.
    /// For compound datasets the struct layout must match the HDF5 field offsets.
    /// </summary>
    T[] ReadDataset<T>(string name) where T : unmanaged;

    /// <summary>
    /// Reads a text dataset as one string. The dataset can be a scalar
    /// string, a one-dimensional array of strings (joined in order), or a
    /// one-dimensional array of characters: one-byte fixed-length strings
    /// (<c>H5T_C_S1</c>) or 8-bit integers, decoded as UTF-8. Trailing
    /// <c>NUL</c> characters are removed. The BAG format stores its XML
    /// metadata as such a character array.
    /// </summary>
    /// <param name="name">The dataset's name in this group.</param>
    /// <returns>The text.</returns>
    /// <exception cref="NotSupportedException">
    /// The dataset isn't text, or the backend can't read text datasets
    /// (the default implementation).
    /// </exception>
    string ReadStringDataset(string name) =>
        throw new NotSupportedException($"{GetType().Name} can't read text datasets.");

    /// <summary>
    /// Reads a compound dataset as raw bytes plus member metadata. Callers
    /// project rows into product-specific value types so that small
    /// spec-conforming variations between producers (member renames,
    /// numeric width changes) can be tolerated without changing public
    /// value-struct layouts.
    /// </summary>
    RawCompoundDataset ReadRawCompoundDataset(string name);

    /// <summary>
    /// Reads one numeric member of every record of an optional compound
    /// dataset, as <see cref="double"/>. Unlike
    /// <see cref="ReadRawCompoundDataset"/>, the compound may hold
    /// variable-length members (such as a name string) besides the one read.
    /// </summary>
    /// <param name="datasetName">The dataset's name in this group.</param>
    /// <param name="memberName">The member to read (case-insensitive).</param>
    /// <returns>
    /// The member's values, one per record, or <c>null</c> when the dataset
    /// or the member is absent or isn't numeric. The default implementation
    /// returns <c>null</c>.
    /// </returns>
    IReadOnlyList<double>? TryReadCompoundMember(string datasetName, string memberName) => null;

    /// <summary>
    /// Gets the names of this group's own attributes. The default
    /// implementation throws <see cref="NotSupportedException"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">The backend can't list attributes.</exception>
    IReadOnlyList<string> AttributeNames =>
        throw new NotSupportedException($"{GetType().Name} can't list a group's attributes.");

    /// <summary>Gets the datatype an attribute of this group declares, without reading its value.</summary>
    /// <param name="name">The attribute's name.</param>
    /// <returns>
    /// The datatype, or <c>null</c> when the group has no such attribute or
    /// the backend can't report datatypes (the default implementation).
    /// </returns>
    Hdf5TypeInfo? TryGetAttributeType(string name) => null;

    /// <summary>Gets the element datatype a child dataset declares, without reading its data.</summary>
    /// <param name="name">The dataset's name in this group.</param>
    /// <returns>
    /// The datatype, or <c>null</c> when the group has no such dataset or the
    /// backend can't report datatypes (the default implementation).
    /// </returns>
    Hdf5TypeInfo? TryGetDatasetType(string name) => null;

    /// <summary>
    /// Reads a dataset of strings (such as <c>featureCode</c> and
    /// <c>axisNames</c>, S-100 Part 10c Tables 10c-8 and 10c-9), in file
    /// order. Trailing <c>NUL</c> characters are removed.
    /// </summary>
    /// <param name="name">The dataset's name in this group.</param>
    /// <returns>
    /// The strings, or <c>null</c> when the group has no such dataset, it
    /// isn't text, or the backend can't read it (the default implementation).
    /// </returns>
    IReadOnlyList<string>? TryReadStringArray(string name) => null;

    /// <summary>
    /// Reads a small compound dataset (such as a <c>Group_F</c> feature
    /// description or a <c>featureAttributeTable</c>, S-100 Part 10c
    /// Tables 10c-8 and 10c-9) as one dictionary per record, keyed by member
    /// name. Text members are <see cref="string"/> without trailing
    /// <c>NUL</c> characters; numbers keep their stored type. Use
    /// <see cref="ReadRawCompoundDataset"/> for large value arrays.
    /// </summary>
    /// <param name="name">The dataset's name in this group.</param>
    /// <returns>
    /// The records, or <c>null</c> when the group has no such dataset, it
    /// isn't compound, or the backend can't read it (the default implementation).
    /// </returns>
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? TryReadCompoundRecords(string name) => null;
}
