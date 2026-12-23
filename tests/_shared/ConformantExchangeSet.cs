using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.Testing;

/// <summary>
/// A synthetic S-100 Ed 5.2 exchange set that conforms to S-100 Part 17 and is
/// signed (Part 15) by a throwaway Scheme Administrator: an S-101 base dataset
/// and its update, an S-102 dataset, a support file of the first, the ISO
/// metadata of the last, and an S-101 feature catalogue. The files hold
/// placeholder text. A test changes <see cref="Catalogue"/> or
/// <see cref="Files"/>, then calls <see cref="Seal"/>.
/// </summary>
internal sealed class ConformantExchangeSet
{
    public const string Base = "S-101/DATASET_FILES/101ZZ00TEST1.000";
    public const string Update = "S-101/DATASET_FILES/101ZZ00TEST1.001";
    public const string Grid = "S-102/DATASET_FILES/102ZZ00TEST2.h5";
    public const string Note = "S-101/SUPPORT_FILES/101ZZ00NOTE1.TXT";
    public const string Metadata = "S-102/SUPPORT_FILES/MD_102ZZ00TEST2.XML";
    public const string FeatureCatalogue = "S-101/CATALOGUES/101_FC.XML";

    public static readonly XNamespace Xc = "http://www.iho.int/s100/xc/5.2";
    public static readonly XNamespace Se = "http://www.iho.int/s100/se/5.2";
    private static readonly XNamespace Cit = "http://standards.iso.org/iso/19115/-3/cit/2.0";
    private static readonly XNamespace Gco = "http://standards.iso.org/iso/19115/-3/gco/1.0";
    private static readonly XNamespace Gex = "http://standards.iso.org/iso/19115/-3/gex/1.0";
    private static readonly XNamespace Lan = "http://standards.iso.org/iso/19115/-3/lan/1.0";
    private static readonly XNamespace Mmi = "http://standards.iso.org/iso/19115/-3/mmi/1.0";
    private static readonly XNamespace Gml = "http://www.opengis.net/gml/3.2";

    private readonly TestSigningScheme _scheme;
    private int _signatures;

    /// <param name="scheme">Who signs it; <see cref="TestSigningScheme.Shared"/> by default. It isn't disposed.</param>
    public ConformantExchangeSet(TestSigningScheme? scheme = null)
    {
        _scheme = scheme ?? TestSigningScheme.Shared;
        foreach (var path in new[] { Base, Update, Grid, Note, Metadata, FeatureCatalogue })
            Files[path] = Encoding.UTF8.GetBytes("placeholder for " + path);

        Catalogue = new XElement(Xc + "S100_ExchangeCatalogue",
            new XAttribute(XNamespace.Xmlns + "S100XC", Xc), new XAttribute(XNamespace.Xmlns + "S100SE", Se),
            new XElement(Xc + "identifier", E("identifier", "ZZ00_TEST"), E("dateTime", "2026-12-01T00:00:00Z")),
            new XElement(Xc + "contact", new XElement(Xc + "organization", Text("Synthetic Hydrographic Office (fictitious)"))),
            new XElement(Xc + "defaultLocale", Locale("en")),
            new XElement(Xc + "certificates",
                new XElement(Se + "schemeAdministrator", new XAttribute("id", "TEST-SA")),
                new XElement(Se + "certificate", new XAttribute("id", "TEST-DS"), new XAttribute("issuer", "TEST-SA"), Convert.ToBase64String(_scheme.DataServer.RawData))),
            new XElement(Xc + "datasetDiscoveryMetadata",
                Dataset(Base, "S-101", "newDataset", 1, 0, "2026-11-01", "ISO/IEC 8211"),
                Dataset(Update, "S-101", "update", 1, 1, "2026-11-15", "ISO/IEC 8211"),
                Dataset(Grid, "S-102", "newDataset", 1, 0, "2026-11-01", "HDF5")),
            new XElement(Xc + "catalogueDiscoveryMetadata",
                new XElement(Xc + "S100_CatalogueDiscoveryMetadata",
                    E("fileName", FeatureCatalogue), E("purpose", "newEdition"), E("editionNumber", "1"), E("scope", "featureCatalogue"),
                    E("versionNumber", "2.0.0"), E("issueDate", "2026-11-01"), Product("S-101"),
                    Signature(FeatureCatalogue), E("compressionFlag", "false"))),
            new XElement(Xc + "supportFileDiscoveryMetadata",
                SupportFile(Note, "TXT_UTF-8", "supportFile", Base), SupportFile(Metadata, "XML", "ISOMetadata", Grid)));
    }

