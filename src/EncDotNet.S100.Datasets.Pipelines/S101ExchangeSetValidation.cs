using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Features;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Validates the S-101 cells of an S-100 exchange set with
/// <see cref="S101DatasetRules.Default"/>, giving each cell its update files,
/// its catalogue metadata and the exchange set's support files as
/// <see cref="S101DatasetFiles"/>, so the S-158:101 exchange-set, update and
/// encoding checks run.
/// </summary>
public static class S101ExchangeSetValidation
{
    /// <summary>
    /// Reads the S-101 datasets the catalogue lists, grouped into base cells
    /// (<c>.000</c>) with their updates in update-number order. A group with no
    /// base cell is left out, and so is a file that isn't in the exchange set:
    /// verification and S-158:100 <c>100_0301</c> report those.
    /// </summary>
    public static async Task<IReadOnlyList<S101DatasetFiles>> ReadAsync(ExchangeSet exchangeSet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchangeSet);
        var supportFiles = exchangeSet.Catalogue.SupportFileDiscoveryMetadata
            .Select(s => new S101SupportFile(s.FileName, () => ReadSupportFile(exchangeSet, s)))
            .ToArray();

        var cells = new List<S101DatasetFiles>();
        var groups = exchangeSet.Catalogue.DatasetDiscoveryMetadata
            .Where(d => IsS101(d) && !d.IsWithdrawal)
            .GroupBy(d => Path.GetFileNameWithoutExtension(LeafName(d.FileName)), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var files = new List<S101DatasetFile>();
            foreach (var dataset in group)
            {
                // Encrypted bytes aren't a cell to check.
                if (dataset.DataProtection && !exchangeSet.IsReadable(dataset)) continue;

                using var buffer = new MemoryStream();
                try
                {
                    await using var stream = await exchangeSet.FetchDatasetAsync(dataset, cancellationToken).ConfigureAwait(false);
                    await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or CryptographicException)
                {
                    continue;
                }

                files.Add(new S101DatasetFile(LeafName(dataset.FileName), buffer.ToArray())
                {
                    CatalogueExtent = Extent(dataset),
                    CatalogueUpdateNumber = dataset.UpdateNumber,
                });
            }

            if (files.FirstOrDefault(f => f.ExtensionNumber == 0) is not { } baseFile) continue;
            cells.Add(new S101DatasetFiles
            {
                Base = baseFile,
                Updates = [.. files.Where(f => f.ExtensionNumber > 0).OrderBy(f => f.ExtensionNumber)],
                SupportFiles = supportFiles,
            });
        }
        return cells;
    }

    /// <summary>
    /// Runs <see cref="S101DatasetRules.Default"/> on each cell with its
    /// updates applied, with the cell's <see cref="S101DatasetFiles"/> in the
    /// context. Each finding's <see cref="ValidationFinding.DatasetId"/> is a
    /// file name; a finding on the cell as a whole names its base cell.
    /// </summary>
    /// <param name="cells">The cells, from <see cref="ReadAsync"/>.</param>
    /// <param name="featureCatalogues">
    /// The feature catalogues, for the catalogue checks: each cell is checked
    /// against its own edition's (<see cref="CatalogueEditions.ValidationFeatureCatalogue"/>).
    /// <see langword="null"/> skips them.
    /// </param>
    public static ValidationReport Validate(IReadOnlyList<S101DatasetFiles> cells, FeatureCatalogueManager? featureCatalogues)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var findings = new List<ValidationFinding>();
        var rules = new List<ValidationRuleInfo>();
        foreach (var cell in cells)
        {
            if (cell.Base.Document is not { } baseDocument)
            {
                findings.Add(new ValidationFinding
                {
                    RuleId = ReadFailureRuleId,
                    Severity = ValidationSeverity.Error,
                    Message = $"{cell.Base.Name} can't be read as an S-101 dataset: {cell.Base.ReadError}",
                    DatasetId = cell.Base.Name,
                });
                continue;
            }

            var updates = cell.Updates.Select(u => u.Document).OfType<S101Document>().ToArray();
            var applied = updates.Length == 0 ? baseDocument : S101UpdateApplicator.Apply(baseDocument, updates, out _);
            var appliedName = applied.Identification.DatasetName;
            var decoder = featureCatalogues is null ? null : CatalogueEditions.ValidationDecoder(featureCatalogues, "S-101", DeclaredEdition(applied));
            var report = S101DatasetRules.Default.Run(S101DatasetView.From(applied, decoder), new ValidationContext { Services = cell });
            rules.AddRange(report.Rules);
            findings.AddRange(report.Findings.Select(f =>
                string.IsNullOrEmpty(f.DatasetId) || string.Equals(f.DatasetId, appliedName, StringComparison.OrdinalIgnoreCase)
                    ? f with { DatasetId = cell.Base.Name }
                    : f));
        }

        return new ValidationReport(
            findings,
            S101DatasetRules.Default.Rules.Count,
            findings.Select(f => f.RuleId).Distinct(StringComparer.Ordinal).Count())
        {
            Rules = [.. rules.DistinctBy(r => r.RuleId, StringComparer.Ordinal)],
        };
    }

    /// <summary>The rule id of the Error written for an S-101 base cell that can't be read.</summary>
    public const string ReadFailureRuleId = "S101-READ";

    private static bool IsS101(DatasetDiscoveryMetadata dataset)
    {
        var product = dataset.ProductSpecification;
        if (product is not null && (product.ProductIdentifier is not null || product.Name is not null))
            return string.Equals(product.ProductIdentifier, "S-101", StringComparison.OrdinalIgnoreCase)
                || product.Name?.Contains("S-101", StringComparison.OrdinalIgnoreCase) == true;

        var leaf = LeafName(dataset.FileName);
        var extension = Path.GetExtension(leaf).TrimStart('.');
        return leaf.StartsWith("101", StringComparison.Ordinal)
            && extension.Length == 3 && extension.All(char.IsAsciiDigit);
    }

    private static S101CatalogueExtent? Extent(DatasetDiscoveryMetadata dataset)
    {
        if (dataset.ResolveBoundingBox() is not { } box) return null;
        return new S101CatalogueExtent(box.SouthBoundLatitude, box.WestBoundLongitude, box.NorthBoundLatitude, box.EastBoundLongitude)
        {
            BoundingPolygons = [.. dataset.DataCoverages.Select(c => Positions(c.BoundingPolygon)).Where(p => p.Count > 0)],
        };
    }

    /// <summary>
    /// The positions of a <c>boundingPolygon</c>'s <c>gml:posList</c> and
    /// <c>gml:pos</c> elements, read as latitude then longitude (EPSG:4326
    /// axis order). Some catalogues write longitude first; check
    /// <c>101_0008</c> accepts either.
    /// </summary>
    internal static IReadOnlyList<(double Latitude, double Longitude)> Positions(string? boundingPolygon)
    {
        if (string.IsNullOrWhiteSpace(boundingPolygon)) return [];
        XElement element;
        try
        {
            element = XElement.Parse(boundingPolygon);
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }

        var numbers = element.Descendants()
            .Where(e => e.Name.LocalName is "posList" or "pos")
            .SelectMany(e => e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
            .ToList();
        if (numbers.Any(double.IsNaN)) return [];

        var positions = new List<(double, double)>(numbers.Count / 2);
        for (var i = 0; i + 1 < numbers.Count; i += 2)
            positions.Add((numbers[i], numbers[i + 1]));
        return positions;
    }

    private static byte[]? ReadSupportFile(ExchangeSet exchangeSet, SupportFileDiscoveryMetadata supportFile)
    {
        try
        {
            using var stream = exchangeSet.FetchSupportFileAsync(supportFile).GetAwaiter().GetResult();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string LeafName(string fileName)
    {
        var normalized = fileName.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? normalized : normalized[(slash + 1)..];
    }

    private static SpecVersion? DeclaredEdition(S101Document document) =>
        SpecVersion.TryParse(document.Identification?.ProductSpecificationEdition, out var edition) ? edition : null;
}
