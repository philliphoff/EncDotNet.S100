using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.ExchangeSets.Diagnostics;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets;

/// <summary>
/// Parses an S-100 Part 17 exchange catalogue (<c>CATALOG.XML</c>) into an
/// <see cref="ExchangeCatalogue"/>.
/// </summary>
/// <remarks>
/// The catalogue namespace is taken from the root element, so product-specific
/// namespaces and discovery elements (e.g. <c>S102_DatasetDiscoveryMetadata</c>)
/// are accepted alongside the generic <c>S100_*</c> ones, as is the legacy
/// <c>S100EC</c> layout without wrapper elements. Most optional elements that are
/// absent or unparseable yield <see langword="null"/> or default values rather
/// than errors; Part 15 digital-signature elements are validated strictly.
/// <see cref="ExchangeSet.OpenAsync"/> uses this reader to open an exchange set.
/// </remarks>
public static class ExchangeCatalogueReader
{
    private static readonly XNamespace Gco = "http://standards.iso.org/iso/19115/-3/gco/1.0";
    private static readonly XNamespace Cit = "http://standards.iso.org/iso/19115/-3/cit/2.0";
    private static readonly XNamespace Mri = "http://standards.iso.org/iso/19115/-3/mri/1.0";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    /// <summary>
    /// S-100 security-schema namespaces accepted for backwards-compatible
    /// exchange catalogue parsing.
    /// </summary>
    /// <remarks>S-100 Edition 5.2.1 Part 15 §15-8.11.</remarks>
    private static readonly HashSet<string> S100SecurityNamespaces =
    [
        "http://www.iho.int/s100/se/5.0",
        "http://www.iho.int/s100/se/5.1",
        "http://www.iho.int/s100/se/5.2",
    ];

    /// <summary>Reads an exchange catalogue from a stream.</summary>
    /// <param name="stream">A readable stream positioned at the start of the <c>CATALOG.XML</c> content. It is not disposed.</param>
    /// <returns>The parsed catalogue.</returns>
    /// <exception cref="XmlException">
    /// The XML is malformed or has no root element; a required element is
    /// missing (the catalogue <c>identifier</c> or its <c>identifier</c> child,
    /// unless <see cref="ExchangeCatalogueReadOptions.AllowMissingIdentifier"/>
    /// is set; the <c>fileName</c> of a dataset discovery-metadata record; or
    /// that of a support-file or catalogue record, unless
    /// <see cref="ExchangeCatalogueReadOptions.SkipIncompleteSupportRecords"/>
    /// is set); or, when security is read, a
    /// <c>digitalSignatureValue</c> is invalid (not exactly one child, an
    /// unrecognized security namespace or signature element, a missing required
    /// or disallowed attribute, an unsupported <c>dataStatus</c>, or an empty or
    /// non-base64 value). The message names the missing element.
    /// </exception>
    /// <exception cref="FormatException">
    /// A certificate in the <c>certificates</c> block is not valid base64
    /// (only when security is read).
    /// </exception>
    /// <remarks>
    /// The document is not validated against the Part 17 schema. Elements that
    /// the returned model declares non-nullable are checked for presence, so a
    /// catalogue that lacks one fails with an <see cref="XmlException"/> rather
    /// than yielding <see langword="null"/> in a non-nullable property. The
    /// identifier's <c>dateTime</c> is lenient because the legacy <c>S100EC</c>
    /// layout omits it: the legacy <c>date</c> is used instead, or an empty
    /// string when neither is present. Optional elements that are absent or
    /// unparseable yield <see langword="null"/> or default values.
    /// </remarks>
    public static ExchangeCatalogue Read(Stream stream) =>
        Read(stream, ExchangeCatalogueReadOptions.Default);

    /// <summary>Reads an exchange catalogue from a file path or URI.</summary>
    /// <param name="path">The path (or URI) of the <c>CATALOG.XML</c> file, as accepted by <see cref="XDocument.Load(string)"/>.</param>
    /// <returns>The parsed catalogue.</returns>
    /// <exception cref="XmlException">
    /// The XML is malformed or has no root element; a required element is
    /// missing (the catalogue <c>identifier</c> or its <c>identifier</c> child,
    /// unless <see cref="ExchangeCatalogueReadOptions.AllowMissingIdentifier"/>
    /// is set; the <c>fileName</c> of a dataset discovery-metadata record; or
    /// that of a support-file or catalogue record, unless
    /// <see cref="ExchangeCatalogueReadOptions.SkipIncompleteSupportRecords"/>
    /// is set); or, when security is read, a
    /// <c>digitalSignatureValue</c> is invalid (not exactly one child, an
    /// unrecognized security namespace or signature element, a missing required
    /// or disallowed attribute, an unsupported <c>dataStatus</c>, or an empty or
    /// non-base64 value). The message names the missing element.
    /// </exception>
    /// <exception cref="FormatException">
    /// A certificate in the <c>certificates</c> block is not valid base64
    /// (only when security is read).
    /// </exception>
    /// <remarks>
    /// The document is not validated against the Part 17 schema. Elements that
    /// the returned model declares non-nullable are checked for presence, so a
    /// catalogue that lacks one fails with an <see cref="XmlException"/> rather
    /// than yielding <see langword="null"/> in a non-nullable property. The
    /// identifier's <c>dateTime</c> is lenient because the legacy <c>S100EC</c>
    /// layout omits it: the legacy <c>date</c> is used instead, or an empty
    /// string when neither is present. Optional elements that are absent or
    /// unparseable yield <see langword="null"/> or default values.
    /// </remarks>
    /// <exception cref="IOException">The file cannot be opened or read.</exception>
    public static ExchangeCatalogue Read(string path) =>
        Read(path, ExchangeCatalogueReadOptions.Default);

