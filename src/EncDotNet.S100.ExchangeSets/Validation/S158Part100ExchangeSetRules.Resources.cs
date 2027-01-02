using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// S-100 Part 17 §17-4.3: support files, and the names of datasets and support
// files.
public static partial class S158Part100ExchangeSetRules
{
    // S100_SupportFileFormat (S-100 Part 17 §17-4.5).
    private static readonly string[] SupportFileFormats =
        ["TXT_UTF-8", "JPEG2000", "HTML", "XML", "XSLT", "VIDEO", "TIFF", "PDF/AorUA", "LUA", "other"];

    private sealed record NamingRule(string Clause, Regex Dataset, Regex? SupportFile);

    // The file names of the products whose specification sets them. A support
    // file's extension isn't tested: S-158:101 101_0022 checks S-101 pictures.
    private static readonly Dictionary<string, NamingRule> NamingRules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["S-101"] = new("S-101 §11.3.2, §11.4.3", Name(@"101[A-Z0-9]{4}[A-Z0-9_]{1,10}\.[0-9]{3}"), Name(@"101[A-Z0-9]{4}[A-Z0-9_]{1,10}\.[A-Za-z0-9]+")),
        ["S-102"] = new("S-102 §11.2.3", Name(@"102[A-Z0-9]{4}[A-Z0-9_]{0,12}\.[Hh]5"), null),
        ["S-104"] = new("S-104 §11.2.3, §11.2.5", Name(@"(?=.{1,64}\z)104[A-Z0-9]{4}[A-Za-z0-9_-]*\.([Hh]5|HDF5|hdf5)"), Name(@"(?=.{1,64}\z)104[A-Z0-9]{4}[A-Za-z0-9_-]*\.[A-Za-z0-9]+")),
        ["S-111"] = new("S-111 §11.2.3, §11.2.5", Name(@"(?=.{1,64}\z)111[A-Z0-9]{4}[A-Za-z0-9_-]*\.([Hh]5|HDF5|hdf5)"), Name(@"(?=.{1,64}\z)111[A-Z0-9]{4}[A-Za-z0-9_-]*\.[A-Za-z0-9]+")),
        ["S-124"] = new("S-124 §9.7", Name(@"124[A-Z0-9]{4}[A-Za-z0-9_-]+\.(GML|gml)"), null),
        ["S-128"] = new("S-128 §11.2.2, §11.2.3, §11.3.1", Name(@"128[A-Z0-9]{4}[A-Z0-9_]{1,14}(_[0-9]{3})?\.(GML|gml)"), Name(@"128[A-Z0-9]{4}[A-Z0-9_]{1,14}\.[A-Za-z0-9]+")),
        ["S-129"] = new("S-129 §18.2.3", Name(@"129[A-Z0-9]{4}[A-Z0-9_]{0,8}\.(GML|gml)"), null),
    };

    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> ResourceRules() =>
    [
        CheckRecords("100_0278", "Support file formats are S-100 formats",
            (_, record) => record.Kind == ExchangeSetRecordKind.SupportFile && record.Text("dataType") is { } format && !SupportFileFormats.Contains(format, StringComparer.Ordinal)
                ? (ValidationMessage)$"{record.Label} has the dataType '{format}', which isn't an S-100 support file format."
                : null),

        CheckRecords("100_0279", "Support files support a dataset", UnreferencedProblem),

        CheckRecords("100_0280", "Support files are in a product's SUPPORT_FILES folder",
            (_, record) => record.Kind == ExchangeSetRecordKind.SupportFile && !record.IsIsoMetadata && !record.IsDeletion && record.Path.Length > 0
                && !(record.Folders is [var product, SupportFolder, ..] && ProductFolder().IsMatch(product))
                    ? (ValidationMessage)$"{record.Label} isn't in a product's {SupportFolder} folder."
                    : null),

        Check("100_0283", "Base dataset file names are unique",
            (view, rule) => view.Datasets
                .Where(r => r.Path.Length > 0 && !r.IsWithdrawal && !r.IsUpdate)
                .GroupBy(r => r.FileName, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => rule.On(g.First(), $"{g.Count()} base datasets are named {g.Key}: {string.Join(", ", g.Select(r => r.Path).Take(3))}."))),

        // A product with its own naming rule is 100_0303.
        CheckRecords("100_0284", "Dataset file names follow the S-100 naming convention",
            (_, record) => IsNamedDataset(record) && !HasNamingRule(record.ProductIdentifier) && !FollowsConvention(record)
                ? (ValidationMessage)$"{record.Label} isn't named with its product code, a four-character producer code and a unique code (S-100 Part 17 §17-4.3)."
                : null),

        CheckRecords("100_0286", "Support files belong to one product", SharedResourceProblem),

        CheckRecords("100_0301", "Support files are where the catalogue says",
            (_, record) => record.Kind == ExchangeSetRecordKind.SupportFile && record.IsMissing
                ? (ValidationMessage)$"{record.Label} isn't in the exchange set."
                : null),

        CheckRecords("100_0303", "Dataset file names follow their product specification",
            (_, record) => IsNamedDataset(record) && record.ProductIdentifier is { } product && NamingRules.TryGetValue(product, out var naming) && !naming.Dataset.IsMatch(record.FileName)
                ? (ValidationMessage)$"{record.Label} isn't named as {naming.Clause} requires."
                : null),

        // ISO metadata files have their own name (100_0273).
        CheckRecords("100_0304", "Support file names follow their product specification",
            (view, record) => record.Kind == ExchangeSetRecordKind.SupportFile && record.Path.Length > 0 && !record.IsIsoMetadata && !record.IsDeletion
                && SupportFileProduct(view, record) is { } product && NamingRules.TryGetValue(product, out var naming)
                && naming.SupportFile is { } pattern && !pattern.IsMatch(record.FileName)
                    ? (ValidationMessage)$"{record.Label} isn't named as {naming.Clause} requires."
                    : null),
    ];

    private static Regex Name(string pattern) => new($@"\A(?:{pattern})\z", RegexOptions.CultureInvariant);

    private static bool HasNamingRule(string? product) => product is not null && NamingRules.ContainsKey(product);

    // A withdrawal repeats the name of a dataset issued before.
    private static bool IsNamedDataset(ExchangeSetRecord record)
        => record.Kind == ExchangeSetRecordKind.Dataset && record.Path.Length > 0 && !record.IsWithdrawal;

    // XXXYYYYØØØ.EXT (§17-4.3): product code, producer code, unique code.
    private static bool FollowsConvention(ExchangeSetRecord record)
        => Convention().Match(record.FileName) is { Success: true } match
            && (record.ProductIdentifier is not { } product || !ProductFolder().IsMatch(product) || product == "S-" + match.Groups[1].Value);

    // Only when every dataset was read: an encrypted one may refer to the file.
    private static ValidationMessage? UnreferencedProblem(ExchangeSetValidationView view, ExchangeSetRecord record)
        => record.Kind == ExchangeSetRecordKind.SupportFile
            && string.Equals(record.Text("resourcePurpose"), "supportFile", StringComparison.OrdinalIgnoreCase)
            && !record.IsDeletion
            && record.SupportedResources.Count == 0
            && view.Datasets.All(d => d.IsWithdrawal || view.FactsFor(d) is not null)
            && !view.Options.DatasetFacts.Values.Any(f => f.FileReferences.Any(r => string.Equals(FileNameOf(r), record.FileName, StringComparison.OrdinalIgnoreCase)))
                ? (ValidationMessage)$"{record.Label} names no supportedResource, and no dataset in the exchange set refers to it."
                : null;

    internal static ValidationMessage? SharedResourceProblem(ExchangeSetValidationView view, ExchangeSetRecord record)
    {
        if (record.Kind != ExchangeSetRecordKind.SupportFile || record.IsDeletion) return null;
        var products = record.SupportedResources
            .SelectMany(r => ResolveResource(view, r))
            .Select(r => r.ProductIdentifier)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (products.Count > 1)
            return $"{record.Label} supports files of more than one product: {string.Join(", ", products)}.";
        return products is [var product] && record.Folders is [var folder, ..] && ProductFolder().IsMatch(folder)
            && !string.Equals(folder, product, StringComparison.OrdinalIgnoreCase)
                ? (ValidationMessage)$"{record.Label} is in the {folder} folder but supports a file of {product}."
                : null;
    }

    /// <summary>The product a support file belongs to: its folder's, or that of the files it supports.</summary>
    internal static string? SupportFileProduct(ExchangeSetValidationView view, ExchangeSetRecord record)
        => record.Folders is [var folder, ..] && ProductFolder().IsMatch(folder)
            ? folder
            : record.SupportedResources.SelectMany(r => ResolveResource(view, r)).Select(r => r.ProductIdentifier).FirstOrDefault(p => p is not null);

    [GeneratedRegex(@"\AS-[0-9]{3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProductFolder();

    [GeneratedRegex(@"\A([0-9]{3})[A-Za-z0-9]{4}[A-Za-z0-9_-]+\.[A-Za-z0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Convention();
}
