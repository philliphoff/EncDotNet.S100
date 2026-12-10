using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;
using EncDotNet.S57;
using EncDotNet.S57.ExchangeSets;
using NetTopologySuite.Algorithm.Distance;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 Ed 8.0.0 §3.3, the exchange-set level checks, run on an
// S58ExchangeSet: the catalogue, the files it lists, and each base cell with
// its updates. ValidateExchangeSet also runs the per-cell pack on every base
// cell with its updates applied.
public static partial class S58Rules
{
    private static readonly string[] TextReferenceAttributes = ["TXTDSC", "PICREP"];

    private static readonly HashSet<string> PictureExtensions =
        new(["TIF", "TIFF", "PNG", "JPG", "JPEG", "GIF", "BMP"], StringComparer.Ordinal);

    // Text and picture files are named with at most eight upper-case letters,
    // digits or underscores and the extension TXT or TIF (S-57 Appendix B.1
    // §5.6.4 and Annex A §2.3).
    [GeneratedRegex(@"^[A-Z0-9_]{1,8}\.(TXT|TIF)$")]
    private static partial Regex SupportFileNamePattern();

    // Volume names are Vnnxnn: this volume's number and the number of volumes
    // in the set (S-57 Appendix B.1 §5.4.2).
    [GeneratedRegex(@"^V\d{2}X\d{2}$")]
    private static partial Regex VolumeNamePattern();

