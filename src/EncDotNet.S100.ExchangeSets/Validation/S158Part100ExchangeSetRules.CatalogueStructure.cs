using System.Globalization;
using System.Xml.Linq;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// Check 100_0300: the catalogue against the tables of S-100 Part 17 §17-4.5.
//
// The exchange catalogue schema isn't bundled, so this reads what the tables
// say: which elements a record must have, which it may have, which may repeat,
// and the values of the enumerated, Boolean, integer and date elements. It
// doesn't check the order of elements, or the ISO 19115-3 and GML content that
// other checks here cover.
public static partial class S158Part100ExchangeSetRules
{
    private const string CatalogueNamespacePrefix = "http://www.iho.int/s100/xc/";

    private enum ValueType
    {
        Any,
        Boolean,
        Integer,
        PositiveInteger,
        Date,
        Time,
        Instant,
        Enumeration,
    }

    private sealed record ElementRule(string Name, bool Required = false, bool Repeats = false, ValueType Type = ValueType.Any, params string[] Values);

    private static readonly string[] Purposes = ["newDataset", "newEdition", "update", "reissue", "cancellation", "delta"];

    // Elements another check reports when they're missing or wrong:
    // digitalSignatureReference (100_0261), digitalSignatureValue (100_0275),
    // protectionScheme (100_0313) and dataType's value (100_0278).
    private static readonly ElementRule[] DatasetElements =
    [
        new("fileName", Required: true),
        new("description"),
        new("datasetID"),
        new("compressionFlag", Required: true, Type: ValueType.Boolean),
        new("dataProtection", Required: true, Type: ValueType.Boolean),
        new("protectionScheme"),
        new("digitalSignatureReference"),
        new("digitalSignatureValue", Repeats: true),
        new("copyright", Required: true, Type: ValueType.Boolean),
        new("classification"),
        new("purpose", Type: ValueType.Enumeration, Values: Purposes),
        new("notForNavigation", Required: true, Type: ValueType.Boolean),
        new("specificUsage"),
        // Ed 5.2.0 gives a file-based cancellation edition 0; Ed 5.2.1 doesn't.
        new("editionNumber", Type: ValueType.Integer),
        new("updateNumber", Type: ValueType.Integer),
        new("updateApplicationDate", Type: ValueType.Date),
        new("referenceID"),
        new("issueDate", Required: true, Type: ValueType.Date),
        new("issueTime", Type: ValueType.Time),
        new("boundingBox"),
        new("temporalExtent"),
        new("productSpecification", Required: true),
        new("producingAgency", Required: true),
        new("producerCode"),
        new("encodingFormat", Required: true, Type: ValueType.Enumeration, Values: ["ISO/IEC 8211", "GML", "HDF5", "undefined"]),
        new("dataCoverage", Repeats: true),
        new("comment"),
        new("defaultLocale"),
        new("otherLocale", Repeats: true),
        new("metadataPointOfContact"),
        new("metadataDateStamp", Type: ValueType.Date),
        new("replacedData", Type: ValueType.Boolean),
        new("dataReplacement", Repeats: true),
        new("navigationPurpose", Repeats: true, Type: ValueType.Enumeration, Values: ["port", "transit", "overview"]),
        new("resourceMaintenance"),
    ];

    private static readonly ElementRule[] SupportFileElements =
    [
        new("fileName", Required: true),
        new("revisionStatus", Required: true, Type: ValueType.Enumeration, Values: ["new", "replacement", "deletion"]),
        new("editionNumber", Required: true, Type: ValueType.PositiveInteger),
        new("issueDate", Type: ValueType.Date),
        new("supportFileSpecification"),
        new("dataType", Required: true),
        new("otherDataTypeDescription"),
        new("comment"),
        new("compressionFlag", Required: true, Type: ValueType.Boolean),
        new("digitalSignatureReference"),
        new("digitalSignatureValue", Repeats: true),
        new("defaultLocale"),
        new("supportedResource", Repeats: true),
        new("resourcePurpose", Type: ValueType.Enumeration, Values: ["supportFile", "ISOMetadata", "languagePack", "GMLSchema", "other"]),
    ];