    /// <summary>
    /// Reads an exchange catalogue from a stream with the given options (for
    /// example <see cref="ExchangeCatalogueReadOptions.DiscoveryOnly"/>).
    /// </summary>
    /// <param name="stream">A readable stream positioned at the start of the <c>CATALOG.XML</c> content. It is not disposed.</param>
    /// <param name="options">What to read, and how strictly.</param>
    /// <returns>The parsed catalogue.</returns>
    /// <exception cref="XmlException">
    /// The XML is malformed or has no root element; a required element is
    /// missing (the catalogue <c>identifier</c> or its <c>identifier</c> child,
    /// unless <see cref="ExchangeCatalogueReadOptions.AllowMissingIdentifier"/>
    /// is set; the <c>fileName</c> of a dataset discovery-metadata record; or
    /// that of a support-file or catalogue record, unless
    /// <see cref="ExchangeCatalogueReadOptions.SkipIncompleteSupportRecords"/>
    /// is set); or, when security is read, a
    /// <c>digitalSignatureValue</c> is invalid (not exactly one child, an
    /// unrecognized security namespace or signature element, a missing required
    /// or disallowed attribute, an unsupported <c>dataStatus</c>, or an empty or
    /// non-base64 value). The message names the missing element.
    /// </exception>
    /// <exception cref="FormatException">
    /// A certificate in the <c>certificates</c> block is not valid base64
    /// (only when security is read).
    /// </exception>
    /// <remarks>
    /// The document is not validated against the Part 17 schema. Elements that
    /// the returned model declares non-nullable are checked for presence, so a
    /// catalogue that lacks one fails with an <see cref="XmlException"/> rather
    /// than yielding <see langword="null"/> in a non-nullable property. The
    /// identifier's <c>dateTime</c> is lenient because the legacy <c>S100EC</c>
    /// layout omits it: the legacy <c>date</c> is used instead, or an empty
    /// string when neither is present. Optional elements that are absent or
    /// unparseable yield <see langword="null"/> or default values.
    /// </remarks>
    public static ExchangeCatalogue Read(Stream stream, ExchangeCatalogueReadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var activity = Telemetry.ActivitySource.StartActivity("s100.exchangeset.parse");
        var doc = XDocument.Load(stream);
        return ReadCatalogue(doc.Root ?? throw new XmlException("Missing root element."), options);
    }

    /// <summary>
    /// Reads an exchange catalogue from a file path or URI with the given
    /// options (for example <see cref="ExchangeCatalogueReadOptions.DiscoveryOnly"/>).
    /// </summary>
    /// <param name="path">The path (or URI) of the <c>CATALOG.XML</c> file, as accepted by <see cref="XDocument.Load(string)"/>.</param>
    /// <param name="options">What to read, and how strictly.</param>
    /// <returns>The parsed catalogue.</returns>
    /// <exception cref="XmlException">
    /// The XML is malformed or has no root element; a required element is
    /// missing (the catalogue <c>identifier</c> or its <c>identifier</c> child,
    /// unless <see cref="ExchangeCatalogueReadOptions.AllowMissingIdentifier"/>
    /// is set; the <c>fileName</c> of a dataset discovery-metadata record; or
    /// that of a support-file or catalogue record, unless
    /// <see cref="ExchangeCatalogueReadOptions.SkipIncompleteSupportRecords"/>
    /// is set); or, when security is read, a
    /// <c>digitalSignatureValue</c> is invalid (not exactly one child, an
    /// unrecognized security namespace or signature element, a missing required
    /// or disallowed attribute, an unsupported <c>dataStatus</c>, or an empty or
    /// non-base64 value). The message names the missing element.
    /// </exception>
    /// <exception cref="FormatException">
    /// A certificate in the <c>certificates</c> block is not valid base64
    /// (only when security is read).
    /// </exception>
    /// <remarks>
    /// The document is not validated against the Part 17 schema. Elements that
    /// the returned model declares non-nullable are checked for presence, so a
    /// catalogue that lacks one fails with an <see cref="XmlException"/> rather
    /// than yielding <see langword="null"/> in a non-nullable property. The
    /// identifier's <c>dateTime</c> is lenient because the legacy <c>S100EC</c>
    /// layout omits it: the legacy <c>date</c> is used instead, or an empty
    /// string when neither is present. Optional elements that are absent or
    /// unparseable yield <see langword="null"/> or default values.
    /// </remarks>
    /// <exception cref="IOException">The file cannot be opened or read.</exception>
    public static ExchangeCatalogue Read(string path, ExchangeCatalogueReadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var activity = Telemetry.ActivitySource.StartActivity("s100.exchangeset.parse");
        activity?.SetTag("s100.exchangeset.path", path);
        var doc = XDocument.Load(path);
        return ReadCatalogue(doc.Root ?? throw new XmlException("Missing root element."), options);
    }

