using EncDotNet.Iso8211;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// The ISO 8211 encoding of an S-57 data set file: the field tags of each
/// data record, in file order. The S-58 checks on the encoding itself
/// (repeated and prohibited fields) run on it, since the parsed
/// <see cref="EncDotNet.S57.S57Document"/> keeps one value per field.
/// </summary>
public sealed class S58EncodedFile
{
    private S58EncodedFile(string name, bool isUpdate, IReadOnlyList<S58EncodedRecord> records)
    {
        Name = name;
        IsUpdate = isUpdate;
        Records = records;
    }

    /// <summary>The file name, used as the findings' dataset id.</summary>
    public string Name { get; }

    /// <summary><see langword="true"/> for an update file (extension other than <c>.000</c>).</summary>
    public bool IsUpdate { get; }

    /// <summary>The data records (the data descriptive record is left out), in file order.</summary>
    public IReadOnlyList<S58EncodedRecord> Records { get; }

    /// <summary>Reads the records of <paramref name="content"/>, an S-57 data set file.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="isUpdate">Whether the file is an update file.</param>
    /// <param name="content">The file's ISO 8211 encoding.</param>
    /// <exception cref="Exception">The content isn't ISO 8211.</exception>
    public static S58EncodedFile Read(string name, bool isUpdate, byte[] content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(content);
        var records = new List<S58EncodedRecord>();
        var number = 0;
        foreach (var record in Iso8211DocumentReader.EnumerateRecords(content))
        {
            if (record.IsDataDescriptiveRecord) continue;
            records.Add(new S58EncodedRecord(++number, [.. record.Fields.Select(f => f.Tag)]));
        }
        return new S58EncodedFile(name, isUpdate, records);
    }

    /// <summary>A file built from field tags, for tests and hosts that read the encoding themselves.</summary>
    public static S58EncodedFile FromRecords(string name, bool isUpdate, IEnumerable<IReadOnlyList<string>> records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(records);
        return new S58EncodedFile(name, isUpdate, [.. records.Select((tags, i) => new S58EncodedRecord(i + 1, tags))]);
    }
}

/// <summary>A data record of an <see cref="S58EncodedFile"/>.</summary>
/// <param name="Number">The record's position among the file's data records, from 1.</param>
/// <param name="Tags">The record's field tags in order, starting with the record identifier field <c>0001</c>.</param>
public sealed record S58EncodedRecord(int Number, IReadOnlyList<string> Tags)
{
    /// <summary>The record's first field after <c>0001</c>, which says what the record is (DSID, DSPM, VRID or FRID).</summary>
    public string? Kind => Tags.FirstOrDefault(t => t != "0001");
}
