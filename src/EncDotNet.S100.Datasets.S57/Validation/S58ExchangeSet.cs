using System.Globalization;
using System.Text;
using EncDotNet.Iso8211;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using EncDotNet.S57.ExchangeSets;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// An S-57 exchange set as the S-58 §3.3 checks see it: its catalogue
/// (<c>CATALOG.031</c>), the files the catalogue lists and where they were
/// found, and the base cells with their update files.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Open(string)"/> reads an exchange set from disk. Hosts that
/// already hold the parsed cells can build one in memory from
/// <see cref="S58ExchangeSetFile"/>s instead.
/// </para>
/// <para>
/// When the folder has no catalogue, the dataset files in it are still
/// listed, so the update checks (such as S-58 check 1006) run and check 1012
/// reports the missing catalogue.
/// </para>
/// </remarks>
public sealed class S58ExchangeSet
{
    /// <summary>The exchange-set catalogue's file name (S-57 Appendix B.1 §5.4.1).</summary>
    public const string CatalogueFileName = "CATALOG.031";

    /// <summary>The folder that holds the catalogue and the exchange set's files (S-57 Appendix B.1 §5.4.3).</summary>
    public const string RootDirectoryName = "ENC_ROOT";

    // CATD subfields (S-57 Part 3 §7.4.1.1): FILE, LFIL and VOLM, the four
    // bounding coordinates, CRCS and COMT are variable length, so a well-formed
    // CATD field has nine unit terminators. RCNM, RCID and IMPL are fixed.
    private const int CatdDelimitedSubfields = 9;

    private static readonly string[] CatdSubfields =
        ["RCNM", "RCID", "FILE", "LFIL", "VOLM", "IMPL", "SLAT", "WLON", "NLAT", "ELON", "CRCS", "COMT"];

    /// <summary>
    /// The files of the exchange set: every file the catalogue lists other than
    /// the catalogue itself, or, with no catalogue, every file in the folder.
    /// </summary>
    public required IReadOnlyList<S58ExchangeSetFile> Files { get; init; }

    /// <summary>The parsed catalogue, or <see langword="null"/> when there is none or it can't be read.</summary>
    public S57Catalog? Catalogue { get; init; }

    /// <summary>
    /// <see langword="true"/> when the exchange set has a catalogue file, even
    /// one that can't be read.
    /// </summary>
    public bool HasCatalogueFile { get; init; }

    /// <summary>
    /// Problems with the catalogue's encoding: it can't be read, or a
    /// <c>CATD</c> field doesn't have the structure S-57 Part 3 §7.4 gives it.
    /// Empty when it is well formed.
    /// </summary>
    public IReadOnlyList<ValidationMessage> CatalogueFormatProblems { get; init; } = [];

    /// <summary>
    /// The field tags the catalogue's data descriptive record defines, such as
    /// <c>0001</c> and <c>CATD</c>. Empty when there is no catalogue.
    /// </summary>
    public IReadOnlyList<string> CatalogueFieldTags { get; init; } = [];

    /// <summary>
    /// The name of the folder that holds the catalogue (or, with none, the
    /// files), such as <c>ENC_ROOT</c>; <see langword="null"/> for an exchange
    /// set built in memory.
    /// </summary>
    public string? DirectoryName { get; init; }

    /// <summary>
    /// The catalogue's files that weren't where it says they are but were found
    /// elsewhere on the volume, as paths relative to the volume root.
    /// </summary>
    public IReadOnlyList<string> MisplacedFiles { get; init; } = [];

    /// <summary>
    /// The dataset files (extension <c>.000</c>, <c>.001</c>, …) grouped by
    /// cell name, each with its base cell (if present) and its updates in
    /// update-number order.
    /// </summary>
    public IReadOnlyList<S58ExchangeSetCell> Cells
        => _cells ??= Files
            .Where(f => f.UpdateNumber is not null)
            .GroupBy(f => f.CellName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new S58ExchangeSetCell(
                g.Key,
                g.FirstOrDefault(f => f.UpdateNumber == 0),
                [.. g.Where(f => f.UpdateNumber > 0).OrderBy(f => f.UpdateNumber)]))
            .ToArray();