    /// <summary>The catalogue's root element.</summary>
    public XElement Catalogue { get; }

    /// <summary>The files, by path. <see cref="Seal"/> adds the catalogue and its signature.</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>The discovery metadata of the file at <paramref name="path"/>.</summary>
    public XElement Record(string path) => Catalogue.Descendants(Xc + "fileName").First(e => e.Value == path).Parent
        ?? throw new InvalidOperationException($"No record for {path}.");

    /// <summary>Adds a dataset record like the others, with a signed placeholder file.</summary>
    public XElement AddDataset(string path, string product, string purpose, int edition, int update, string issueDate)
    {
        Files.TryAdd(path, Encoding.UTF8.GetBytes("placeholder for " + path));
        var record = Dataset(path, product, purpose, edition, update, issueDate, "HDF5");
        Record(Base).Parent?.Add(record);
        return record;
    }

    /// <summary>Moves a file and its record.</summary>
    public void Move(string from, string to)
    {
        Record(from).Element(Xc + "fileName")?.SetValue(to);
        if (Files.Remove(from, out var content)) Files[to] = content;
    }

    /// <summary>Signs the catalogue and adds it and <c>CATALOG.SIGN</c> to <see cref="Files"/>.</summary>
    public void Seal(string catalogueName = "CATALOG.XML")
    {
        Files[catalogueName] = Encoding.UTF8.GetBytes(Catalogue.ToString());
        using var signature = new MemoryStream();
        StandaloneDigitalSignatureWriter.Write(_scheme.Signer.SignStandalone(Files[catalogueName], catalogueName, "catalogue"), signature);
        Files["CATALOG.SIGN"] = signature.ToArray();
    }

    public static XElement E(string name, string value) => new(Xc + name, value);

    /// <summary>The maintenance frequency of a dataset, as an <c>xs:duration</c>.</summary>
    public static XElement Maintenance(string duration) => new(Xc + "resourceMaintenance",
        new XElement(Mmi + "MD_MaintenanceInformation",
            new XElement(Mmi + "userDefinedMaintenanceFrequency", new XElement(Gco + "TM_PeriodDuration", duration))));

    /// <summary>A locale with an id and a language.</summary>
    public static XElement Locale(string id, string language = "eng") => new(Lan + "PT_Locale", new XAttribute("id", id),
        new XElement(Lan + "language", new XElement(Lan + "LanguageCode", new XAttribute("codeListValue", language), language)));

    /// <summary>A responsible individual, with the given child elements of <c>CI_Individual</c>.</summary>
    public static XElement Individual(params string[] children) => new(Cit + "CI_Responsibility",
        new XElement(Cit + "party", new XElement(Cit + "CI_Individual", children.Select(c => c == "contactInfo" ? Contact() : new XElement(Cit + c, Text("Test"))))));

    private XElement Dataset(string path, string product, string purpose, int edition, int update, string issueDate, string encoding) =>
        new(Xc + "S100_DatasetDiscoveryMetadata",
            E("fileName", path), E("compressionFlag", "false"), E("dataProtection", "false"), Signature(path),
            E("copyright", "false"), E("purpose", purpose), E("notForNavigation", "true"), E("editionNumber", $"{edition}"),
            E("updateNumber", $"{update}"), E("issueDate", issueDate),
            new XElement(Xc + "boundingBox", Bound("westBoundLongitude", "1"), Bound("eastBoundLongitude", "2"), Bound("southBoundLatitude", "50"), Bound("northBoundLatitude", "51")),
            Product(product),
            new XElement(Xc + "producingAgency", new XElement(Cit + "CI_Responsibility", new XElement(Cit + "party",
                new XElement(Cit + "CI_Organisation", new XElement(Cit + "name", Text("Synthetic Hydrographic Office (fictitious)")), Contact())))),
            E("encodingFormat", encoding),
            new XElement(Xc + "dataCoverage", new XElement(Xc + "boundingPolygon", new XElement(Gex + "polygon",
                new XElement(Gml + "Polygon", new XAttribute(Gml + "id", $"P{++_signatures}"), new XAttribute("srsName", "http://www.opengis.net/def/crs/EPSG/0/4326"),
                    new XElement(Gml + "exterior", new XElement(Gml + "LinearRing", new XElement(Gml + "posList", "50 1 50 2 51 2 51 1 50 1"))))))));