    private static ExchangeCatalogue ReadCatalogue(XElement root, ExchangeCatalogueReadOptions options)
    {
        var security = options.ReadSecurity;
        XNamespace xc = root.Name.Namespace;
        XNamespace lan = root.GetNamespaceOfPrefix("lan")
            ?? "http://standards.iso.org/iso/19115/-3/lan/2.0";

        // identifier is mandatory (S-100 Part 17), but some producers omit it
        // (e.g. IC-ENC AU S-102); lenient callers read an absent one as empty.
        var identifierEl = options.AllowMissingIdentifier
            ? root.Element(xc + "identifier")
            : RequiredElement(root, xc + "identifier");
        var contactEl = root.Element(xc + "contact");
        var defaultLocaleEl = root.Element(xc + "defaultLocale");

        return new ExchangeCatalogue
        {
            Identifier = new ExchangeCatalogueIdentifier
            {
                Identifier = identifierEl is null
                    ? string.Empty
                    : options.AllowMissingIdentifier
                        ? (string?)identifierEl.Element(xc + "identifier") ?? string.Empty
                        : (string)RequiredElement(identifierEl, xc + "identifier"),
                DateTime = identifierEl is null ? string.Empty : ReadIdentifierDateTime(identifierEl, xc),
            },
            Contact = ReadContact(contactEl, xc),
            ProductSpecification = ReadProductSpecification(root.Element(xc + "productSpecification"), xc),
            DefaultLocaleLanguage = ReadLocaleLanguage(defaultLocaleEl, lan),
            DefaultLocaleCharacterEncoding = ReadLocaleCharacterEncoding(defaultLocaleEl, lan),
            Description = ReadCharacterString(root.Element(xc + "exchangeCatalogueDescription")),
            Comment = ReadCharacterString(root.Element(xc + "exchangeCatalogueComment")),
            DataServerIdentifier = (string?)root.Element(xc + "dataServerIdentifier"),
            Certificates = security ? ReadCertificateBlock(root.Element(xc + "certificates")) : null,
            DatasetDiscoveryMetadata = CollectDiscoveryRecords(
                    root, xc, "datasetDiscoveryMetadata", "_DatasetDiscoveryMetadata")
                .Select(e => ReadDatasetDiscovery(e, xc, lan, security))
                .ToList(),
            SupportFileDiscoveryMetadata = ReadSupportFileDiscoveries(root, xc, security, options.SkipIncompleteSupportRecords),
            CatalogueDiscoveryMetadata = CollectDiscoveryRecords(
                    root, xc, "catalogueDiscoveryMetadata", "_CatalogueDiscoveryMetadata")
                // Lenient reads drop records lacking their fileName rather than
                // failing the whole catalogue (e.g. IC-ENC NL S-104/S-111).
                .Where(e => !options.SkipIncompleteSupportRecords || e.Element(xc + "fileName") is not null)
                .Select(e => ReadCatalogueDiscovery(e, xc, lan, security))
                .ToList(),
        };
    }

    /// <summary>
    /// Reads the catalogue creation date-time from <c>identifier/dateTime</c>.
    /// The legacy <c>S100EC</c> layout (e.g. S-411) carries
    /// <c>identifier/date</c> (wrapping a <c>gco:Date</c>) instead, whose text
    /// is used when <c>dateTime</c> is absent, and an empty string when both
    /// are.
    /// </summary>
    private static string ReadIdentifierDateTime(XElement identifierEl, XNamespace xc) =>
        (string?)identifierEl.Element(xc + "dateTime")
            ?? identifierEl.Element(xc + "date")?.Value.Trim()
            ?? "";

    private static XElement RequiredElement(XElement parent, XName name) =>
        parent.Element(name)
            ?? throw new XmlException(
                $"Exchange catalogue element '{parent.Name.LocalName}' is missing required element '{name.LocalName}'.");

