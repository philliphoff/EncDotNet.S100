using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Reads what the datasets of an exchange set say about themselves, for the
/// S-158:100 checks that compare the exchange catalogue with them
/// (<see cref="S158Part100ExchangeSetRules"/>).
/// </summary>
/// <remarks>
/// It reads the general metadata of the three S-100 encodings, not the
/// product: the DSID field of an ISO 8211 dataset (S-100 Part 10a), the
/// <c>DatasetIdentificationInformation</c> of a GML dataset (Part 10b) and the
/// root and feature-instance attributes of an HDF5 dataset (Part 10c). A
/// dataset that is encrypted, compressed, missing or can't be read is left
/// out; other rules report those.
/// </remarks>
public static class ExchangeSetDatasetFactsReader
{
    private const double MetresPerDegree = 111_319.49;

    /// <summary>Reads the facts of every dataset the catalogue lists that can be read, by <see cref="DatasetDiscoveryMetadata.RelativePath"/>.</summary>
    /// <param name="exchangeSet">The exchange set.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public static async Task<IReadOnlyDictionary<string, ExchangeSetDatasetFacts>> ReadAsync(
        ExchangeSet exchangeSet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchangeSet);
        var facts = new Dictionary<string, ExchangeSetDatasetFacts>(StringComparer.Ordinal);
        foreach (var dataset in exchangeSet.Catalogue.DatasetDiscoveryMetadata)
        {
            if (dataset.IsWithdrawal || dataset.DataProtection || dataset.CompressionFlag) continue;
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var stream = await AssetSourceHelpers.OpenSeekableAsync(exchangeSet.Source, dataset.RelativePath, cancellationToken).ConfigureAwait(false);
                if (Read(stream, dataset.RelativePath) is { } read)
                    facts[dataset.RelativePath] = read;
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // A missing file is 100_0301 or a failed verification, and a
                // file that isn't its encoding is the product pack's to report.
            }
        }

        return facts;
    }

    private static ExchangeSetDatasetFacts? Read(Stream stream, string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".gml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".xml", StringComparison.OrdinalIgnoreCase))
            return ReadGml(stream);
        if (extension.Equals(".h5", StringComparison.OrdinalIgnoreCase) || extension.Equals(".hdf5", StringComparison.OrdinalIgnoreCase))
            return ReadHdf5(stream);
        return extension.Length == 4 && extension.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0 ? ReadIso8211(stream) : null;
    }

    // ── ISO 8211 (S-100 Part 10a, DSID) ─────────────────────────────────

    private static ExchangeSetDatasetFacts ReadIso8211(Stream stream)
    {
        var document = S101DocumentReader.ReadFromStream(stream);
        var id = document.Identification;
        var (product, edition) = Product(id.ProductSpecification, id.ProductSpecificationEdition);
        var fileReferences = document.AttributeTypeCatalogue
            .Where(a => IsFileReference(a.Value)).Select(a => a.Key).ToHashSet();
        return new ExchangeSetDatasetFacts
        {
            ProductIdentifier = product,
            ProductEdition = edition,
            FileName = NullIfEmpty(id.DatasetName),
            EditionNumber = LeadingInteger(id.DatasetEdition),
            // S-158:101 101_0021 and 101_0008 compare an S-101 dataset's update
            // number and extent with the catalogue.
            UpdateNumber = product == "S-101" ? null : id.UpdateNumber,
            IssueDate = Date(id.DatasetReferenceDate),
            FileReferences =
            [
                .. document.Features.SelectMany(f => f.Attributes)
                    .Concat(document.InformationTypes.Values.SelectMany(i => i.Attributes))
                    .Where(a => fileReferences.Contains(a.NumericCode) && a.UpdateInstruction != S101UpdateInstruction.Delete)
                    .Select(a => a.Value.Trim())
                    .Where(v => v.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase),
            ],
        };
    }

    // ── GML (S-100 Part 10b, DatasetIdentificationInformation) ──────────

    private static ExchangeSetDatasetFacts? ReadGml(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        if (XDocument.Load(reader).Root is not { } root) return null;
        var info = root.Elements().FirstOrDefault(e => e.Name.LocalName == "DatasetIdentificationInformation");
        string? Text(string name) => NullIfEmpty(info?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value);

        var (product, edition) = Product(Text("productIdentifier"), Text("productEdition"));
        return new ExchangeSetDatasetFacts
        {
            ProductIdentifier = product,
            ProductEdition = edition,
            FileName = Text("datasetFileIdentifier"),
            EditionNumber = LeadingInteger(Text("editionNumber")),
            UpdateNumber = LeadingInteger(Text("updateNumber")),
            IssueDate = Date(Text("datasetReferenceDate")),
            BoundingBox = Envelope(root),
            FileReferences =
            [
                .. root.Descendants()
                    .Where(e => !e.HasElements && IsFileReference(e.Name.LocalName))
                    .Select(e => e.Value.Trim())
                    .Where(v => v.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase),
            ],
        };
    }

    // The dataset's own gml:boundedBy, in EPSG:4326 latitude, longitude order.
    // Corners that can't be in that order are taken as longitude first.
    private static ExchangeSets.BoundingBox? Envelope(XElement root)
    {
        var envelope = root.Elements().FirstOrDefault(e => e.Name.LocalName == "boundedBy")?.Elements().FirstOrDefault(e => e.Name.LocalName == "Envelope");
        if (Corner(envelope, "lowerCorner") is not { } lower || Corner(envelope, "upperCorner") is not { } upper) return null;
        if (Math.Abs(lower.First) > 90 || Math.Abs(upper.First) > 90)
            (lower, upper) = ((lower.Second, lower.First), (upper.Second, upper.First));
        return Box(lower.First, lower.Second, upper.First, upper.Second);

        static (double First, double Second)? Corner(XElement? envelope, string name)
        {
            var values = envelope?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
            return values.Length == 2
                && double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var first)
                && double.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var second)
                    ? (first, second)
                    : null;
        }
    }

    // ── HDF5 (S-100 Part 10c §10c-9) ────────────────────────────────────

    private static ExchangeSetDatasetFacts ReadHdf5(Stream stream)
    {
        using var file = PureHdfFile.Open(stream);
        var root = file.Root;
        var (product, edition) = Product(Text(root, "productSpecification"), null);

        DateTimeOffset? begin = null, end = null;
        double? minimum = null, maximum = null;
        var spacingUnit = Number(root, "horizontalCRS") switch
        {
            4326 => SpacingUnit.Degrees,
            (>= 32601 and <= 32660) or (>= 32701 and <= 32760) or 5041 or 5042 => SpacingUnit.Metres,
            _ => SpacingUnit.Unknown,
        };
        foreach (var instance in Instances(root))
        {
            if (Instant(Text(instance, "dateTimeOfFirstRecord")) is { } first && (begin is null || first < begin)) begin = first;
            if (Instant(Text(instance, "dateTimeOfLastRecord")) is { } last && (end is null || last > end)) end = last;
            if (spacingUnit == SpacingUnit.Unknown
                || Number(instance, "gridSpacingLatitudinal") is not { } latitudinal || latitudinal <= 0
                || Number(instance, "gridSpacingLongitudinal") is not { } longitudinal || longitudinal <= 0) continue;
            double[] spacings = [latitudinal, longitudinal];
            if (spacingUnit == SpacingUnit.Degrees)
            {
                // A degree of longitude is shortest at the highest latitude.
                var extent = Hdf5DeclaredExtent.Read(instance) ?? Hdf5DeclaredExtent.Read(root);
                double[] latitudes = extent is null ? [0, 0] : [extent.SouthLatitude, extent.NorthLatitude];
                spacings =
                [
                    latitudinal * MetresPerDegree,
                    .. latitudes.Select(l => longitudinal * MetresPerDegree * Math.Cos(double.DegreesToRadians(l))),
                ];
            }

            minimum = Math.Min(minimum ?? double.MaxValue, spacings.Min());
            maximum = Math.Max(maximum ?? 0, spacings.Max());
        }

        var box = Hdf5DeclaredExtent.Read(root);
        return new ExchangeSetDatasetFacts
        {
            ProductIdentifier = product,
            ProductEdition = edition,
            IssueDate = Date(Text(root, "issueDate")),
            IssueTime = Time(Text(root, "issueTime")),
            BoundingBox = box is null ? null : Box(box.SouthLatitude, box.WestLongitude, box.NorthLatitude, box.EastLongitude),
            TemporalBegin = begin,
            TemporalEnd = end,
            MinimumGridSpacing = minimum,
            MaximumGridSpacing = maximum,
            FileReferences = Text(root, "metadata") is { } metadata ? [metadata] : [],
        };
    }

    private enum SpacingUnit
    {
        Unknown,
        Degrees,
        Metres,
    }

    // The feature instance groups, /<Feature>/<Feature>.NN.
    private static IEnumerable<IHdf5Group> Instances(IHdf5Group root)
    {
        foreach (var name in root.GroupNames.Where(n => n != "Group_F"))
        {
            var feature = root.OpenGroup(name);
            foreach (var instance in feature.GroupNames.Where(n => n.StartsWith(name + ".", StringComparison.Ordinal)))
                yield return feature.OpenGroup(instance);
        }
    }

    private static string? Text(IHdf5Group group, string name) => Attribute(group, name, g => NullIfEmpty(g.ReadStringAttribute(name)));

    private static double? Number(IHdf5Group group, string name) => Attribute(group, name, g => (double?)g.ReadDoubleAttribute(name));

    // An attribute of an unexpected type is the HDF5 pack's to report.
    private static T? Attribute<T>(IHdf5Group group, string name, Func<IHdf5Group, T?> read)
    {
        try
        {
            return group.AttributeExists(name) ? read(group) : default;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return default;
        }
    }

    // ── Values ──────────────────────────────────────────────────────────

    /// <summary>The canonical product and its edition, from <c>S-102</c> or <c>INT.IHO.S-102.3.0.0</c>.</summary>
    private static (string? Product, string? Edition) Product(string? specification, string? edition)
    {
        edition = NullIfEmpty(edition);
        if (SpecRef.TryParse(specification, out var declared))
            return (declared.Name, edition ?? declared.Edition.ToString());
        return (SpecName.TryNormalize(specification ?? string.Empty, out var name) ? name : null, edition);
    }

    private static bool IsFileReference(string attribute)
        => attribute is "fileReference" or "pictorialRepresentation";

    private static ExchangeSets.BoundingBox? Box(double south, double west, double north, double east)
        => south is >= -90 and <= 90 && north is >= -90 and <= 90 && south <= north && double.IsFinite(west) && double.IsFinite(east)
            ? new ExchangeSets.BoundingBox { SouthBoundLatitude = south, WestBoundLongitude = west, NorthBoundLatitude = north, EastBoundLongitude = east }
            : null;

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static int? LeadingInteger(string? text)
        => int.TryParse(text?.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static DateOnly? Date(string? text) => Iso8601Text.TryParseCalendarDate(text, out var date) ? date : null;

    // A time without a zone is taken as UTC, as S100IssueTime does.
    private static TimeOnly? Time(string? text)
        => Iso8601Text.TryParseTimeOfDay(text, out var time, out var offset)
            ? TimeOnly.MinValue.Add(time - (offset ?? TimeSpan.Zero))
            : null;

    private static DateTimeOffset? Instant(string? text)
        => text is not null && Iso8601Text.TryParseDateOrDateTime(text, out var utc) ? new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)) : null;
}
