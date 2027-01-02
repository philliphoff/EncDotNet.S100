using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>
/// An exchange set as <see cref="S158Part100ExchangeSetRules"/> reads it: the
/// catalogue's XML, the discovery-metadata records with their verification
/// results, and what the files beside it show.
/// </summary>
/// <remarks>
/// The catalogue is kept as written, because the parsed
/// <see cref="ExchangeCatalogue"/> drops what the checks look for (repeated
/// elements, unknown values, locale ids, contacts, temporal extents). A
/// catalogue that can't be read still makes a view, so the rules can report
/// it.
/// </remarks>
public sealed class ExchangeSetValidationView
{
    private const string PermitFileName = "PERMIT.XML";
    private const string PermitSignatureFileName = "PERMIT.SIGN";

    private ExchangeSetValidationView(string cataloguePath, ExchangeSetValidationOptions options)
    {
        CataloguePath = cataloguePath;
        Options = options;
    }

    /// <summary>The catalogue's path in the exchange set.</summary>
    public string CataloguePath { get; }

    /// <summary>Why the catalogue can't be read, or <see langword="null"/>.</summary>
    public string? ReadError { get; private init; }

    internal ExchangeSetValidationOptions Options { get; }

    /// <summary>The catalogue's root element, or <see langword="null"/> when it isn't XML.</summary>
    internal XElement? Root { get; private init; }

    /// <summary>The records, in <see cref="ExchangeSetVerifier"/>'s order: datasets, support files, catalogues.</summary>
    internal IReadOnlyList<ExchangeSetRecord> Records { get; private init; } = [];

    internal IEnumerable<ExchangeSetRecord> Datasets => Records.Where(r => r.Kind == ExchangeSetRecordKind.Dataset);

    internal IEnumerable<ExchangeSetRecord> SupportFiles => Records.Where(r => r.Kind == ExchangeSetRecordKind.SupportFile);

    /// <summary>Whether <c>CATALOG.SIGN</c> is beside the catalogue.</summary>
    internal bool HasCatalogueSignature { get; private init; }

    /// <summary>What is wrong with the signature of the <c>PERMIT.XML</c> beside the catalogue, or <see langword="null"/>.</summary>
    internal ValidationMessage? PermitSignatureProblem { get; private init; }

    /// <summary>The file name findings on the catalogue itself carry.</summary>
    internal string CatalogueFileName => CataloguePath[(CataloguePath.Replace('\\', '/').LastIndexOf('/') + 1)..];

    /// <summary>The dataset facts for a record, or <see langword="null"/>.</summary>
    internal ExchangeSetDatasetFacts? FactsFor(ExchangeSetRecord record) => Options.DatasetFacts.GetValueOrDefault(record.Path);