    private IReadOnlyList<S58ExchangeSetCell>? _cells;

    /// <summary>
    /// The file whose name (without its folder) is <paramref name="leafName"/>,
    /// matched without regard to case, or <see langword="null"/>. When more
    /// than one file has that name, the one in the folder of
    /// <paramref name="near"/> is preferred: a cell's text and picture files
    /// usually sit next to it.
    /// </summary>
    public S58ExchangeSetFile? FindFile(string leafName, S58ExchangeSetFile? near = null)
    {
        ArgumentNullException.ThrowIfNull(leafName);
        var matches = Files.Where(f => string.Equals(f.LeafName, leafName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count > 1 && near is not null)
        {
            var folder = near.Folder;
            if (matches.FirstOrDefault(f => string.Equals(f.Folder, folder, StringComparison.OrdinalIgnoreCase)) is { } sibling)
                return sibling;
        }
        return matches.FirstOrDefault();
    }

    /// <summary>
    /// Reads the exchange set at <paramref name="path"/>: the folder that holds
    /// <c>CATALOG.031</c>, the catalogue file itself, or a volume folder with an
    /// <c>ENC_ROOT</c> folder in it.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    /// <exception cref="DirectoryNotFoundException">There is no such folder or file.</exception>
    public static S58ExchangeSet Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var directory = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : Path.GetFullPath(path);
        if (directory is null || !Directory.Exists(directory))
            throw new DirectoryNotFoundException($"No exchange set at: {path}");

        if (FindCatalogue(directory) is null
            && Directory.EnumerateDirectories(directory).FirstOrDefault(d => string.Equals(Path.GetFileName(d), RootDirectoryName, StringComparison.OrdinalIgnoreCase)) is { } root
            && FindCatalogue(root) is not null)
        {
            directory = root;
        }

        var directoryName = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var cataloguePath = FindCatalogue(directory);
        if (cataloguePath is null)
        {
            return new S58ExchangeSet
            {
                DirectoryName = directoryName,
                Files = [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal)
                    .Select(f => S58ExchangeSetFile.FromDisk(Path.GetRelativePath(directory, f), entry: null, f))],
            };
        }

        var bytes = File.ReadAllBytes(cataloguePath);
        var problems = new List<ValidationMessage>();
        var tags = new List<string>();
        CheckCatalogueEncoding(bytes, problems, tags);

        S57Catalog? catalogue = null;
        try
        {
            catalogue = S57CatalogReader.Read(bytes, logger: null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problems.Add($"The catalogue can't be read: {ex.Message}");
        }

        var files = new List<S58ExchangeSetFile>();
        var misplaced = new List<string>();
        var volume = Path.GetDirectoryName(directory);
        foreach (var entry in catalogue?.Entries ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry.FileName)) continue;
            var name = entry.FileName.Trim();
            if (string.Equals(LeafOf(name), CatalogueFileName, StringComparison.OrdinalIgnoreCase)) continue;