    /// <summary>
    /// <c>S58-1006</c> (C): an update has the lexical levels (DSSI
    /// <c>AALL</c>, <c>NALL</c>) of its base cell (S-57 Part 3 §8.4.2.2a).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> UpdateLexicalLevel { get; } = SetRule("1006", (set, rule) =>
        from cell in set.Cells
        let baseDsid = cell.Base?.Document?.DataSetIdentification
        where baseDsid is not null
        from update in cell.Updates
        let dsid = update.Document?.DataSetIdentification
        where dsid is not null
            && (dsid.AttfLexicalLevel != baseDsid.AttfLexicalLevel || dsid.NatfLexicalLevel != baseDsid.NatfLexicalLevel)
        select rule.Finding(update.Name,
            $"Update {update.LeafName} has lexical levels AALL {dsid.AttfLexicalLevel}, NALL {dsid.NatfLexicalLevel}; its base cell has AALL {baseDsid.AttfLexicalLevel}, NALL {baseDsid.NatfLexicalLevel}."));

    /// <summary>
    /// <c>S58-1008</c> (C): an update's DSID <c>AGEN</c> is its base cell's,
    /// and the <c>FOID</c> <c>AGEN</c> of every feature it carries is one the
    /// base cell uses (S-57 Part 3 §4.3.1, §7.3.1.1).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> UpdateProducingAgency { get; } = SetRule("1008", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            if (cell.Base?.Document is not { DataSetIdentification: { } baseDsid } baseDocument) continue;
            var agencies = baseDocument.FeatureRecords
                .Where(f => f.LongName is not null)
                .Select(f => (int)f.LongName!.Value.AgencyCode)
                .ToHashSet();
            agencies.Add(baseDsid.ProducingAgency);
            foreach (var update in cell.Updates)
            {
                if (update.Document is not { DataSetIdentification: { } dsid } document) continue;
                if (dsid.ProducingAgency != baseDsid.ProducingAgency)
                    findings.Add(rule.Finding(update.Name, $"Update {update.LeafName} has DSID AGEN {dsid.ProducingAgency}; its base cell has {baseDsid.ProducingAgency}."));
                foreach (var feature in document.FeatureRecords)
                {
                    if (feature.LongName is not { } name || agencies.Contains(name.AgencyCode)) continue;
                    findings.Add(rule.Finding(update.Name, $"Update {update.LeafName} has a feature with FOID AGEN {name.AgencyCode}, which the base cell doesn't use.", name.ToString()));
                }
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1009</c> (W): the catalogue's data descriptive record describes
    /// only the catalogue fields (<c>0001</c>, <c>CATD</c>, <c>CATX</c>) (S-57
    /// Part 3 §7, Annex A.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> CatalogueDescriptiveRecord { get; } = SetRule("1009", (set, rule) =>
        set.CatalogueFieldTags
            .Where(tag => tag is not ("0000" or "0001" or "CATD" or "CATX"))
            .Select(tag => rule.Finding(S58ExchangeSet.CatalogueFileName, $"The catalogue's data descriptive record defines field {tag}, which isn't a catalogue field.")));

    /// <summary>
    /// <c>S58-1010</c> (C): a feature an update modifies (<c>RUIN</c> 3) has
    /// the <c>FOID</c> it has in the cell it updates (S-57 Part 3 §8.4.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> ModifiedFeatureIdentity { get; } = SetRule("1010", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            foreach (var (update, before, _) in UpdateSteps(cell))
            {
                var current = before.FeatureRecords
                    .GroupBy(f => f.RecordName.RecordId)
                    .ToDictionary(g => g.Key, g => g.First());
                foreach (var feature in update.Document!.FeatureRecords)
                {
                    if (feature.UpdateInstruction != S57UpdateInstruction.Modify || feature.LongName is not { } name) continue;
                    if (!current.TryGetValue(feature.RecordName.RecordId, out var target) || target.LongName is not { } targetName) continue;
                    if (!Same(name, targetName))
                        findings.Add(rule.Finding(update.Name, $"Update {update.LeafName} modifies feature record {feature.RecordName.RecordId} with FOID {name}; the cell has it as {targetName}.", name.ToString()));
                }
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1011</c> (C): every file a feature names in <c>TXTDSC</c>,
    /// <c>NTXTDS</c> or <c>PICREP</c> is in the exchange set and is named as
    /// the ENC Product Specification requires (S-57 Appendix B.1 §5.4.1, §5.6.4).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> ReferencedFilesPresent { get; } = SetRule("1011", (set, rule) =>
        from file in set.Files
        where file.Document is not null
        from feature in file.Document!.FeatureRecords
        from reference in FileReferences(feature)
        let found = set.FindFile(reference.FileName, file)
        where found is not { Exists: true } || !SupportFileNamePattern().IsMatch(reference.FileName)
        select rule.Finding(file.Name,
            found is not { Exists: true }
                ? $"{reference.Attribute} names {reference.FileName}, which isn't in the exchange set."
                : $"{reference.Attribute} names {reference.FileName}, which isn't named as the ENC Product Specification requires.",
            feature.LongName?.ToString()));

    /// <summary><c>S58-1012</c> (C): the exchange set has a catalogue file (S-57 Appendix B.1 §5.4.1).</summary>
    public static IValidationRule<S58ExchangeSet> CataloguePresent { get; } = SetRule("1012", (set, rule) =>
        set.HasCatalogueFile
            ? []
            : [rule.Finding(set.DirectoryName, $"The exchange set has no {S58ExchangeSet.CatalogueFileName}.")]);

    /// <summary>
    /// <c>S58-1013</c> (C): every catalogue entry's volume name (CATD
    /// <c>VOLM</c>) is <c>Vnnxnn</c> (S-57 Appendix B.1 §5.4.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> VolumeName { get; } = SetRule("1013", (set, rule) =>
        from entry in set.Catalogue?.Entries ?? []
        let volume = entry.Volume?.Trim() ?? string.Empty
        where !VolumeNamePattern().IsMatch(volume)
        select rule.Finding(S58ExchangeSet.CatalogueFileName,
            volume.Length == 0
                ? $"Catalogue entry {entry.FileName} has no volume name."
                : $"Catalogue entry {entry.FileName} has volume name {volume}, which isn't of the form VnnXnn."));

    /// <summary>
    /// <c>S58-1014</c> (C): the catalogue is in the <c>ENC_ROOT</c> folder and
    /// every file it lists is where it says (S-57 Appendix B.1 §5.4.3).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> DirectoryStructure { get; } = SetRule("1014", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        if (set.HasCatalogueFile && set.DirectoryName is { } directory && directory != S58ExchangeSet.RootDirectoryName)
            findings.Add(rule.Finding(S58ExchangeSet.CatalogueFileName, $"The catalogue is in folder {directory}, not {S58ExchangeSet.RootDirectoryName}."));
        findings.AddRange(set.MisplacedFiles.Select(path =>
            rule.Finding(path, $"{path} is outside the folder the catalogue places it in.")));
        return findings;
    });

    /// <summary>
    /// <c>S58-1015</c> (C): text and picture files listed in the catalogue are
    /// named <c>XXXXXXXX.TXT</c> or <c>XXXXXXXX.TIF</c>, and no two share a
    /// name (S-57 Appendix B.1 §5.6.4, Annex A §2.3).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> SupportFileNames { get; } = SetRule("1015", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        var supportFiles = set.Files.Where(f => f.Entry is not null && f.UpdateNumber is null).ToArray();
        foreach (var file in supportFiles)
        {
            if (!SupportFileNamePattern().IsMatch(file.LeafName))
                findings.Add(rule.Finding(file.Name, $"Text or picture file {file.Name} isn't named XXXXXXXX.TXT or XXXXXXXX.TIF."));
        }
        foreach (var duplicate in supportFiles.GroupBy(f => f.LeafName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            findings.Add(rule.Finding(duplicate.Key, $"The catalogue lists {duplicate.Count()} files named {duplicate.Key}."));
        return findings;
    });

    /// <summary>
    /// <c>S58-1016</c> (C): every file's CRC is the one the catalogue gives
    /// (CATD <c>CRCS</c>) (S-57 Appendix B.1 §5.9.1).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> FileCrc { get; } = SetRule("1016", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var file in set.Files)
        {
            var expected = file.Entry?.CrcChecksum?.Trim();
            if (string.IsNullOrEmpty(expected)) continue;
            if (file.ReadContent() is not { } bytes) continue;
            var actual = S57CatalogWriter.ComputeCrc(bytes);
            if (!SameCrc(expected, actual))
                findings.Add(rule.Finding(file.Name, $"{file.Name} has CRC {actual}; the catalogue gives {expected}."));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1017</c> (C): the catalogue can be read and its <c>CATD</c>
    /// fields have the structure S-57 gives them (S-57 Appendix B.1 §6.2;
    /// Part 3 §7.4).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> CatalogueFormat { get; } = SetRule("1017", (set, rule) =>
        set.CatalogueFormatProblems.Select(problem => rule.Finding(S58ExchangeSet.CatalogueFileName, problem)));

    /// <summary>
    /// <c>S58-1018</c> (E): the catalogue entry of each dataset file has
    /// <c>IMPL</c> <c>BIN</c> (S-57 Appendix B.1 §5.1, §6.2.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> DatasetImplementation { get; } = SetRule("1018", (set, rule) =>
        from file in set.Files
        where file.UpdateNumber is not null && file.Entry is { } entry && entry.Implementation?.Trim() != "BIN"
        select rule.Finding(file.Name, $"Catalogue entry {file.Name} has IMPL '{file.Entry!.Implementation?.Trim()}'; a data set file is BIN."));

    /// <summary>
    /// <c>S58-1019</c> (W): a feature's <c>TXTDSC</c> and <c>NTXTDS</c> name
    /// different files (logical consistency).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> DistinctTextFiles { get; } = SetRule("1019", (set, rule) =>
        from file in set.Files
        where file.Document is not null
        from feature in file.Document!.FeatureRecords
        let text = S58Cell.Attribute(feature, "TXTDSC")
        let national = NationalAttribute(feature, "NTXTDS")
        where text is not null && national is not null && string.Equals(text, national, StringComparison.OrdinalIgnoreCase)
        select rule.Finding(file.Name, $"TXTDSC and NTXTDS both name {text}.", feature.LongName?.ToString()));

    /// <summary>
    /// <c>S58-1021a</c> (C): an update file's DSID <c>UPDN</c> is its file
    /// extension (a re-issued base cell, <c>.000</c>, keeps its update number)
    /// (S-57 Appendix B.1 Annex A §2.2.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> UpdateNumberMatchesExtension { get; } = SetRule("1021a", (set, rule) =>
        from file in set.Files
        where file.UpdateNumber > 0 && file.Document?.DataSetIdentification is not null
        let updn = file.Document!.DataSetIdentification!.UpdateNumber?.Trim()
        where !int.TryParse(updn, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number != file.UpdateNumber
        select rule.Finding(file.Name, $"{file.LeafName} has DSID UPDN '{updn}'; its extension makes it update {file.UpdateNumber}."));

    /// <summary>
    /// <c>S58-1023</c> (C): every picture file is a TIFF (S-57 Appendix B.1
    /// Annex A §4.8.20). A picture file is one a feature's <c>PICREP</c> names
    /// or one the catalogue lists with a picture extension.
    /// </summary>
    public static IValidationRule<S58ExchangeSet> PicturesAreTiff { get; } = SetRule("1023", (set, rule) =>
    {
        var pictures = set.Files
            .Where(f => f.Entry is not null && PictureExtensions.Contains(f.Extension))
            .ToList();
        foreach (var (dataset, name) in set.Files
            .Where(f => f.Document is not null)
            .SelectMany(f => f.Document!.FeatureRecords.Select(feature => (f, S58Cell.Attribute(feature, "PICREP"))))
            .Where(r => r.Item2 is not null))
        {
            if (set.FindFile(name!, dataset) is { } file && !pictures.Contains(file)) pictures.Add(file);
        }

        var findings = new List<ValidationFinding>();
        foreach (var picture in pictures)
        {
            if (picture.ReadContent() is not { } bytes) continue;
            if (!IsTiff(bytes))
                findings.Add(rule.Finding(picture.Name, $"Picture file {picture.Name} isn't a TIFF."));
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1024a</c> (C): the catalogue's limits for a base cell (CATD
    /// <c>SLAT</c>, <c>WLON</c>, <c>NLAT</c>, <c>ELON</c>) are the furthest
    /// coordinates of its <c>M_COVR</c> meta objects, with and without data
    /// (<c>CATCOV</c> 1 and 2), to 1/<c>COMF</c> or 10⁻⁶°, whichever is
    /// larger, since producers round the limits to six decimals (S-57 Appendix
    /// B.1 §5.6.3, §6.2.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> BaseCellLimits { get; } = SetRule("1024a", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            if (cell.Base is not { Entry: { } entry, Document: { } document } file) continue;
            if (Limits(entry) is not { } limits || CoverageExtent(document) is not { } extent) continue;
            var comf = document.CoordinateMultiplicationFactor > 0 ? document.CoordinateMultiplicationFactor : 10_000_000;
            // Producers write CATD limits to six decimals (NOAA), about 0.1 m.
            var tolerance = Math.Max(1.0 / comf, CatalogueLimitPrecision) + 1e-9;
            if (Math.Abs(limits.South - extent.MinY / comf) > tolerance || Math.Abs(limits.West - extent.MinX / comf) > tolerance
                || Math.Abs(limits.North - extent.MaxY / comf) > tolerance || Math.Abs(limits.East - extent.MaxX / comf) > tolerance)
            {
                findings.Add(rule.Finding(file.Name, string.Create(CultureInfo.InvariantCulture,
                    $"The catalogue gives {file.LeafName} limits S {limits.South}, W {limits.West}, N {limits.North}, E {limits.East}; its M_COVR objects span S {extent.MinY / comf}, W {extent.MinX / comf}, N {extent.MaxY / comf}, E {extent.MaxX / comf}.")));
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1024b</c> (C): an update keeps the limits of its base cell: the
    /// catalogue gives it the base cell's limits, and the extent of the cell's
    /// <c>M_COVR</c> meta objects is the same, to 1/<c>COMF</c>, once it is
    /// applied (S-57 Appendix B.1 §5.6.3, §6.2.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> UpdateLimits { get; } = SetRule("1024b", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            var baseLimits = cell.Base?.Entry is { } baseEntry ? Limits(baseEntry) : null;
            if (baseLimits is not null)
            {
                foreach (var update in cell.Updates)
                {
                    if (update.Entry is not { } entry || Limits(entry) is not { } limits || SameLimits(limits, baseLimits)) continue;
                    findings.Add(rule.Finding(update.Name, string.Create(CultureInfo.InvariantCulture,
                        $"The catalogue gives update {update.LeafName} limits S {limits.South}, W {limits.West}, N {limits.North}, E {limits.East}; its base cell's are S {baseLimits.South}, W {baseLimits.West}, N {baseLimits.North}, E {baseLimits.East}.")));
                }
            }

            foreach (var (update, before, after) in UpdateSteps(cell))
            {
                if (after is null || CoverageExtent(before) is not { } from || CoverageExtent(after) is not { } to) continue;
                var comf = before.CoordinateMultiplicationFactor > 0 ? before.CoordinateMultiplicationFactor : 10_000_000;
                if (Math.Abs(from.MinX - to.MinX) > 1 || Math.Abs(from.MaxX - to.MaxX) > 1
                    || Math.Abs(from.MinY - to.MinY) > 1 || Math.Abs(from.MaxY - to.MaxY) > 1)
                {
                    findings.Add(rule.Finding(update.Name, string.Create(CultureInfo.InvariantCulture,
                        $"Update {update.LeafName} changes the extent of M_COVR from S {from.MinY / comf}, W {from.MinX / comf}, N {from.MaxY / comf}, E {from.MaxX / comf} to S {to.MinY / comf}, W {to.MinX / comf}, N {to.MaxY / comf}, E {to.MaxX / comf}.")));
                }
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-1024c</c> (E): an update doesn't move the boundary of the
    /// cell's data coverage (<c>M_COVR</c>, <c>CATCOV</c> 1) by more than
    /// 0.25 mm at the compilation scale; a new edition does that (S-57
    /// Appendix B.1 Annex A §2.6).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> UpdateKeepsCoverage { get; } = SetRule("1024c", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            foreach (var (update, before, after) in UpdateSteps(cell))
            {
                if (after is null || before.DataSetParameters is not { CompilationScale: > 0 } dspm) continue;
                if (CoverageArea(before) is not { } from || CoverageArea(after) is not { } to) continue;
                var comf = before.CoordinateMultiplicationFactor > 0 ? before.CoordinateMultiplicationFactor : 10_000_000;
                var moved = BoundaryShiftMetres(from, to, comf);
                var allowed = 0.00025 * dspm.CompilationScale;
                if (moved > allowed)
                    findings.Add(rule.Finding(update.Name, string.Create(CultureInfo.InvariantCulture,
                        $"Update {update.LeafName} moves the data coverage boundary by {moved:0.#} m, more than 0.25 mm at 1:{dspm.CompilationScale} ({allowed:0.#} m); issue a new edition instead.")));
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-94</c> (E, §3.1): an update's FSPC and FSPT fields change the
    /// spatial pointers of the feature they modify (S-57 Part 3 §8.4.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> SpatialUpdatesChangeFeature { get; } = SetRule("94", (set, rule) =>
    {
        var findings = new List<ValidationFinding>();
        foreach (var cell in set.Cells)
        {
            foreach (var (update, before, after) in UpdateSteps(cell))
            {
                if (after is null) continue;
                foreach (var feature in update.Document!.FeatureRecords)
                {
                    if (feature.UpdateInstruction != S57UpdateInstruction.Modify || feature.SpatialPointerControl is null) continue;
                    var id = feature.RecordName.RecordId;
                    var from = before.FeatureRecords.FirstOrDefault(f => f.RecordName.RecordId == id);
                    var to = after.FeatureRecords.FirstOrDefault(f => f.RecordName.RecordId == id);
                    if (from is null || to is null || !SamePointers(from.SpatialPointers, to.SpatialPointers)) continue;
                    findings.Add(rule.Finding(update.Name,
                        $"Update {update.LeafName} has FSPC and FSPT fields for feature record {id} that leave its spatial pointers as they were.",
                        to.LongName?.ToString()));
                }
            }
        }
        return findings;
    });

    /// <summary>
    /// <c>S58-502</c> (E, §3.2): no data set file is larger than 5 MB
    /// (5 × 2²⁰ bytes) (S-57 ENC PS §2.2).
    /// </summary>
    public static IValidationRule<S58ExchangeSet> CellFileSize { get; } = SetRule("502", (set, rule) =>
        from file in set.Files
        where file.UpdateNumber is not null && file.Exists
        let length = file.ReadContent()?.LongLength ?? 0
        where length > MaximumCellFileSize
        select rule.Finding(file.Name, string.Create(CultureInfo.InvariantCulture,
            $"{file.LeafName} is {length / 1048576.0:0.##} MB; a cell file may be at most 5 MB.")));

    private const long MaximumCellFileSize = 5L * 1024 * 1024;

    /// <summary>
    /// The §3.3 exchange-set rules, in check order, then the file checks 94
    /// (§3.1) and 502 (§3.2).
    /// </summary>
    public static ValidationRuleSet<S58ExchangeSet> ExchangeSetRules
        => LazyInitializer.EnsureInitialized(ref _exchangeSetRules, () => new ValidationRuleSet<S58ExchangeSet>(
        [
            UpdateLexicalLevel,
            UpdateProducingAgency,
            CatalogueDescriptiveRecord,
            ModifiedFeatureIdentity,
            ReferencedFilesPresent,
            CataloguePresent,
            VolumeName,
            DirectoryStructure,
            SupportFileNames,
            FileCrc,
            CatalogueFormat,
            DatasetImplementation,
            DistinctTextFiles,
            UpdateNumberMatchesExtension,
            PicturesAreTiff,
            BaseCellLimits,
            UpdateLimits,
            UpdateKeepsCoverage,
            SpatialUpdatesChangeFeature,
            CellFileSize,
        ]));

    private static ValidationRuleSet<S58ExchangeSet>? _exchangeSetRules;

    /// <summary>
    /// The per-cell rules that are about one file's own DSID and so are run on
    /// each update file on its own: 531, 533, 534, 539, 1522b, 555a and 555b,
    /// and the checks on its update records, 36a and 36b.
    /// </summary>
    public static ValidationRuleSet<S57Document> UpdateFileRules
        => LazyInitializer.EnsureInitialized(ref _updateFileRules, () => new ValidationRuleSet<S57Document>(
        [
            DataSetFileName,
            NoUpdateApplicationDateOnRevision,
            CancellationHoldsOnlyDsid,
            ApplicationProfile,
            UpdateApplicationDateOnUpdate,
            UpdateFileDataOrder,
            UpdateFileRecordOrder,
            DeleteHoldsNoFields,
            InsertOrModifyHoldsFields,
        ]));

    private static ValidationRuleSet<S57Document>? _updateFileRules;

    /// <summary>
    /// Validates an exchange set: the §3.3 checks (<see cref="ExchangeSetRules"/>),
    /// <see cref="Default"/> on every base cell with its updates applied (as
    /// <see cref="S57UpdateApplicator"/> applies them), and
    /// <see cref="UpdateFileRules"/> on each update file.
    /// </summary>
    /// <remarks>
    /// <see cref="ValidationReport.RulesEvaluated"/> counts each distinct rule
    /// once, however many cells it ran on. A dataset file that is there but
    /// can't be read gets an <see cref="ReadFailureRuleId"/> Error.
    /// </remarks>
    public static ValidationReport ValidateExchangeSet(S58ExchangeSet exchangeSet, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(exchangeSet);
        var findings = new List<ValidationFinding>();
        var rules = new HashSet<string>(StringComparer.Ordinal);
        var emitting = new List<ValidationRuleInfo>();

        Add(ExchangeSetRules.Run(exchangeSet, context), ExchangeSetRules.Rules.Select(r => r.RuleId));

        foreach (var file in exchangeSet.Files.Where(f => f.UpdateNumber is not null && f.Exists && f.ReadError is not null))
        {
            findings.Add(new ValidationFinding
            {
                RuleId = ReadFailureRuleId,
                Severity = ValidationSeverity.Error,
                Message = $"{file.Name} can't be read as an S-57 data set: {file.ReadError}",
                DatasetId = file.Name,
            });
        }

        foreach (var file in exchangeSet.Files.Where(f => f.UpdateNumber is not null && f.Document is not null))
        {
            if (file.ReadContent() is not { } content) continue;
            S58EncodedFile encoded;
            try
            {
                encoded = S58EncodedFile.Read(file.Name, file.UpdateNumber is not 0, content);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                continue;
            }
            Add(EncodingRules.Run(encoded, context), EncodingRules.Rules.Select(r => r.RuleId));
        }

        foreach (var cell in exchangeSet.Cells)
        {
            foreach (var update in cell.Updates)
            {
                if (update.Document is { } document)
                {
                    var updateReport = UpdateFileRules.Run(document, context);
                    Add(updateReport with { Findings = [.. updateReport.Findings.Select(f => f with { DatasetId = update.Name })] }, UpdateFileRules.Rules.Select(r => r.RuleId));
                }
            }
            if (cell.Base?.Document is not { } baseDocument) continue;
            WalkUpdates(baseDocument, cell.Updates, context, Add);
            var updates = cell.Updates.Select(u => u.Document).OfType<S57Document>().ToArray();
            var applied = updates.Length == 0 ? baseDocument : S57UpdateApplicator.Apply(baseDocument, updates, out _);
            // The applied cell carries its last update's DSID; name the base file.
            var cellReport = Default.Run(applied, context);
            Add(cellReport with { Findings = [.. cellReport.Findings.Select(f => f with { DatasetId = cell.Base.Name })] }, Default.Rules.Select(r => r.RuleId));
        }

        return new ValidationReport(findings, rules.Count, findings.Select(f => f.RuleId).Distinct(StringComparer.Ordinal).Count())
        {
            Rules = [.. emitting.DistinctBy(r => r.RuleId, StringComparer.Ordinal)],
        };

        void Add(ValidationReport report, IEnumerable<string> ruleIds)
        {
            findings.AddRange(report.Findings);
            emitting.AddRange(report.Rules);
            rules.UnionWith(ruleIds);
        }
    }

    // Runs UpdateStepRules on each update with the cell as the updates before
    // it left it. The walk stops at the first update that can't be applied.
    private static void WalkUpdates(
        S57Document baseDocument, IReadOnlyList<S58ExchangeSetFile> updates, ValidationContext? context, Action<ValidationReport, IEnumerable<string>> add)
    {
        var cell = baseDocument;
        foreach (var update in updates.OrderBy(u => u.UpdateNumber))
        {
            if (update.Document is not { } document) break;
            var report = UpdateStepRules.Run(new S58UpdateStep(cell, document, update.Name), context);
            add(report, UpdateStepRules.Rules.Select(r => r.RuleId));
            var next = S57UpdateApplicator.Apply(cell, [document], out var applied);
            if (applied.AppliedThroughUpdateNumber == applied.BaseUpdateNumber || !applied.Success) break;
            cell = next;
        }
    }

    /// <summary>The rule id of the Error written for a dataset file in an exchange set that can't be read.</summary>
    public const string ReadFailureRuleId = "S58-READ";

    /// <summary>Validates the exchange set at <paramref name="path"/>; see <see cref="ValidateExchangeSet(S58ExchangeSet, ValidationContext?)"/>.</summary>
    public static ValidationReport ValidateExchangeSet(string path, ValidationContext? context = null)
        => ValidateExchangeSet(S58ExchangeSet.Open(path), context);

    // ── Helpers ─────────────────────────────────────────────────────────

    private const double CatalogueLimitPrecision = 1e-6;

    private sealed record CatalogueLimits(double South, double West, double North, double East);

    private static CatalogueLimits? Limits(S57CatalogEntry entry)
        => entry is { SouthernmostLatitude: { } s, WesternmostLongitude: { } w, NorthernmostLatitude: { } n, EasternmostLongitude: { } e }
            ? new CatalogueLimits(s, w, n, e)
            : null;

    private static bool SameLimits(CatalogueLimits a, CatalogueLimits b)
        => Math.Abs(a.South - b.South) < 1e-9 && Math.Abs(a.West - b.West) < 1e-9
            && Math.Abs(a.North - b.North) < 1e-9 && Math.Abs(a.East - b.East) < 1e-9;

    private static bool SamePointers(IReadOnlyList<S57SpatialPointer> a, IReadOnlyList<S57SpatialPointer> b)
        => a.Count == b.Count && a.Zip(b).All(p => S58Cell.Key(p.First.Name) == S58Cell.Key(p.Second.Name)
            && p.First.Orientation == p.Second.Orientation && p.First.Usage == p.Second.Usage && p.First.Mask == p.Second.Mask);

    private static bool Same(S57LongName a, S57LongName b)
        => a.AgencyCode == b.AgencyCode && a.FeatureId == b.FeatureId && a.FeatureSubdivision == b.FeatureSubdivision;

    /// <summary>The cell's <c>M_COVR</c> meta objects; with <paramref name="dataOnly"/>, only those with data (<c>CATCOV</c> 1).</summary>
    private static IEnumerable<S57FeatureRecord> CoverageFeatures(S57Document document, bool dataOnly)
        => document.FeatureRecords
            .Where(f => f.ObjectCode == S57ObjectCode.M_COVR && (!dataOnly || S58Cell.Attribute(f, "CATCOV") == "1"));

    /// <summary>The envelope (in coordinate units) of the cell's <c>M_COVR</c> objects, or <see langword="null"/>.</summary>
    private static Envelope? CoverageExtent(S57Document document)
    {
        var cell = S58Cell.For(document);
        var envelope = new Envelope();
        foreach (var coverage in CoverageFeatures(document, dataOnly: false))
        {
            foreach (var edge in cell.DirectedEdges(coverage))
            {
                foreach (var coordinate in edge.Edge.Coordinates)
                    envelope.ExpandToInclude(coordinate);
            }
        }
        return envelope.IsNull ? null : envelope;
    }

    /// <summary>The union of the cell's data coverage areas (in coordinate units), or <see langword="null"/>.</summary>
    private static Geometry? CoverageArea(S57Document document)
    {
        var cell = S58Cell.For(document);
        var areas = CoverageFeatures(document, dataOnly: true).Select(c => cell.ValidGeometry(c)).OfType<Geometry>().ToArray();
        return areas.Length == 0 ? null : UnaryUnionOp.Union(areas);
    }

    /// <summary>How far, in metres, the boundary of <paramref name="to"/> is from that of <paramref name="from"/> at most.</summary>
    private static double BoundaryShiftMetres(Geometry from, Geometry to, int comf)
    {
        var latitude = from.Centroid.Y / comf * Math.PI / 180;
        var xScale = 111_320.0 * Math.Cos(latitude) / comf;
        var yScale = 110_574.0 / comf;
        return DiscreteHausdorffDistance.Distance(Scale(from.Boundary), Scale(to.Boundary));

        Geometry Scale(Geometry geometry)
        {
            var copy = geometry.Copy();
            copy.Apply(new CoordinateScaler(xScale, yScale));
            copy.GeometryChanged();
            return copy;
        }
    }

    private sealed class CoordinateScaler(double xScale, double yScale) : ICoordinateSequenceFilter
    {
        public bool Done => false;

        public bool GeometryChanged => true;

        public void Filter(CoordinateSequence seq, int i)
        {
            seq.SetX(i, seq.GetX(i) * xScale);
            seq.SetY(i, seq.GetY(i) * yScale);
        }
    }

    private static readonly ConditionalWeakTable<S58ExchangeSetCell, List<(S58ExchangeSetFile, S57Document, S57Document?)>> Steps = new();

    /// <summary>
    /// Each readable update of <paramref name="cell"/> with the cell before it
    /// (the base with the earlier updates applied) and after it, or
    /// <see langword="null"/> after when it doesn't apply. Stops at the first
    /// update that doesn't apply.
    /// </summary>
    private static List<(S58ExchangeSetFile Update, S57Document Before, S57Document? After)> UpdateSteps(S58ExchangeSetCell cell)
        => Steps.GetValue(cell, c =>
        {
            var steps = new List<(S58ExchangeSetFile, S57Document, S57Document?)>();
            if (c.Base?.Document is not { } current) return steps;
            foreach (var update in c.Updates)
            {
                if (update.Document is not { } document) break;
                var after = S57UpdateApplicator.Apply(current, [document], out var report);
                var applied = report.AppliedThroughUpdateNumber > report.BaseUpdateNumber && !report.IsCancelled
                    && report.Messages.All(m => m.Severity != S57UpdateSeverity.Error);
                steps.Add((update, current, applied ? after : null));
                if (!applied) break;
                current = after;
            }
            return steps;
        });

    private static IEnumerable<(string Attribute, string FileName)> FileReferences(S57FeatureRecord feature)
    {
        foreach (var acronym in TextReferenceAttributes)
        {
            if (S58Cell.Attribute(feature, acronym) is { } name) yield return (acronym, name);
        }
        if (NationalAttribute(feature, "NTXTDS") is { } national) yield return ("NTXTDS", national);
    }

    private static string? NationalAttribute(S57FeatureRecord feature, string acronym)
    {
        if (S57ObjectCatalogue.Iho.GetAttribute(acronym) is not { } definition) return null;
        foreach (var attribute in feature.NationalAttributes)
        {
            if (attribute.AttributeCode != definition.Code) continue;
            var value = attribute.Value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return null;
    }

    // CRCS is hexadecimal text; producers drop leading zeros.
    private static bool SameCrc(string expected, string actual)
        => uint.TryParse(expected, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var e)
            && uint.TryParse(actual, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a)
                ? e == a
                : string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);

    // TIFF files start II*\0 (little-endian) or MM\0* (big-endian) (TIFF 6.0 §2).
    private static bool IsTiff(byte[] bytes)
        => bytes.Length >= 4
            && ((bytes[0] == 'I' && bytes[1] == 'I' && bytes[2] == 42 && bytes[3] == 0)
                || (bytes[0] == 'M' && bytes[1] == 'M' && bytes[2] == 0 && bytes[3] == 42));

    private static IValidationRule<S58ExchangeSet> SetRule(
        string checkId, Func<S58ExchangeSet, CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S58Checks.ById[checkId];
        var rule = new CheckRule($"S58-{checkId}", Severity(check.Class));
        return ValidationRuleBuilder.RuleFor<S58ExchangeSet>(rule.RuleId)
            .WithDescription(S58RuleDescriptions.For(checkId))
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(Standard, Edition, checkId, check.Clause))
            .Yield((set, _) => evaluate(set, rule))
            .Build();
    }
}