    private XElement SupportFile(string path, string dataType, string purpose, string supports) =>
        new(Xc + "S100_SupportFileDiscoveryMetadata",
            E("fileName", path), E("revisionStatus", "new"), E("editionNumber", "1"), E("issueDate", "2026-11-01"), E("dataType", dataType),
            E("compressionFlag", "false"), Signature(path), E("supportedResource", supports), E("resourcePurpose", purpose));

    private object[] Signature(string path)
    {
        var signature = _scheme.Signer.SignData(Files[path], $"sig-{++_signatures}");
        return
        [
            E("digitalSignatureReference", "ECDSA-384-SHA2"),
            new XElement(Xc + "digitalSignatureValue", new XElement(Se + "S100_SE_SignatureOnData",
                new XAttribute("id", signature.Id), new XAttribute("certificateRef", signature.CertificateRef), new XAttribute("dataStatus", "unencrypted"),
                Convert.ToBase64String(signature.Value))),
        ];
    }

    private static XElement Product(string product) => new(Xc + "productSpecification",
        E("version", "3.0.0"), E("productIdentifier", product), E("number", product[2..]));

    private static XElement Contact() => new(Cit + "contactInfo", new XElement(Cit + "CI_Contact", new XElement(Cit + "contactInstructions", Text("Fictitious"))));

    private static XElement Bound(string name, string value) => new(Gex + name, new XElement(Gco + "Decimal", value));

    private static XElement Text(string value) => new(Gco + "CharacterString", value);
}

/// <summary>
/// A throwaway Scheme Administrator and the data server it issued a
/// certificate to. Making one is slow on macOS, so tests that don't change the
/// certificates use <see cref="Shared"/>.
/// </summary>
internal sealed class TestSigningScheme : IDisposable
{
    private static readonly Lazy<TestSigningScheme> LazyShared = new(() => new TestSigningScheme());

    private readonly ECDsa _serverKey;

    /// <param name="validFromDays">The first day of the data server certificate's validity, from today.</param>
    /// <param name="validToDays">The last day of its validity, from today.</param>
    /// <param name="subject">The subject of the data server certificate, with a producer code and a role by default.</param>
    public TestSigningScheme(
        int validFromDays = -1, int validToDays = 30, string subject = "CN=urn:mrn:iho:ZZ00:00000, O=TEST ONLY Data Server, S=DATA_PRODUCER, C=ZZ")
    {
        var now = DateTimeOffset.UtcNow;
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var rootRequest = new CertificateRequest("CN=TEST ONLY Scheme Administrator", rootKey, HashAlgorithmName.SHA384);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        Root = rootRequest.CreateSelfSigned(now.AddDays(-100), now.AddYears(1));

        // The signer takes the key itself: a certificate with a private key
        // goes through the keychain on macOS, about 0.1 s a signature.
        _serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var serverRequest = new CertificateRequest(subject, _serverKey, HashAlgorithmName.SHA384);
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        DataServer = serverRequest.Create(Root, now.AddDays(validFromDays), now.AddDays(validToDays), RandomNumberGenerator.GetBytes(8));
        Signer = new Part15Signer(DataServer, _serverKey, "TEST-DS", "TEST-SA");
    }

    /// <summary>The scheme most tests sign with. It lives as long as the test process.</summary>
    public static TestSigningScheme Shared => LazyShared.Value;

    /// <summary>The Scheme Administrator's certificate.</summary>
    public X509Certificate2 Root { get; }

    /// <summary>The data server's certificate, which signs every file.</summary>
    public X509Certificate2 DataServer { get; }

    /// <summary>Signs as the data server.</summary>
    public Part15Signer Signer { get; }

    public void Dispose()
    {
        Signer.Dispose();
        _serverKey.Dispose();
        DataServer.Dispose();
        Root.Dispose();
    }
}