    /// <summary>
    /// Reads the exchange set in <paramref name="source"/>. Never throws for a
    /// catalogue that can't be read: see <see cref="ReadError"/>.
    /// </summary>
    /// <param name="source">The exchange set, rooted at the folder that holds the catalogue. It isn't disposed.</param>
    /// <param name="cataloguePath">The catalogue's path in <paramref name="source"/>.</param>
    /// <param name="options">The verification result, dataset facts and folder name, when known.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <exception cref="FileNotFoundException">There's no catalogue at <paramref name="cataloguePath"/>.</exception>
    public static async Task<ExchangeSetValidationView> ReadAsync(
        IAssetSource source,
        string cataloguePath = "CATALOG.XML",
        ExchangeSetValidationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(cataloguePath);
        options ??= new ExchangeSetValidationOptions();

        var content = (await source.ReadAllBytesAsync(cataloguePath, cancellationToken).ConfigureAwait(false)).Bytes.ToArray();
        XElement? root = null;
        string? readError = null;
        try
        {
            using var stream = new MemoryStream(content);
            root = XDocument.Load(stream).Root;
            stream.Position = 0;
            ExchangeCatalogueReader.Read(stream);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException)
        {
            readError = ex.Message;
        }

        var elements = root is null ? [] : RecordElements(root).ToList();
        var results = options.Verification?.FileResults;
        var records = new List<ExchangeSetRecord>(elements.Count);
        for (var i = 0; i < elements.Count; i++)
        {
            var (kind, element) = elements[i];
            var bare = new ExchangeSetRecord(kind, element);
            var result = results?.Count == elements.Count ? results[i] : null;
            var expectsFile = bare.Path.Length > 0 && !bare.IsWithdrawal && !bare.IsDeletion;
            var missing = expectsFile
                && (result is null
                    ? !await ExistsAsync(source, bare.Path, cancellationToken).ConfigureAwait(false)
                    : result.Outcome == VerificationOutcome.FileMissing);
            records.Add(new ExchangeSetRecord(kind, element)
            {
                Verification = result,
                IsMissing = missing,
                CompressedHeader = expectsFile && !missing && bare.IsTrue("compressionFlag") && !bare.IsTrue("dataProtection")
                    ? await ReadHeaderAsync(source, bare.Path, cancellationToken).ConfigureAwait(false)
                    : null,
            });
        }

        return new ExchangeSetValidationView(cataloguePath, options)
        {
            Root = root,
            ReadError = readError,
            Records = records,
            HasCatalogueSignature = options.Verification?.CatalogueSignature is { } signature
                ? signature.Outcome != VerificationOutcome.NotSigned
                : await ExistsAsync(source, CatalogueSignatureVerifier.SignatureFileName, cancellationToken).ConfigureAwait(false),
            PermitSignatureProblem = await FindPermitSignatureProblemAsync(source, cancellationToken).ConfigureAwait(false),
        };
    }

    // The records ExchangeCatalogueReader reads, in the order ExchangeSetVerifier
    // reports them: the wrapper element's records, or else those directly under
    // the root (the legacy layout), or a support-file wrapper that is itself the
    // record.
    private static IEnumerable<(ExchangeSetRecordKind Kind, XElement Element)> RecordElements(XElement root)
    {
        foreach (var element in Collect("datasetDiscoveryMetadata", "_DatasetDiscoveryMetadata"))
            yield return (ExchangeSetRecordKind.Dataset, element);

        foreach (var container in root.Elements().Where(e => e.Name.LocalName == "supportFileDiscoveryMetadata"))
        {
            var typed = container.Elements().Where(e => e.Name.LocalName.EndsWith("_SupportFileDiscoveryMetadata", StringComparison.Ordinal)).ToList();
            if (typed.Count == 0 && ExchangeSetRecord.Child(container, "fileName") is not null)
                typed.Add(container);
            foreach (var element in typed)
                yield return (ExchangeSetRecordKind.SupportFile, element);
        }

        foreach (var element in Collect("catalogueDiscoveryMetadata", "_CatalogueDiscoveryMetadata"))
            yield return (ExchangeSetRecordKind.Catalogue, element);

        List<XElement> Collect(string wrapper, string suffix)
        {
            List<XElement> Typed(XElement? parent) =>
                [.. (parent?.Elements() ?? []).Where(e => e.Name.LocalName.EndsWith(suffix, StringComparison.Ordinal))];
            var wrapped = Typed(ExchangeSetRecord.Child(root, wrapper));
            return wrapped.Count > 0 ? wrapped : Typed(root);
        }
    }

    private static async Task<ValidationMessage?> FindPermitSignatureProblemAsync(IAssetSource source, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(source, PermitFileName, cancellationToken).ConfigureAwait(false)) return null;
        try
        {
            await using var stream = await source.OpenAsync(PermitSignatureFileName, cancellationToken).ConfigureAwait(false);
            StandaloneDigitalSignatureReader.Read(stream);
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return $"there's no {PermitSignatureFileName}";
        }
        catch (Exception ex) when (ex is XmlException or FormatException or IOException)
        {
            return $"{PermitSignatureFileName} can't be read: {ex.Message}";
        }
    }

    private static async Task<bool> ExistsAsync(IAssetSource source, string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await source.OpenAsync(path, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<byte[]?> ReadHeaderAsync(IAssetSource source, string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await source.OpenAsync(path, cancellationToken).ConfigureAwait(false);
            var header = new byte[10];
            var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            return header[..read];
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