    /// <summary>
    /// Collects typed discovery records (e.g. <c>S100_DatasetDiscoveryMetadata</c>)
    /// from a catalogue, tolerating both layouts seen in the wild. Modern
    /// S-100 (Edition 5.x, Part 17) nests the records inside a wrapper
    /// element (e.g. <c>datasetDiscoveryMetadata</c>); the legacy
    /// <c>S100EC</c> schema used by some products — notably JCOMM/IHO
    /// S-411 — places the same <c>*_DatasetDiscoveryMetadata</c> records
    /// directly under the catalogue root with no wrapper. When the wrapper
    /// contains typed records its children are used; otherwise the root is
    /// scanned directly.
    /// </summary>
    private static IEnumerable<XElement> CollectDiscoveryRecords(
        XElement root, XNamespace xc, string wrapperName, string suffix)
    {
        var wrapper = root.Element(xc + wrapperName);
        if (wrapper is not null)
        {
            var wrappedMatches = wrapper
                .Elements()
                .Where(e => e.Name.LocalName.EndsWith(suffix, StringComparison.Ordinal))
                .ToList();

            if (wrappedMatches.Count > 0)
            {
                return wrappedMatches;
            }
        }

        return root
            .Elements()
            .Where(e => e.Name.LocalName.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static ExchangeCatalogueContact? ReadContact(XElement? element, XNamespace xc)
    {
        if (element is null) return null;

        var addressEl = element.Element(xc + "address");

        return new ExchangeCatalogueContact
        {
            Organization = ReadCharacterString(element.Element(xc + "organization")),
            Phone = ReadNestedCharacterString(element.Element(xc + "phone"), Cit + "number"),
            DeliveryPoint = ReadNestedCharacterString(addressEl, Cit + "deliveryPoint"),
            City = ReadNestedCharacterString(addressEl, Cit + "city"),
            AdministrativeArea = ReadNestedCharacterString(addressEl, Cit + "administrativeArea"),
            PostalCode = ReadNestedCharacterString(addressEl, Cit + "postalCode"),
            Country = ReadNestedCharacterString(addressEl, Cit + "country"),
        };
    }

    private static ProductSpecification? ReadProductSpecification(XElement? element, XNamespace xc)
    {
        if (element is null) return null;

        var numberStr = (string?)element.Element(xc + "number");

        return new ProductSpecification
        {
            Name = (string?)element.Element(xc + "name"),
            Version = (string?)element.Element(xc + "version"),
            Date = (string?)element.Element(xc + "date"),
            ProductIdentifier = (string?)element.Element(xc + "productIdentifier"),
            Number = int.TryParse(numberStr, CultureInfo.InvariantCulture, out var n) ? n : null,
            CompliancyCategory = (string?)element.Element(xc + "compliancyCategory"),
        };
    }

    private static DatasetDiscoveryMetadata ReadDatasetDiscovery(
        XElement element, XNamespace xc, XNamespace lan, bool security)
    {
        var defaultLocaleEl = element.Element(xc + "defaultLocale");
        var digitalSignatures = security ? ReadDigitalSignatures(element, xc) : [];

        return new DatasetDiscoveryMetadata
        {
            FileName = (string)RequiredElement(element, xc + "fileName"),
            FilePath = (string?)element.Element(xc + "filePath"),
            Description = ReadCharacterString(element.Element(xc + "description")),
            CompressionFlag = ParseBool(element, "compressionFlag", xc),
            DataProtection = ParseBool(element, "dataProtection", xc),
            DigitalSignatureReference = (string?)element.Element(xc + "digitalSignatureReference"),
            DigitalSignatureAlgorithm = ParseSignatureAlgorithm(element, xc),
            DigitalSignatureValue = digitalSignatures.FirstOrDefault(),
            DigitalSignatures = digitalSignatures,
            ExpectedHash = ReadExpectedHash(element),
            Copyright = ParseBool(element, "copyright", xc),
            Classification = ReadCodeListValue(element.Element(xc + "classification")),
            Purpose = (string?)element.Element(xc + "purpose"),
            NotForNavigation = ParseBool(element, "notForNavigation", xc),
            SpecificUsage = ReadSpecificUsage(element.Element(xc + "specificUsage")),
            EditionNumber = ParseInt(element, "editionNumber", xc),
            UpdateNumber = ParseInt(element, "updateNumber", xc),
            UpdateApplicationDate = (string?)element.Element(xc + "updateApplicationDate"),
            IssueDate = (string?)element.Element(xc + "issueDate"),
            BoundingBox = ReadBoundingBox(element.Element(xc + "boundingBox")),
            TemporalExtent = ReadTemporalExtent(element.Element(xc + "temporalExtent"), xc),
            ProductSpecification = ReadProductSpecification(element.Element(xc + "productSpecification"), xc),
            ProducingAgency = ReadProducingAgency(element.Element(xc + "producingAgency")),
            EncodingFormat = (string?)element.Element(xc + "encodingFormat"),
            DataCoverages = element
                .Elements(xc + "dataCoverage")
                .Select(e => ReadDataCoverage(e, xc))
                .ToList(),
            DefaultLocaleLanguage = ReadLocaleLanguage(defaultLocaleEl, lan),
            DefaultLocaleCharacterEncoding = ReadLocaleCharacterEncoding(defaultLocaleEl, lan),
            MetadataDateStamp = (string?)element.Element(xc + "metadataDateStamp"),
            NavigationPurpose = (string?)element.Element(xc + "navigationPurpose"),
        };
    }

    /// <summary>
    /// Reads all support-file discovery records from the catalogue root,
    /// tolerating both encodings seen in the wild: a single
    /// <c>supportFileDiscoveryMetadata</c> container wrapping typed
    /// <c>*_SupportFileDiscoveryMetadata</c> children, and repeated
    /// <c>supportFileDiscoveryMetadata</c> elements that carry the fields
    /// inline. S-100 Edition 5.2.1 Part 17.
    /// </summary>
    private static List<SupportFileDiscoveryMetadata> ReadSupportFileDiscoveries(
        XElement root, XNamespace xc, bool security, bool skipIncomplete)
    {
        var result = new List<SupportFileDiscoveryMetadata>();

        foreach (var container in root.Elements(xc + "supportFileDiscoveryMetadata"))
        {
            var typed = container
                .Elements()
                .Where(e => e.Name.LocalName.EndsWith("_SupportFileDiscoveryMetadata", StringComparison.Ordinal))
                .ToList();

            if (typed.Count > 0)
            {
                result.AddRange(typed
                    .Where(e => !skipIncomplete || e.Element(xc + "fileName") is not null)
                    .Select(e => ReadSupportFileDiscovery(e, xc, security)));
                continue;
            }

            // Inline (repeated-sibling) form: the container itself is the record.
            if (container.Element(xc + "fileName") is not null)
                result.Add(ReadSupportFileDiscovery(container, xc, security));
        }

        return result;
    }

    private static SupportFileDiscoveryMetadata ReadSupportFileDiscovery(
        XElement element, XNamespace xc, bool security)
    {
        var digitalSignatures = security ? ReadDigitalSignatures(element, xc) : [];

        return new SupportFileDiscoveryMetadata
        {
            FileName = (string)RequiredElement(element, xc + "fileName"),
            // S-100 Edition 5.2.1 Part 17: support file discovery declares its
            // directory via <fileLocation>; some producers instead reuse the
            // dataset-style <filePath>. Accept either so support files placed in
            // a sub-directory (e.g. "support/") resolve correctly.
            FilePath = (string?)element.Element(xc + "filePath")
                ?? (string?)element.Element(xc + "fileLocation"),
            RevisionStatus = (string?)element.Element(xc + "revisionStatus"),
            EditionNumber = ParseInt(element, "editionNumber", xc),
            IssueDate = (string?)element.Element(xc + "issueDate"),
            SupportFileSpecificationName = (string?)element
                .Element(xc + "supportFileSpecification")?
                .Element(xc + "name"),
            DataType = (string?)element.Element(xc + "dataType"),
            CompressionFlag = ParseBool(element, "compressionFlag", xc),
            DigitalSignatureReference = (string?)element.Element(xc + "digitalSignatureReference"),
            DigitalSignatureAlgorithm = ParseSignatureAlgorithm(element, xc),
            DigitalSignatureValue = digitalSignatures.FirstOrDefault(),
            DigitalSignatures = digitalSignatures,
            ExpectedHash = ReadExpectedHash(element),
            SupportedResources = element
                .Elements(xc + "supportedResource")
                .Select(e => e.Value.Trim())
                .ToList(),
            ResourcePurpose = (string?)element.Element(xc + "resourcePurpose"),
        };
    }

    private static CatalogueDiscoveryMetadata ReadCatalogueDiscovery(
        XElement element, XNamespace xc, XNamespace lan, bool security)
    {
        var defaultLocaleEl = element.Element(xc + "defaultLocale");
        var digitalSignatures = security ? ReadDigitalSignatures(element, xc) : [];

        return new CatalogueDiscoveryMetadata
        {
            FileName = (string)RequiredElement(element, xc + "fileName"),
            FilePath = (string?)element.Element(xc + "filePath"),
            Purpose = (string?)element.Element(xc + "purpose"),
            EditionNumber = ParseInt(element, "editionNumber", xc),
            Scope = (string?)element.Element(xc + "scope"),
            VersionNumber = (string?)element.Element(xc + "versionNumber"),
            IssueDate = (string?)element.Element(xc + "issueDate"),
            ProductSpecification = ReadProductSpecification(element.Element(xc + "productSpecification"), xc),
            DigitalSignatureReference = (string?)element.Element(xc + "digitalSignatureReference"),
            DigitalSignatureAlgorithm = ParseSignatureAlgorithm(element, xc),
            DigitalSignatureValue = digitalSignatures.FirstOrDefault(),
            DigitalSignatures = digitalSignatures,
            ExpectedHash = ReadExpectedHash(element),
            CompressionFlag = ParseBool(element, "compressionFlag", xc),
            DefaultLocaleLanguage = ReadLocaleLanguage(defaultLocaleEl, lan),
            DefaultLocaleCharacterEncoding = ReadLocaleCharacterEncoding(defaultLocaleEl, lan),
        };
    }

    /// <summary>
    /// Reads a <c>boundingBox</c>. Bounds are matched by local name, so the
    /// conformant <c>gex:westBoundLongitude/gco:Decimal</c> and the plain-text
    /// <c>XC:westBoundLongitude</c> some producers write both work. A box with
    /// a missing or unparseable bound is <see langword="null"/> (a partial box
    /// would place the dataset at 0°, 0°), as is one that is not geographic
    /// (e.g. projected metres) or is a single point.
    /// </summary>
    internal static BoundingBox? ReadBoundingBox(XElement? element)
    {
        if (element is null) return null;

        return ReadBound(element, "westBoundLongitude") is { } west
            && ReadBound(element, "eastBoundLongitude") is { } east
            && ReadBound(element, "southBoundLatitude") is { } south
            && ReadBound(element, "northBoundLatitude") is { } north
            && south is >= -90 and <= 90 && north is >= -90 and <= 90 && south <= north
            && west is >= -360 and <= 360 && east is >= -360 and <= 360
            && !(south == north && west == east)
            ? new BoundingBox
            {
                WestBoundLongitude = west,
                EastBoundLongitude = east,
                SouthBoundLatitude = south,
                NorthBoundLatitude = north,
            }
            : null;
    }

    private static double? ReadBound(XElement box, string localName)
    {
        var bound = box.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        if (bound is null)
            return null;

        // gco:Decimal (or gco:Real) per ISO 19115-3; otherwise the element's own text.
        var text = bound.Elements().FirstOrDefault(e => e.Name.LocalName is "Decimal" or "Real")?.Value ?? bound.Value;
        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;
    }

    private static DataCoverage ReadDataCoverage(XElement element, XNamespace xc)
    {
        var maxStr = (string?)element.Element(xc + "maximumDisplayScale");
        var minStr = (string?)element.Element(xc + "minimumDisplayScale");
        var optimumStr = (string?)element.Element(xc + "optimumDisplayScale");
        var resolutionStr = (string?)element.Element(xc + "approximateGridResolution");

        return new DataCoverage
        {
            BoundingPolygon = element.Element(xc + "boundingPolygon")?.ToString(),
            BoundingBox = ReadBoundingBox(element.Element(xc + "boundingBox")),
            TemporalExtent = ReadTemporalExtent(element.Element(xc + "temporalExtent"), xc),
            OptimumDisplayScale = int.TryParse(optimumStr, CultureInfo.InvariantCulture, out var optimum) ? optimum : null,
            MaximumDisplayScale = int.TryParse(maxStr, CultureInfo.InvariantCulture, out var max) ? max : null,
            MinimumDisplayScale = int.TryParse(minStr, CultureInfo.InvariantCulture, out var min) ? min : null,
            ApproximateGridResolution = double.TryParse(resolutionStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var resolution)
                ? resolution
                : null,
        };
    }

    /// <summary>
    /// Reads a <c>temporalExtent</c> (S-100 Part 17). An instant that isn't an
    /// ISO 8601 date-time reads as absent, and one without a zone as UTC. An
    /// extent with neither instant is <see langword="null"/>.
    /// </summary>
    private static TemporalExtent? ReadTemporalExtent(XElement? element, XNamespace xc)
    {
        var begin = Instant("timeInstantBegin");
        var end = Instant("timeInstantEnd");
        return begin is null && end is null ? null : new TemporalExtent(begin, end);

        DateTime? Instant(string name) =>
            Iso8601Text.TryParseDateOrDateTime((string?)element?.Element(xc + name), out var utc) ? utc : null;
    }

    private static string? ReadCharacterString(XElement? element)
    {
        if (element is null) return null;
        return (string?)element.Element(Gco + "CharacterString") ?? element.Value;
    }

    private static string? ReadNestedCharacterString(XElement? parent, XName childName)
    {
        if (parent is null) return null;
        return ReadCharacterString(parent.Element(childName));
    }

    private static string? ReadCodeListValue(XElement? element)
    {
        if (element is null) return null;

        // Look for nested code list element with codeListValue attribute
        foreach (var child in element.Elements())
        {
            var attr = (string?)child.Attribute("codeListValue");
            if (attr is not null) return attr;
        }

        return element.Value;
    }

    private static string? ReadSpecificUsage(XElement? element)
    {
        if (element is null) return null;

        return ReadCharacterString(
            element.Element(Mri + "MD_Usage")?
                   .Element(Mri + "specificUsage"));
    }

    private static string? ReadProducingAgency(XElement? element)
    {
        if (element is null) return null;

        return ReadCharacterString(
            element.Element(Cit + "CI_Responsibility")?
                   .Element(Cit + "party")?
                   .Element(Cit + "CI_Organisation")?
                   .Element(Cit + "name"));
    }

    private static string? ReadLocaleLanguage(XElement? localeElement, XNamespace lan)
    {
        var langCode = localeElement?
            .Descendants(lan + "LanguageCode")
            .FirstOrDefault();

        return (string?)langCode?.Attribute("codeListValue");
    }

    private static string? ReadLocaleCharacterEncoding(XElement? localeElement, XNamespace lan)
    {
        var charCode = localeElement?
            .Descendants(lan + "MD_CharacterSetCode")
            .FirstOrDefault();

        return (string?)charCode?.Attribute("codeListValue");
    }

    private static bool ParseBool(XElement parent, string localName, XNamespace xc)
    {
        var value = (string?)parent.Element(xc + localName);
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static int? ParseInt(XElement parent, string localName, XNamespace xc)
    {
        var value = (string?)parent.Element(xc + localName);
        return int.TryParse(value, CultureInfo.InvariantCulture, out var i) ? i : null;
    }

    /// <summary>
    /// Parses the <c>digitalSignatureReference</c> element value into a
    /// <see cref="DigitalSignatureAlgorithm"/> enum.
    /// </summary>
    private static DigitalSignatureAlgorithm ParseSignatureAlgorithm(XElement parent, XNamespace xc)
    {
        var value = (string?)parent.Element(xc + "digitalSignatureReference");
        return value?.Trim().ToUpperInvariant() switch
        {
            "DSA" => DigitalSignatureAlgorithm.DSA,
            "ECDSA" => DigitalSignatureAlgorithm.ECDSA,
            "ECDSA-384-SHA2" => DigitalSignatureAlgorithm.ECDSA384SHA2,
            _ => DigitalSignatureAlgorithm.Unknown,
        };
    }

    /// <summary>
    /// Parses every digital signature wrapper on a discovery metadata record.
    /// </summary>
    /// <remarks>
    /// S-100 Edition 5.2.1 Part 15 §15-8.8 and §15-8.11.3 through
    /// §15-8.11.6.
    /// </remarks>
    private static IReadOnlyList<DigitalSignatureValue> ReadDigitalSignatures(
        XElement parent,
        XNamespace xc)
    {
        // Some producers (e.g. PRIMAR's 2025 S-100 5.2 exchange sets) omit
        // dataStatus on S100_SE_SignatureOnData. When the record declares the
        // resource neither protected nor compressed, the only representation a
        // signature can cover is the plain one, so it is inferred; otherwise
        // the status is left unknown for the verifier to report.
        var inferredDataStatus =
            !ParseBool(parent, "dataProtection", xc) && !ParseBool(parent, "compressionFlag", xc)
                ? SignatureDataStatus.Unencrypted
                : (SignatureDataStatus?)null;

        var signatures = new List<DigitalSignatureValue>();
        foreach (var wrapper in parent.Elements(xc + "digitalSignatureValue"))
        {
            var signatureElements = wrapper.Elements().ToList();
            if (signatureElements.Count != 1)
            {
                throw new XmlException(
                    "A digitalSignatureValue element must contain exactly one signature element.");
            }

            var signatureElement = signatureElements[0];
            if (!IsSecurityNamespace(signatureElement.Name.Namespace))
            {
                throw new XmlException(
                    $"Unexpected digital signature namespace '{signatureElement.Name.NamespaceName}'.");
            }

            signatures.Add(ReadDigitalSignature(signatureElement, inferredDataStatus));
        }

        return signatures;
    }

    private static DigitalSignatureValue ReadDigitalSignature(
        XElement element,
        SignatureDataStatus? inferredDataStatus)
    {
        var typeName = SignatureTypeName(element);
        var kind = typeName switch
        {
            "S100_SE_DigitalSignature" => DigitalSignatureKind.Legacy,
            "S100_SE_SignatureOnData" => DigitalSignatureKind.SignatureOnData,
            "S100_SE_SignatureOnSignature" => DigitalSignatureKind.SignatureOnSignature,
            _ => throw new XmlException(
                $"Unsupported digital signature element '{typeName}'."),
        };
        ValidateSignatureAttributes(element, typeName, kind);

        SignatureDataStatus? dataStatus = kind == DigitalSignatureKind.SignatureOnData
            ? element.Attribute("dataStatus") is null
                ? inferredDataStatus
                : ParseDataStatus(RequiredAttribute(element, "dataStatus"))
            : null;
        var signatureRef = kind == DigitalSignatureKind.SignatureOnSignature
            ? RequiredAttribute(element, "signatureRef")
            : null;

        return new DigitalSignatureValue
        {
            Kind = kind,
            Id = RequiredAttribute(element, "id"),
            CertificateRef = RequiredAttribute(element, "certificateRef"),
            Value = ParseSignatureValue(element),
            DataStatus = dataStatus,
            SignatureRef = signatureRef,
        };
    }

    /// <summary>
    /// The signature's type name: the security-namespace type an
    /// <c>xsi:type</c> attribute names, otherwise the element's own name.
    /// </summary>
    /// <remarks>
    /// Some producers (e.g. AMSA's SECOM service) write the base element with
    /// a derived type, <c>&lt;S100_SE_DigitalSignature
    /// xsi:type="S100_SE_SignatureOnData"&gt;</c>, as XML Schema allows.
    /// </remarks>
    private static string SignatureTypeName(XElement element)
    {
        if ((string?)element.Attribute(Xsi + "type") is not { } qualified)
            return element.Name.LocalName;

        var colon = qualified.IndexOf(':', StringComparison.Ordinal);
        var prefix = colon < 0 ? string.Empty : qualified[..colon];
        var localName = qualified[(colon + 1)..].Trim();
        var typeNamespace = element.GetNamespaceOfPrefix(prefix) ?? (colon < 0 ? element.GetDefaultNamespace() : null);
        if (typeNamespace is null || !IsSecurityNamespace(typeNamespace))
        {
            throw new XmlException(
                $"Digital signature '{element.Name.LocalName}' declares an unsupported type '{qualified}'.");
        }

        return localName;
    }

    private static void ValidateSignatureAttributes(
        XElement element,
        string typeName,
        DigitalSignatureKind kind)
    {
        if (kind != DigitalSignatureKind.SignatureOnData &&
            element.Attribute("dataStatus") is not null)
        {
            throw new XmlException(
                $"Digital signature '{typeName}' cannot declare dataStatus.");
        }

        if (kind != DigitalSignatureKind.SignatureOnSignature &&
            element.Attribute("signatureRef") is not null)
        {
            throw new XmlException(
                $"Digital signature '{typeName}' cannot declare signatureRef.");
        }
    }

    private static SignatureDataStatus ParseDataStatus(string value) =>
        value switch
        {
            "unencrypted" => SignatureDataStatus.Unencrypted,
            "compressed" => SignatureDataStatus.Compressed,
            "encrypted" => SignatureDataStatus.Encrypted,
            _ => throw new XmlException($"Unsupported signature dataStatus '{value}'."),
        };

    private static string RequiredAttribute(XElement element, string localName)
    {
        var value = ((string?)element.Attribute(localName))?.Trim();
        return !string.IsNullOrEmpty(value)
            ? value
            : throw new XmlException(
                $"Digital signature '{element.Name.LocalName}' is missing required attribute '{localName}'.");
    }

    private static byte[] ParseSignatureValue(XElement element)
    {
        var value = element.Value.Trim();
        if (value.Length == 0)
        {
            throw new XmlException(
                $"Digital signature '{element.Name.LocalName}' has an empty value.");
        }

        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException ex)
        {
            throw new XmlException(
                $"Digital signature '{element.Name.LocalName}' is not valid base64.", ex);
        }
    }

    /// <summary>
    /// Discovers an S-100 cryptographic hash MRN
    /// (<c>urn:mrn:iho:s100:hash:&lt;algorithm&gt;:&lt;hex&gt;</c>) declared
    /// within a discovery-metadata element. The specification defines the MRN
    /// namespace but not a fixed catalogue slot, so this scans the element's
    /// descendant values best-effort and returns the first that parses.
    /// </summary>
    /// <remarks>S-100 Edition 5.2.1 Part 15 §15-8.10, Table 15-12.</remarks>
    private static CryptographicHash? ReadExpectedHash(XElement element)
    {
        // A supportedResource identifies another file by its hash (S-100 Part 17
        // §17-4.3, Table 17-1), so it isn't the hash of this one.
        var elements = element.Elements()
            .Where(e => e.Name.LocalName != "supportedResource")
            .SelectMany(e => e.DescendantsAndSelf())
            .ToList();
        foreach (var node in elements.Nodes().OfType<XText>())
        {
            if (CryptographicHash.TryParse(node.Value, out var hash))
                return hash;
        }

        foreach (var attribute in elements.Attributes())
        {
            if (CryptographicHash.TryParse(attribute.Value, out var hash))
                return hash;
        }

        return null;
    }

    /// <summary>
    /// Parses the <c>certificates</c> block containing the scheme administrator
    /// identifier and embedded X.509 certificates.
    /// </summary>
    /// <remarks>S-100 Edition 5.2.1 Part 15 §15-5.</remarks>
    private static CertificateBlock? ReadCertificateBlock(XElement? element)
    {
        if (element is null) return null;

        var saId = (string?)element
            .Elements()
            .FirstOrDefault(child =>
                child.Name.LocalName == "schemeAdministrator" &&
                IsSecurityNamespace(child.Name.Namespace))?
            .Attribute("id");

        var certs = element
            .Elements()
            .Where(child =>
                child.Name.LocalName == "certificate" &&
                IsSecurityNamespace(child.Name.Namespace))
            .Select(c =>
            {
                var id = (string?)c.Attribute("id");
                var issuer = (string?)c.Attribute("issuer");
                var base64 = c.Value.Trim();

                if (id is null || base64.Length == 0)
                    return null;

                return new CertificateEntry
                {
                    Id = id,
                    Issuer = issuer,
                    Value = Convert.FromBase64String(base64),
                };
            })
            .Where(c => c is not null)
            .Cast<CertificateEntry>()
            .ToList();

        return new CertificateBlock
        {
            SchemeAdministratorId = saId,
            Certificates = certs,
        };
    }

    private static bool IsSecurityNamespace(XNamespace xmlNamespace) =>
        S100SecurityNamespaces.Contains(xmlNamespace.NamespaceName);
}