            var expected = Resolve(directory, name);
            if (expected is null && volume is not null && FindElsewhere(volume, LeafOf(name), directory) is { } found)
                misplaced.Add(Path.GetRelativePath(volume, found));
            files.Add(S58ExchangeSetFile.FromDisk(name, entry, expected));
        }

        return new S58ExchangeSet
        {
            DirectoryName = directoryName,
            HasCatalogueFile = true,
            Catalogue = catalogue,
            CatalogueFormatProblems = problems,
            CatalogueFieldTags = tags,
            Files = files,
            MisplacedFiles = misplaced,
        };
    }

    /// <summary>
    /// Checks the catalogue's ISO 8211 encoding against S-57 Part 3 §7.4 and
    /// collects the field tags its data descriptive record defines.
    /// </summary>
    internal static void CheckCatalogueEncoding(byte[] bytes, List<ValidationMessage> problems, List<string> tags)
    {
        Iso8211Document document;
        try
        {
            document = Iso8211DocumentReader.Read(bytes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problems.Add($"The catalogue isn't a valid ISO 8211 file: {ex.Message}");
            return;
        }

        if (document.DataDescriptiveRecord is not { } ddrRecord)
        {
            problems.Add($"The catalogue has no data descriptive record.");
            return;
        }

        var ddr = Iso8211DataDescriptiveRecordReader.Read(ddrRecord);
        tags.AddRange(ddr.FieldDefinitions.Select(d => d.Tag));
        var catd = ddr.GetFieldDefinition("CATD");
        if (catd is null)
            problems.Add($"The catalogue's data descriptive record doesn't define the CATD field.");
        else if (!catd.SubfieldDefinitions.Select(s => s.Name).SequenceEqual(CatdSubfields, StringComparer.Ordinal))
            problems.Add($"The CATD field has subfields {string.Join("!", catd.SubfieldDefinitions.Select(s => s.Name))}; S-57 gives {string.Join("!", CatdSubfields)}.");

        if (!document.DataRecords.Any())
            problems.Add($"The catalogue has no records.");

        var number = 0;
        foreach (var record in document.DataRecords)
        {
            number++;
            var fields = record.GetFieldsByTag("CATD").ToArray();
            if (fields.Length == 0)
            {
                problems.Add($"Catalogue record {number} has no CATD field.");
                continue;
            }
            foreach (var field in fields)
            {
                var data = field.Data.Span;
                var length = data.Length > 0 && data[^1] == 0x1E ? data.Length - 1 : data.Length;
                var terminators = data[..length].Count((byte)0x1F);
                if (terminators != CatdDelimitedSubfields)
                    problems.Add($"Catalogue record {number}'s CATD field has {terminators + 1} variable-length subfields; S-57 gives it {CatdDelimitedSubfields}.");
                if (length < 2 || Encoding.ASCII.GetString(data[..2]) != "CD")
                    problems.Add($"Catalogue record {number}'s CATD RCNM isn't CD.");
            }
        }
    }

    private static string? FindCatalogue(string directory)
        => Directory.EnumerateFiles(directory)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), CatalogueFileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The file a catalogue path names under <paramref name="directory"/>, matched without regard to case.</summary>
    private static string? Resolve(string directory, string name)
    {
        var current = directory;
        var parts = name.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            var candidates = last ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);
            var match = candidates.FirstOrDefault(c => string.Equals(Path.GetFileName(c), parts[i], StringComparison.OrdinalIgnoreCase));
            if (match is null) return null;
            current = match;
        }
        return parts.Length == 0 ? null : current;
    }

    private static string? FindElsewhere(string volume, string leafName, string excluded)
        => Directory.EnumerateFiles(volume, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), leafName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Path.GetDirectoryName(f), excluded, StringComparison.Ordinal));

    internal static string LeafOf(string name)
    {
        var normalized = name.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? normalized : normalized[(slash + 1)..];
    }
}

/// <summary>A base cell of an <see cref="S58ExchangeSet"/> and its update files.</summary>
/// <param name="CellName">The cell name: the file name without its extension.</param>
/// <param name="Base">The base cell file (<c>.000</c>), or <see langword="null"/> when the exchange set has only updates.</param>
/// <param name="Updates">The update files (<c>.001</c>, <c>.002</c>, …) in update-number order.</param>
public sealed record S58ExchangeSetCell(string CellName, S58ExchangeSetFile? Base, IReadOnlyList<S58ExchangeSetFile> Updates);

/// <summary>A file of an <see cref="S58ExchangeSet"/>: a dataset, text or picture file.</summary>
public sealed class S58ExchangeSetFile
{
    private readonly Func<byte[]?> _read;
    private S57Document? _document;
    private string? _readError;
    private bool _parsed;

