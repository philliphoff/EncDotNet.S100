using System.Globalization;
using System.Xml.Linq;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>The kinds of discovery-metadata record (S-100 Part 17 §17-4.5).</summary>
internal enum ExchangeSetRecordKind
{
    /// <summary><c>S100_DatasetDiscoveryMetadata</c>.</summary>
    Dataset,

    /// <summary><c>S100_SupportFileDiscoveryMetadata</c>.</summary>
    SupportFile,

    /// <summary><c>S100_CatalogueDiscoveryMetadata</c>.</summary>
    Catalogue,
}

/// <summary>
/// One discovery-metadata record of an exchange catalogue, read from its XML
/// without the defaults <see cref="ExchangeCatalogueReader"/> applies.
/// </summary>
internal sealed class ExchangeSetRecord
{
    public ExchangeSetRecord(ExchangeSetRecordKind kind, XElement element)
    {
        Kind = kind;
        Element = element;

        var name = Text("fileName");
        if (name is not null)
        {
            Path = ExchangeSet.ResolveRelativePath(Text("filePath") ?? Text("fileLocation"), name);
            FileName = Path[(Path.LastIndexOf('/') + 1)..];
        }

        Purpose = Text("purpose");
        EditionNumber = Integer("editionNumber");
        UpdateNumber = Integer("updateNumber");
        IssueDate = ExchangeSetText.Date(Text("issueDate"));
        ProductIdentifier = Child(Child(element, "productSpecification"), "productIdentifier")?.Value.Trim() is { Length: > 0 } id ? id : null;
        Signatures = [.. element.Elements().Where(e => e.Name.LocalName == "digitalSignatureValue").SelectMany(e => e.Elements())];
        SupportedResources = [.. element.Elements().Where(e => e.Name.LocalName == "supportedResource").Select(e => e.Value.Trim()).Where(v => v.Length > 0)];
    }

    public ExchangeSetRecordKind Kind { get; }

    public XElement Element { get; }

    /// <summary>The file's path in the exchange set, or empty when the record has no <c>fileName</c>.</summary>
    public string Path { get; } = string.Empty;

    /// <summary>The file name without its folders.</summary>
    public string FileName { get; } = string.Empty;

    /// <summary>The folders of <see cref="Path"/>.</summary>
    public string[] Folders => Path.Split('/')[..^1];

    public string? Purpose { get; }

    public int? EditionNumber { get; }

    public int? UpdateNumber { get; }

    public DateOnly? IssueDate { get; }

    public string? ProductIdentifier { get; }

    public IReadOnlyList<XElement> Signatures { get; }

    public IReadOnlyList<string> SupportedResources { get; }

    /// <summary>The verifier's result for the file, when the exchange set was verified.</summary>
    public FileVerificationResult? Verification { get; init; }

    /// <summary>Whether the file isn't in the exchange set.</summary>
    public bool IsMissing { get; init; }

    /// <summary>The first bytes of a file the catalogue says is compressed and not encrypted.</summary>
    public byte[]? CompressedHeader { get; init; }

    /// <summary>The number a three-digit extension gives, as in <c>.001</c>, or <see langword="null"/>.</summary>
    public int? ExtensionNumber
    {
        get
        {
            var extension = System.IO.Path.GetExtension(FileName);
            return extension.Length == 4 && int.TryParse(extension.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        }
    }

    public bool IsCancellation => string.Equals(Purpose, "cancellation", StringComparison.OrdinalIgnoreCase);

    /// <summary>A cancellation without a file: the record names the cancelled dataset (§17-4.4.1).</summary>
    public bool IsWithdrawal => Kind == ExchangeSetRecordKind.Dataset && IsCancellation && ExtensionNumber is null;

    public bool IsReissue => string.Equals(Purpose, "reissue", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a dataset record is an update rather than a base dataset.</summary>
    public bool IsUpdate => !IsReissue && !IsWithdrawal
        && (string.Equals(Purpose, "update", StringComparison.OrdinalIgnoreCase) || ExtensionNumber > 0 || UpdateNumber > 0);

    /// <summary>Whether the support file is being deleted, so it has no file.</summary>
    public bool IsDeletion => string.Equals(Text("revisionStatus"), "deletion", StringComparison.OrdinalIgnoreCase);

    public bool IsIsoMetadata => string.Equals(Text("resourcePurpose"), "ISOMetadata", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name a base dataset and its updates share: the file name without
    /// its extension and, on an update, without a <c>_nnn</c> update suffix
    /// (as S-128 PS §11.2.3 names updates).
    /// </summary>
    public string SeriesName
    {
        get
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(FileName);
            return IsUpdate && ExtensionNumber is null && name.Length > 4 && name[^4] == '_' && name.AsSpan(name.Length - 3).IndexOfAnyExceptInRange('0', '9') < 0
                ? name[..^4]
                : name;
        }
    }

    /// <summary>The trimmed text of a child element, or <see langword="null"/> when it's absent or empty.</summary>
    public string? Text(string localName) => Child(Element, localName)?.Value.Trim() is { Length: > 0 } text ? text : null;

    public bool IsTrue(string localName) => Text(localName) is "true" or "1" or "True" or "TRUE";

    /// <summary>The record in a finding message: its kind and file.</summary>
    public ValidationMessage Label => (Kind, Path.Length) switch
    {
        (ExchangeSetRecordKind.Dataset, 0) => (ValidationMessage)$"Dataset with no fileName",
        (ExchangeSetRecordKind.Dataset, _) => $"Dataset {Path}",
        (ExchangeSetRecordKind.SupportFile, 0) => $"Support file with no fileName",
        (ExchangeSetRecordKind.SupportFile, _) => $"Support file {Path}",
        (_, 0) => $"Catalogue file with no fileName",
        _ => $"Catalogue file {Path}",
    };

    public override string ToString() => Label.ToString();

    private int? Integer(string localName) =>
        int.TryParse(Text(localName), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    internal static XElement? Child(XElement? parent, string localName) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}
