using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// S-100 Part 17 §17-4.2: the folders and names of an exchange set, and the
// structure of its catalogue.
public static partial class S158Part100ExchangeSetRules
{
    private const string DatasetFolder = "DATASET_FILES";
    private const string SupportFolder = "SUPPORT_FILES";
    private const string CatalogueFolder = "CATALOGUES";

    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> StructureRules() =>
    [
        Check("100_0268", "The exchange set has CATALOG.XML and CATALOG.SIGN",
            (view, rule) => view.HasCatalogueSignature
                ? []
                : [rule.On(view, $"The exchange set has no {CatalogueSignatureVerifier.SignatureFileName}, so its catalogue isn't signed.")]),

        Check("100_0269", "The exchange set is in an S100_ROOT folder", RootFolderFindings),

        Check("100_0270", "Each product's files are in a folder named after the product",
            (view, rule) => view.Records
                .Where(r => r.Kind != ExchangeSetRecordKind.SupportFile && !r.IsWithdrawal && r.Path.Length > 0 && r.ProductIdentifier is not null)
                .Where(r => !InProductFolder(r))
                .GroupBy(r => r.ProductIdentifier, StringComparer.Ordinal)
                .Select(g => rule.On(view, $"{Files(g.Count())} of {g.Key} aren't in the {g.Key} folder the exchange set must have, for example {g.First().Path}."))),

        // Support files outside SUPPORT_FILES are 100_0280 and 100_0272.
        Check("100_0271", "Datasets are in DATASET_FILES and catalogues in CATALOGUES",
            (view, rule) => view.Records
                .Where(r => r.Kind != ExchangeSetRecordKind.SupportFile && !r.IsWithdrawal && r.Path.Length > 0)
                .Where(r => !InComponentFolder(r, FolderOf(r.Kind)))
                .GroupBy(r => (r.Kind, Folder: string.Join('/', r.Folders)))
                .Select(g => rule.On(view,
                    g.Key.Folder.Length == 0
                        ? (ValidationMessage)$"{Files(g.Count())} in the exchange set's top folder must be in the product's {FolderOf(g.Key.Kind)} folder, for example {g.First().Path}."
                        : $"{Files(g.Count())} in {g.Key.Folder} must be in the product's {FolderOf(g.Key.Kind)} folder, for example {g.First().Path}."))),

        CheckRecords("100_0272", "ISO metadata files are in SUPPORT_FILES",
            (_, record) => IsPresentIsoMetadata(record) && !record.Folders.Contains(SupportFolder, StringComparer.Ordinal)
                ? (ValidationMessage)$"ISO metadata file {record.Path} isn't in a {SupportFolder} folder."
                : null),

        CheckRecords("100_0273", "ISO metadata files are named after their dataset", IsoMetadataNameProblem),

        Check("100_0274", "The catalogue is named CATALOG.XML",
            (view, rule) => view.CatalogueFileName == ExchangeSetRoot.CatalogueNames[0]
                ? []
                : [rule.On(view, $"The exchange catalogue is named {view.CatalogueFileName}; it must be {ExchangeSetRoot.CatalogueNames[0]}.")]),

        Check("100_0300", "The catalogue has the elements and values S-100 Part 17 requires", CatalogueStructureFindings),
    ];

    private static IEnumerable<ValidationFinding> RootFolderFindings(ExchangeSetValidationView view, Rule rule)
    {
        if (view.Options.RootFolderName is { } folder && folder != ExchangeSetRoot.FolderName)
        {
            yield return rule.On(view, folder.Length == 0
                ? (ValidationMessage)$"The catalogue is at the top of the archive; it must be in a folder named {ExchangeSetRoot.FolderName}."
                : $"The catalogue is in a folder named {folder}; it must be {ExchangeSetRoot.FolderName}.");
        }

        foreach (var record in view.Records.Where(r => r.Folders.Contains("..", StringComparer.Ordinal)))
            yield return rule.On(record, $"{record.Label} is outside the {ExchangeSetRoot.FolderName} folder.");
    }

    private static string FolderOf(ExchangeSetRecordKind kind) => kind == ExchangeSetRecordKind.Dataset ? DatasetFolder : CatalogueFolder;

    private static bool InProductFolder(ExchangeSetRecord record)
        => record.Folders is [var product, ..] && product == record.ProductIdentifier;

    // The component folder is directly in the product's folder. When the
    // product folder is wrong too, 100_0270 reports it, so the component folder
    // may be anywhere.
    private static bool InComponentFolder(ExchangeSetRecord record, string component)
        => InProductFolder(record)
            ? record.Folders.Length >= 2 && record.Folders[1] == component
            : record.Folders.Contains(component, StringComparer.Ordinal);

    private static bool IsPresentIsoMetadata(ExchangeSetRecord record)
        => record.Kind == ExchangeSetRecordKind.SupportFile && record.IsIsoMetadata && !record.IsDeletion && record.Path.Length > 0;

    private static ValidationMessage? IsoMetadataNameProblem(ExchangeSetValidationView view, ExchangeSetRecord record)
    {
        if (!IsPresentIsoMetadata(record)) return null;
        if (!record.FileName.StartsWith("MD_", StringComparison.Ordinal)
            || !record.FileName.EndsWith(".XML", StringComparison.OrdinalIgnoreCase)
            || record.FileName.Length <= "MD_.XML".Length)
        {
            return $"ISO metadata file {record.Path} isn't named MD_ and the data file's base name, with the extension XML.";
        }

        // A resource outside the exchange set can't be named from here, except by its file name.
        var described = record.SupportedResources
            .SelectMany(r => r.StartsWith("urn:", StringComparison.OrdinalIgnoreCase)
                ? ResolveResource(view, r).Select(d => d.FileName)
                : [FileNameOf(r)])
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .ToList();
        var name = record.FileName["MD_".Length..^".XML".Length];
        return described.Count == 0 || described.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? null
            : (ValidationMessage)$"ISO metadata file {record.Path} isn't named after the data file it describes, {described[0]}.";
    }
}