    private static readonly ElementRule[] CatalogueElements =
    [
        new("fileName", Required: true),
        new("purpose", Type: ValueType.Enumeration, Values: ["newEdition", "cancellation"]),
        new("editionNumber", Required: true, Type: ValueType.PositiveInteger),
        new("scope", Required: true, Type: ValueType.Enumeration, Values: ["featureCatalogue", "portrayalCatalogue", "interoperabilityCatalogue"]),
        new("versionNumber", Required: true),
        new("issueDate", Required: true, Type: ValueType.Date),
        new("productSpecification", Required: true),
        new("digitalSignatureReference"),
        new("digitalSignatureValue", Repeats: true),
        new("compressionFlag", Required: true, Type: ValueType.Boolean),
        new("defaultLocale"),
        new("otherLocale", Repeats: true),
    ];

    private static readonly ElementRule[] ProductSpecificationElements =
    [
        new("name"),
        new("version"),
        new("date", Type: ValueType.Date),
        new("productIdentifier", Required: true),
        new("number", Required: true, Type: ValueType.Integer),
        new("compliancyCategory", Type: ValueType.Enumeration, Values: ["category1", "category2", "category3", "category4"]),
    ];

    private static readonly ElementRule[] DataCoverageElements =
    [
        new("boundingPolygon", Required: true),
        new("temporalExtent"),
        new("optimumDisplayScale", Type: ValueType.PositiveInteger),
        new("maximumDisplayScale", Type: ValueType.PositiveInteger),
        new("minimumDisplayScale", Type: ValueType.PositiveInteger),
        new("approximateGridResolution", Repeats: true),
    ];

    private static readonly ElementRule[] TemporalExtentElements =
    [
        new("timeInstantBegin", Type: ValueType.Instant),
        new("timeInstantEnd", Type: ValueType.Instant),
    ];

    private static readonly ElementRule[] IdentifierElements =
    [
        new("identifier", Required: true),
        new("dateTime", Required: true, Type: ValueType.Instant),
    ];

    private static readonly ElementRule[] RootElements =
    [
        new("identifier"),
        new("contact"),
        new("productSpecification", Repeats: true),
        new("defaultLocale"),
        new("otherLocale", Repeats: true),
        new("exchangeCatalogueDescription"),
        new("exchangeCatalogueComment"),
        new("certificates", Repeats: true),
        new("dataServerIdentifier"),
        new("datasetDiscoveryMetadata"),
        new("catalogueDiscoveryMetadata"),
        new("supportFileDiscoveryMetadata", Repeats: true),
    ];