    /// <summary>A file whose content <paramref name="read"/> returns, or <see langword="null"/> when the file is missing.</summary>
    /// <param name="name">The file's path in the exchange set, as the catalogue gives it (CATD <c>FILE</c>).</param>
    /// <param name="entry">The file's catalogue entry, or <see langword="null"/> when it isn't catalogued.</param>
    /// <param name="read">Reads the file's content; returns <see langword="null"/> when the file is missing.</param>
    public S58ExchangeSetFile(string name, S57CatalogEntry? entry, Func<byte[]?> read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(read);
        Name = name.Trim();
        Entry = entry;
        _read = read;
    }

    /// <summary>
    /// A dataset file already parsed as <paramref name="document"/>, with
    /// <paramref name="content"/> as its bytes when they are known (for the CRC check).
    /// </summary>
    public S58ExchangeSetFile(string name, S57CatalogEntry? entry, S57Document document, byte[]? content = null)
        : this(name, entry, () => content)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _parsed = true;
        Exists = true;
    }

    /// <summary>The file's path in the exchange set, as the catalogue gives it.</summary>
    public string Name { get; }

    /// <summary>The file name without its folder.</summary>
    public string LeafName => S58ExchangeSet.LeafOf(Name);

    /// <summary>The folder part of <see cref="Name"/>, with <c>/</c> separators, or an empty string.</summary>
    public string Folder
    {
        get
        {
            var normalized = Name.Replace('\\', '/');
            var slash = normalized.LastIndexOf('/');
            return slash < 0 ? string.Empty : normalized[..slash];
        }
    }

    /// <summary>The cell name: <see cref="LeafName"/> without its extension.</summary>
    public string CellName => Path.GetFileNameWithoutExtension(LeafName);

    /// <summary>The extension without its dot, in upper case, or an empty string.</summary>
    public string Extension => Path.GetExtension(LeafName).TrimStart('.').ToUpperInvariant();

    /// <summary>
    /// The update number the extension gives (0 for a base cell, <c>.000</c>),
    /// or <see langword="null"/> when the file isn't a dataset file.
    /// </summary>
    public int? UpdateNumber
        => Extension.Length == 3 && int.TryParse(Extension, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>The file's catalogue entry, or <see langword="null"/> when it isn't catalogued.</summary>
    public S57CatalogEntry? Entry { get; }

    /// <summary><see langword="true"/> when the file was found.</summary>
    public bool Exists
    {
        get => _exists ??= ReadContent() is not null;
        private init => _exists = value;
    }

    private bool? _exists;

    /// <summary>Reads the file's content, or returns <see langword="null"/> when it is missing.</summary>
    public byte[]? ReadContent() => _read();

    /// <summary>
    /// The dataset file parsed as an S-57 document, or <see langword="null"/>
    /// when it is missing, isn't a dataset file or can't be read
    /// (<see cref="ReadError"/> says why).
    /// </summary>
    public S57Document? Document
    {
        get
        {
            Parse();
            return _document;
        }
    }

    /// <summary>Why the dataset file couldn't be read, or <see langword="null"/>.</summary>
    public string? ReadError
    {
        get
        {
            Parse();
            return _readError;
        }
    }

    internal static S58ExchangeSetFile FromDisk(string name, S57CatalogEntry? entry, string? path)
        => new(name, entry, () => path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null) { Exists = path is not null };

    private void Parse()
    {
        if (_parsed) return;
        _parsed = true;
        if (UpdateNumber is null) return;
        if (ReadContent() is not { } bytes)
        {
            _readError = "The file is missing.";
            return;
        }
        try
        {
            var document = S57DocumentReader.Read(bytes);
            if (document.DataSetIdentification is null && document.FeatureRecords.Count == 0 && document.VectorRecords.Count == 0)
                _readError = "It holds no S-57 records.";
            else
                _document = document;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _readError = ex.Message;
        }
    }
}
