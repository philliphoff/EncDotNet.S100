using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 checks on the files a dataset was read from: its update
// files, its exchange catalogue entry, the exchange set's support files and
// the ISO 8211 encoding the reader doesn't keep. They read S101DatasetFiles
// from ValidationContext.Services and find nothing without it.
public static partial class S101DatasetRules
{
    // S-101 PS §4.5.4: a dataset file is at most 10 MB.
    private const long MaximumFileSize = 10L * 1024 * 1024;

    // Producers write catalogue limits to six decimals.
    private const double CatalogueLimitPrecision = 1e-6;

    private static readonly HashSet<string> PictureExtensions =
        new(["TIF", "TIFF", "PNG", "JPG", "JPEG", "GIF", "BMP"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <c>S158-101-101_0006</c> (Critical; S-101 PS §4.5.2): an update keeps
    /// the limits of its base cell: the exchange catalogue gives it the base
    /// cell's bounding box, and the extent of its DataCoverage features is the
    /// same, to one coordinate unit, once it is applied.
    /// </summary>
    public static IValidationRule<S101DatasetView> UpdateKeepsCellLimits { get; } = CheckFiles(
        "101_0006", "An update keeps the limits of its base cell",
        (view, files, rule) =>
        {
            var findings = new List<ValidationFinding>();
            var baseExtent = files.Base.CatalogueExtent;
            foreach (var update in files.Updates)
            {
                if (baseExtent is null || update.CatalogueExtent is not { } extent || SameBox(extent, baseExtent)) continue;
                findings.Add(FileFinding(rule, view, update, string.Create(CultureInfo.InvariantCulture,
                    $"The exchange catalogue gives update {update.Name} the bounding box S {extent.South}, W {extent.West}, N {extent.North}, E {extent.East}; its base cell has S {baseExtent.South}, W {baseExtent.West}, N {baseExtent.North}, E {baseExtent.East}.")));
            }

            foreach (var (update, before, after) in UpdateSteps(files))
            {
                if (after is null || CoverageEnvelope(before) is not { } from || CoverageEnvelope(after) is not { } to) continue;
                if (Math.Abs(from.MinX - to.MinX) <= 1 && Math.Abs(from.MaxX - to.MaxX) <= 1
                    && Math.Abs(from.MinY - to.MinY) <= 1 && Math.Abs(from.MaxY - to.MaxY) <= 1) continue;
                var (cx, cy) = Factors(before);
                findings.Add(FileFinding(rule, view, update, string.Create(CultureInfo.InvariantCulture,
                    $"Update {update.Name} changes the extent of the DataCoverage from S {from.MinY / cy}, W {from.MinX / cx}, N {from.MaxY / cy}, E {from.MaxX / cx} to S {to.MinY / cy}, W {to.MinX / cx}, N {to.MaxY / cy}, E {to.MaxX / cx}.")));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_0008</c> (Critical; S-101 PS §4.5.3): the exchange
    /// catalogue's bounding box and bounding polygons for a base cell reach
    /// the furthest coordinates of its DataCoverage features, to 1/<c>CMF</c>
    /// or 10⁻⁶°, whichever is larger. A polygon's positions may be latitude
    /// first or longitude first: catalogues write both.
    /// </summary>
    public static IValidationRule<S101DatasetView> CatalogueExtentMatchesCoverage { get; } = CheckFiles(
        "101_0008", "The exchange catalogue's extent for a base cell is its DataCoverage extent",
        (view, files, rule) =>
        {
            if (files.Base.CatalogueExtent is not { } extent || files.Base.Document is not { } document
                || CoverageEnvelope(document) is not { } coverage) return [];
            var (cx, cy) = Factors(document);
            var tolerance = Math.Max(1.0 / Math.Min(cx, cy), CatalogueLimitPrecision) + 1e-9;
            var (s, w, n, e) = (coverage.MinY / cy, coverage.MinX / cx, coverage.MaxY / cy, coverage.MaxX / cx);

            var findings = new List<ValidationFinding>();
            if (Math.Abs(extent.South - s) > tolerance || Math.Abs(extent.West - w) > tolerance
                || Math.Abs(extent.North - n) > tolerance || Math.Abs(extent.East - e) > tolerance)
            {
                findings.Add(FileFinding(rule, view, files.Base, string.Create(CultureInfo.InvariantCulture,
                    $"The exchange catalogue gives {files.Base.Name} the bounding box S {extent.South}, W {extent.West}, N {extent.North}, E {extent.East}; its DataCoverage spans S {s}, W {w}, N {n}, E {e}.")));
            }

            var positions = extent.BoundingPolygons.SelectMany(p => p).ToList();
            if (positions.Count > 0)
            {
                // Catalogues write posList in either axis order (the IHO test
                // exchange sets put longitude first), so either order passes.
                var (ps, pw, pn, pe) = (positions.Min(p => p.Latitude), positions.Min(p => p.Longitude), positions.Max(p => p.Latitude), positions.Max(p => p.Longitude));
                bool Matches(double south, double west, double north, double east)
                    => Math.Abs(south - s) <= tolerance && Math.Abs(west - w) <= tolerance && Math.Abs(north - n) <= tolerance && Math.Abs(east - e) <= tolerance;
                if (!Matches(ps, pw, pn, pe) && !Matches(pw, ps, pe, pn))
                {
                    findings.Add(FileFinding(rule, view, files.Base, string.Create(CultureInfo.InvariantCulture,
                        $"The exchange catalogue's bounding polygons for {files.Base.Name} span S {ps}, W {pw}, N {pn}, E {pe}; its DataCoverage spans S {s}, W {w}, N {n}, E {e}.")));
                }
            }
            return findings;
        });

    /// <summary><c>S158-101-101_0009</c> (Critical; S-101 PS §4.5.4): no dataset file is larger than 10 MB (10 × 1024² bytes).</summary>
    public static IValidationRule<S101DatasetView> FileSizeLimit { get; } = CheckFiles(
        "101_0009", "A dataset file is at most 10 MB",
        (view, files, rule) => AllFiles(files)
            .Where(f => f.Content.LongLength > MaximumFileSize)
            .Select(f => FileFinding(rule, view, f, $"{f.Name} is {f.Content.LongLength / (1024.0 * 1024.0):0.0} MB; a dataset file is at most 10 MB.")));

    /// <summary>
    /// <c>S158-101-101_0021</c> (Critical; S-101 PS §11.3.3, §12.1.2): an
    /// update file's update number, in the exchange catalogue
    /// (<c>updateNumber</c>) and in its DSID <c>DSNM</c>, is its file
    /// extension. A re-issued base cell (<c>.000</c>) keeps its update number,
    /// so base cells aren't checked.
    /// </summary>
    public static IValidationRule<S101DatasetView> UpdateNumberMatchesExtension { get; } = CheckFiles(
        "101_0021", "An update's update number is its file extension",
        (view, files, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var update in files.Updates)
            {
                if (update.ExtensionNumber is not { } extension) continue;
                if (update.CatalogueUpdateNumber is { } catalogued && catalogued != extension)
                    findings.Add(FileFinding(rule, view, update, $"The exchange catalogue gives {update.Name} update number {catalogued}; its extension makes it update {extension}."));
                if (update.Document is { } document && document.Identification.UpdateNumber != extension)
                    findings.Add(FileFinding(rule, view, update, $"{update.Name} names itself {document.Identification.DatasetName} in its DSID; its extension makes it update {extension}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_0022</c> (Critical; S-101 PS §11.4): every picture
    /// file of the exchange set is a TIFF. A picture file is a support file
    /// with a picture extension.
    /// </summary>
    public static IValidationRule<S101DatasetView> PicturesAreTiff { get; } = CheckFiles(
        "101_0022", "Picture files are TIFF",
        (view, files, rule) => files.SupportFiles
            .Where(f => PictureExtensions.Contains(Path.GetExtension(f.Name).TrimStart('.')))
            .Where(f => f.Read() is { } bytes && !IsTiff(bytes))
            .Select(f => rule.DatasetFinding(view, $"Picture file {f.Name} isn't a TIFF.") with { DatasetId = f.Name }));

    /// <summary>
    /// <c>S158-101-101_2005</c> (Critical; S-101 Annex B-6.1.1): an update's
    /// DSID <c>DSRD</c> isn't before its base cell's.
    /// </summary>
    public static IValidationRule<S101DatasetView> UpdateNotBeforeBase { get; } = CheckFiles(
        "101_2005", "An update's reference date isn't before its base cell's",
        (view, files, rule) =>
        {
            if (Date(files.Base.Document?.Identification.DatasetReferenceDate) is not { } baseDate) return [];
            return files.Updates
                .Where(u => Date(u.Document?.Identification.DatasetReferenceDate) is { } d && d < baseDate)
                .Select(u => FileFinding(rule, view, u,
                    $"Update {u.Name} has DSRD {u.Document!.Identification.DatasetReferenceDate}, before its base cell's {files.Base.Document!.Identification.DatasetReferenceDate}."));
        });

    /// <summary><c>S158-101-101_2008</c> (Critical; S-101 Annex B-6.1.18): a COCC field that deletes coordinates has no C2IL.</summary>
    public static IValidationRule<S101DatasetView> CoordinateDeleteHasNoCoordinates { get; } = EncodingCheck("101_2008", "A coordinate delete carries no coordinates");

    /// <summary><c>S158-101-101_2010</c> (Critical; S-101 Annex B-6.1.25): an inserted composite curve has CUCO.</summary>
    public static IValidationRule<S101DatasetView> InsertedCompositeCurveHasComponents { get; } = EncodingCheck("101_2010", "An inserted composite curve has curve components");

    /// <summary><c>S158-101-101_2011</c> (Critical; S-101 Annex B-6.1.25): a deleted composite curve has no CUCO.</summary>
    public static IValidationRule<S101DatasetView> DeletedCompositeCurveHasNoComponents { get; } = EncodingCheck("101_2011", "A deleted composite curve has no curve components");

    /// <summary><c>S158-101-101_2012</c> (Critical; S-101 Annex B-6.1.25): a modified composite curve has CCOC.</summary>
    public static IValidationRule<S101DatasetView> ModifiedCompositeCurveHasControl { get; } = EncodingCheck("101_2012", "A modified composite curve has a curve component control field");

    /// <summary><c>S158-101-101_2013</c> (Critical; S-101 Annex B-6.1.25): an inserted or deleted composite curve has no CCOC.</summary>
    public static IValidationRule<S101DatasetView> InsertedOrDeletedCompositeCurveHasNoControl { get; } = EncodingCheck("101_2013", "Only a modified composite curve has a curve component control field");

    /// <summary><c>S158-101-101_2014</c> (Critical; S-101 Annex B-6.1.25): a CCOC that deletes curve components has no CUCO.</summary>
    public static IValidationRule<S101DatasetView> ComponentDeleteHasNoComponents { get; } = EncodingCheck("101_2014", "A curve component delete carries no components");

    /// <summary><c>S158-101-101_2015</c> (Critical; S-101 Annex B-6.1.25): CCOC <c>NCCO</c> is the number of CUCO components.</summary>
    public static IValidationRule<S101DatasetView> ComponentCountMatches { get; } = EncodingCheck("101_2015", "CCOC NCCO is the number of curve components");

    /// <summary>
    /// <c>S158-101-101_2016</c> (Critical; S-101 Annex B-6.1.25): CCOC
    /// <c>CCIX</c> (1-based) addresses components the composite curve has,
    /// in the cell with the earlier updates applied.
    /// </summary>
    public static IValidationRule<S101DatasetView> ComponentIndexValid { get; } = EncodingCheck("101_2016", "CCOC CCIX addresses existing curve components");

    /// <summary><c>S158-101-101_2017</c> (Critical; S-101 Annex B-6.1.29): an inserted feature has a FOID field.</summary>
    public static IValidationRule<S101DatasetView> InsertedFeatureHasFoid { get; } = EncodingCheck("101_2017", "An inserted feature has a FOID field");

    /// <summary><c>S158-101-101_2018</c> (Critical; S-101 Annex B-6.1.29): a deleted or modified feature has no FOID field.</summary>
    public static IValidationRule<S101DatasetView> ChangedFeatureHasNoFoid { get; } = EncodingCheck("101_2018", "Only an inserted feature has a FOID field");

    /// <summary>
    /// <c>S158-101-101_2020</c> (Critical; S-101 Annex B-1): records come in
    /// the order DSID, CSID, information types, points, multi points, curves,
    /// composite curves, surfaces, features, in the base cell and in each
    /// update.
    /// </summary>
    public static IValidationRule<S101DatasetView> RecordOrder { get; } = EncodingCheck("101_2020", "Records are in the S-101 order");

    /// <summary>The rules that read <see cref="S101DatasetFiles"/>, in check-id order.</summary>
    private static IValidationRule<S101DatasetView>[] S158Part101FileRules =>
    [
        UpdateKeepsCellLimits,
        CatalogueExtentMatchesCoverage,
        FileSizeLimit,
        UpdateNumberMatchesExtension,
        PicturesAreTiff,
        UpdateNotBeforeBase,
        CoordinateDeleteHasNoCoordinates,
        InsertedCompositeCurveHasComponents,
        DeletedCompositeCurveHasNoComponents,
        ModifiedCompositeCurveHasControl,
        InsertedOrDeletedCompositeCurveHasNoControl,
        ComponentDeleteHasNoComponents,
        ComponentCountMatches,
        ComponentIndexValid,
        InsertedFeatureHasFoid,
        ChangedFeatureHasNoFoid,
        RecordOrder,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IEnumerable<S101DatasetFile> AllFiles(S101DatasetFiles files) => [files.Base, .. files.Updates];

    private static ValidationFinding FileFinding(S158CheckRule rule, S101DatasetView view, S101DatasetFile file, string message)
        => rule.DatasetFinding(view, message) with { DatasetId = file.Name };

    private static bool SameBox(S101CatalogueExtent a, S101CatalogueExtent b)
        => Math.Abs(a.South - b.South) < 1e-9 && Math.Abs(a.West - b.West) < 1e-9
            && Math.Abs(a.North - b.North) < 1e-9 && Math.Abs(a.East - b.East) < 1e-9;

    private static (double X, double Y) Factors(S101Document document)
        => (document.StructureInfo.CoordinateMultiplicationFactorX is > 0 and var x ? x : 10_000_000,
            document.StructureInfo.CoordinateMultiplicationFactorY is > 0 and var y ? y : 10_000_000);

    /// <summary>The envelope, in coordinate units, of the DataCoverage features, or <see langword="null"/>.</summary>
    private static Envelope? CoverageEnvelope(S101Document document)
    {
        var coverage = S101ValidationIndex.For(S101DatasetView.From(document, decoder: null)).SurfaceUnion("DataCoverage");
        return coverage.IsEmpty ? null : coverage.EnvelopeInternal;
    }

    private static DateOnly? Date(string? text)
        => DateOnly.TryParseExact(text?.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    // TIFF files start II*\0 (little-endian) or MM\0* (big-endian) (TIFF 6.0 §2).
    private static bool IsTiff(byte[] bytes)
        => bytes.Length >= 4
            && ((bytes[0] == 'I' && bytes[1] == 'I' && bytes[2] == 42 && bytes[3] == 0)
                || (bytes[0] == 'M' && bytes[1] == 'M' && bytes[2] == 0 && bytes[3] == 42));

    private static readonly ConditionalWeakTable<S101DatasetFiles, List<(S101DatasetFile, S101Document, S101Document?)>> Steps = new();

    /// <summary>
    /// Each readable update with the cell before it (the base with the earlier
    /// updates applied) and after it, or <see langword="null"/> after when it
    /// doesn't apply. Stops at the first update that doesn't apply.
    /// </summary>
    private static List<(S101DatasetFile Update, S101Document Before, S101Document? After)> UpdateSteps(S101DatasetFiles files)
        => Steps.GetValue(files, f =>
        {
            var steps = new List<(S101DatasetFile, S101Document, S101Document?)>();
            if (f.Base.Document is not { } current) return steps;
            foreach (var update in f.Updates)
            {
                if (update.Document is not { } document) break;
                var after = S101UpdateApplicator.Apply(current, [document], out var report);
                var applied = report.AppliedThroughUpdateNumber > report.BaseUpdateNumber
                    && report.Messages.All(m => m.Severity != S101UpdateSeverity.Error);
                steps.Add((update, current, applied ? after : null));
                if (!applied) break;
                current = after;
            }
            return steps;
        });

    private static readonly ConditionalWeakTable<S101DatasetFiles, List<(S101DatasetFile File, S101EncodingChecks.Problem Problem)>> EncodingProblems = new();

    /// <summary>The ISO 8211 encoding problems of the base cell and each update.</summary>
    private static List<(S101DatasetFile File, S101EncodingChecks.Problem Problem)> Encoding(S101DatasetFiles files)
        => EncodingProblems.GetValue(files, f =>
        {
            var problems = new List<(S101DatasetFile, S101EncodingChecks.Problem)>();
            problems.AddRange(S101EncodingChecks.Check(f.Base.Content, before: null).Select(p => (f.Base, p)));
            var befores = UpdateSteps(f).ToDictionary(s => s.Update, s => s.Before);
            foreach (var update in f.Updates)
            {
                var before = befores.GetValueOrDefault(update);
                problems.AddRange(S101EncodingChecks.Check(update.Content, before).Select(p => (update, p)));
            }
            return problems;
        });

    private static IValidationRule<S101DatasetView> EncodingCheck(string checkId, string description)
        => CheckFiles(checkId, description, (view, files, rule) => Encoding(files)
            .Where(p => p.Problem.CheckId == checkId)
            .Select(p => rule.RecordFinding(view, p.Problem.RelatedId ?? string.Empty, p.Problem.Message) with
            {
                DatasetId = p.File.Name,
                RelatedFeatureId = p.Problem.RelatedId,
            }));

    /// <summary>
    /// Builds the rule for S-158:101 check <paramref name="checkId"/> that
    /// reads <see cref="S101DatasetFiles"/> from the validation context and
    /// finds nothing without it.
    /// </summary>
    private static IValidationRule<S101DatasetView> CheckFiles(
        string checkId, string description, Func<S101DatasetView, S101DatasetFiles, S158CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S158Part101Checks.Get(checkId);
        var clause = $"S-101 {string.Join(", ", check.StandardsDocuments)} {check.ClauseReference}";
        var rule = new S158CheckRule($"S158-101-{checkId}", S158CheckRule.SeverityOf(check.Classification));
        return ValidationRuleBuilder.RuleFor<S101DatasetView>(rule.RuleId)
            .WithDescription($"{description} (S-158:101 Ed {S158Part101Edition} check {checkId}; {clause}).")
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(S158Part101Standard, S158Part101Edition, checkId, clause))
            .Yield((view, context) => S101DatasetFiles.From(context) is { } files ? evaluate(view, files, rule) : [])
            .Build();
    }
}