    private static IEnumerable<ValidationFinding> CatalogueStructureFindings(ExchangeSetValidationView view, Rule rule)
    {
        if (view.Root is not { } root)
        {
            yield return rule.On(view, $"The exchange catalogue isn't well-formed XML: {view.ReadError}");
            yield break;
        }

        var found = false;
        var problems = new List<ValidationMessage>();
        if (root.Name.LocalName != "S100_ExchangeCatalogue"
            || !root.Name.NamespaceName.StartsWith(CatalogueNamespacePrefix, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"its root element is {root.Name.LocalName} in namespace '{root.Name.NamespaceName}', not S100_ExchangeCatalogue in an S-100 Edition 5 namespace");
        }
        else
        {
            Test(root, RootElements, string.Empty, problems);
        }

        TestChild(root, "identifier", IdentifierElements, problems);
        foreach (var product in root.Elements().Where(e => e.Name.LocalName == "productSpecification"))
            Test(product, ProductSpecificationElements, "productSpecification/", problems);
        if (ExchangeSetRecord.Child(root, "contact") is { } contact && ExchangeSetRecord.Child(contact, "organization") is null)
            problems.Add($"contact/organization is missing");
        if (problems.Count > 0)
        {
            found = true;
            yield return rule.On(view, $"The exchange catalogue doesn't conform to S-100 Part 17: {ValidationMessage.Join("; ", problems)}.");
        }

        foreach (var record in view.Records)
        {
            problems = [];
            Test(record.Element, record.Kind switch
            {
                ExchangeSetRecordKind.Dataset => DatasetElements,
                ExchangeSetRecordKind.SupportFile => SupportFileElements,
                _ => CatalogueElements,
            }, string.Empty, problems);
            TestChild(record.Element, "productSpecification", ProductSpecificationElements, problems);
            TestTemporalExtent(record.Element, string.Empty, problems);
            foreach (var coverage in record.Element.Elements().Where(e => e.Name.LocalName == "dataCoverage"))
            {
                Test(coverage, DataCoverageElements, "dataCoverage/", problems);
                TestTemporalExtent(coverage, "dataCoverage/", problems);
            }

            if (problems.Count == 0) continue;
            found = true;
            yield return rule.On(record, $"{record.Label}: its metadata doesn't conform to S-100 Part 17: {ValidationMessage.Join("; ", problems.Distinct())}.");
        }

        // What the reader refuses that nothing above explains. A signature
        // without an id is 100_0266.
        if (!found && view.ReadError is { } error
            && !view.Records.SelectMany(r => r.Signatures).Any(s => string.IsNullOrWhiteSpace((string?)s.Attribute("id"))))
        {
            yield return rule.On(view, $"The exchange catalogue can't be read: {error}");
        }
    }

    private static void TestTemporalExtent(XElement parent, string path, List<ValidationMessage> problems)
    {
        if (ExchangeSetRecord.Child(parent, "temporalExtent") is not { } extent) return;
        Test(extent, TemporalExtentElements, $"{path}temporalExtent/", problems);
        if (!extent.Elements().Any(e => e.Name.LocalName is "timeInstantBegin" or "timeInstantEnd"))
            problems.Add($"{path}temporalExtent has neither timeInstantBegin nor timeInstantEnd");
    }

    private static void TestChild(XElement parent, string name, ElementRule[] rules, List<ValidationMessage> problems)
    {
        if (ExchangeSetRecord.Child(parent, name) is { } child) Test(child, rules, name + "/", problems);
    }

    private static void Test(XElement element, ElementRule[] rules, string path, List<ValidationMessage> problems)
    {
        var children = element.Elements().GroupBy(e => e.Name.LocalName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (!children.TryGetValue(rule.Name, out var values))
            {
                if (rule.Required) problems.Add($"{path + rule.Name} is missing");
                continue;
            }

            if (values.Count > 1 && !rule.Repeats) problems.Add($"{path + rule.Name} is repeated");
            foreach (var value in values.Where(v => rule.Type != ValueType.Any || (rule.Required && !v.HasElements)))
            {
                var text = value.Value.Trim();
                if (!IsValid(text, rule)) problems.Add(text.Length == 0 ? (ValidationMessage)$"{path + rule.Name} is empty" : $"{path + rule.Name} has the value '{text}'");
            }
        }

        // The legacy layout puts the typed records directly under the root.
        problems.AddRange(children.Keys
            .Where(name => rules.All(r => r.Name != name) && !name.EndsWith("DiscoveryMetadata", StringComparison.Ordinal))
            .Select(name => (ValidationMessage)$"{path + name} isn't an S-100 element"));
    }

    private static bool IsValid(string text, ElementRule rule) => rule.Type switch
    {
        ValueType.Boolean => text is "true" or "false" or "1" or "0",
        ValueType.Integer => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _),
        ValueType.PositiveInteger => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0,
        ValueType.Date => ExchangeSetText.Date(text) is not null,
        ValueType.Time => ExchangeSetText.Time(text) is not null,
        ValueType.Instant => ExchangeSetText.Instant(text) is not null,
        ValueType.Enumeration => rule.Values.Contains(text, StringComparer.Ordinal),
        _ => text.Length > 0,
    };
}
