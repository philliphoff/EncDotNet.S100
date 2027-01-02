using System.Globalization;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;

namespace EncDotNet.S100.ExchangeSets.Validation;

// 98_3002: the data coverages in the exchange catalogue.
public static partial class S158Part98ExchangeSetRules
{
    // The width in degrees that the check's notes allow bounding boxes to overlap by.
    private const double OverlapTolerance = 0.01;

    private const string NoTimes = "The data coverages overlap, but the catalogue gives no temporalExtent for a dataset, so their times can't be compared.";
    private const string NoScales = "The bounding boxes overlap, but the catalogue gives no maximum display scale for a dataset.";
    private const string NoCoverage = "The bounding boxes overlap, but the catalogue gives no data coverage polygon for a dataset.";

    // S-124 Ed 2.0.0 §8.10 and S-129 Ed 2.0.0 §17.9 allow any overlap, and
    // route plans (S-421) share water by nature.
    private static readonly string[] MayOverlap = ["S-124", "S-129", "S-421"];

    private static void FindCoverageOverlaps(Run run)
    {
        var notChecked = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var cancelled = run.View.Datasets.Where(d => d.IsCancellation).Select(d => (d.ProductIdentifier, d.SeriesName)).ToHashSet();
        var products = run.View.Datasets
            .Where(d => !d.IsUpdate && !d.IsCancellation && !cancelled.Contains((d.ProductIdentifier, d.SeriesName)))
            .Where(d => d.FileName.Length > 0 && d.ProductIdentifier is { } p && !MayOverlap.Contains(p, StringComparer.OrdinalIgnoreCase))
            .GroupBy(d => d.ProductIdentifier ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        foreach (var product in products)
        {
            // The later issued dataset is the one to look at first, as in S158Part98Rules.
            var datasets = product
                .OrderByDescending(d => d.IssueDate).ThenByDescending(d => d.FileName, StringComparer.Ordinal)
                .Select(d => new CataloguedDataset(d)).ToList();
            for (var i = 0; i < datasets.Count; i++)
            {
                for (var j = i + 1; j < datasets.Count; j++)
                {
                    if (datasets[i].Record.SeriesName != datasets[j].Record.SeriesName)
                    {
                        Compare(run, product.Key, datasets[i], datasets[j], notChecked);
                    }
                }
            }
        }

        foreach (var (reason, files) in notChecked)
        {
            run.NotChecked(reason, [.. files]);
        }
    }

    private static void Compare(Run run, string product, CataloguedDataset subject, CataloguedDataset other, SortedDictionary<string, SortedSet<string>> notChecked)
    {
        if (!Meet(subject.Bounds, other.Bounds))
        {
            return;
        }

        // Successive forecasts may overlap, so only the same period counts.
        var isForecast = product.ToUpperInvariant() is "S-104" or "S-111";
        var timesKnown = !isForecast || (subject.HasPeriod && other.HasPeriod);
        if (timesKnown && (isForecast ? !subject.HasSamePeriod(other) : !subject.SharesTime(other)))
        {
            return;
        }

        var isBathymetry = product.Equals("S-102", StringComparison.OrdinalIgnoreCase);
        var isGrid = isBathymetry || isForecast;
        Geometry? shared = null;
        foreach (var (a, b) in from a in subject.Coverages from b in other.Coverages where Meet(a.Bounds, b.Bounds) select (a, b))
        {
            string? unknown = null;
            if (isBathymetry && (a.Maximum is null || b.Maximum is null)) unknown = NoScales;
            else if (!isGrid && (a.IsBox || b.IsBox)) unknown = NoCoverage;
            else if (isBathymetry ? a.Maximum != b.Maximum : !a.Scales.Overlaps(b.Scales)) continue;

            // Taking half the tolerance off each side leaves nothing of a
            // narrower overlap.
            var overlap = a.Area.Intersection(b.Area);
            if (overlap.Buffer(-OverlapTolerance / 2).IsEmpty)
            {
                continue;
            }

            if ((unknown ?? (timesKnown ? null : NoTimes)) is { } reason)
            {
                if (!notChecked.TryGetValue(reason, out var files))
                {
                    notChecked[reason] = files = new SortedSet<string>(StringComparer.Ordinal);
                }

                files.Add(subject.Record.FileName);
                files.Add(other.Record.FileName);
                continue;
            }

            shared = shared is null ? overlap : shared.Union(overlap);
        }

        if (shared is null)
        {
            return;
        }

        var box = shared.EnvelopeInternal;
        run.Report(
            subject.Record.FileName,
            isForecast
                ? (ValidationMessage)$"The catalogue's data coverages of {subject.Record.FileName} and {other.Record.FileName} overlap by up to {box.Height:0.###}° of latitude and {box.Width:0.###}° of longitude for the same period. {product} datasets for the same scales mustn't overlap."
                : $"The catalogue's data coverages of {subject.Record.FileName} and {other.Record.FileName} overlap by up to {box.Height:0.###}° of latitude and {box.Width:0.###}° of longitude. {product} datasets for the same scales mustn't overlap.",
            new BoundingBox { SouthBoundLatitude = box.MinY, WestBoundLongitude = box.MinX, NorthBoundLatitude = box.MaxY, EastBoundLongitude = box.MaxX },
            other.Record);
    }

    private static bool Meet(Envelope a, Envelope b) =>
        Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > OverlapTolerance
        && Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > OverlapTolerance;

    /// <summary>A data coverage. <see cref="IsBox"/> marks the dataset's bounding box, standing in for one.</summary>
    private sealed record Coverage(Geometry Area, bool IsBox, int? Minimum, int? Optimum, int? Maximum)
    {
        public Envelope Bounds => Area.EnvelopeInternal;

        public ScaleRange Scales => ScaleRange.Of(Minimum, Optimum, Maximum);
    }

    /// <summary>A dataset's coverages and period, as its discovery metadata gives them (S-100 Part 17 §17-4.5).</summary>
    private sealed class CataloguedDataset
    {
        public CataloguedDataset(ExchangeSetRecord record)
        {
            Record = record;
            var extent = ExchangeSetRecord.Child(record.Element, "temporalExtent");
            Begin = ExchangeSetText.Instant(ExchangeSetRecord.Child(extent, "timeInstantBegin")?.Value.Trim());
            End = ExchangeSetText.Instant(ExchangeSetRecord.Child(extent, "timeInstantEnd")?.Value.Trim());

            var box = ExchangeCatalogueReader.ReadBoundingBox(ExchangeSetRecord.Child(record.Element, "boundingBox"));
            var boxArea = box is null ? null : GeometryFactory.Default.ToGeometry(new Envelope(
                box.WestBoundLongitude, box.EastBoundLongitude, box.SouthBoundLatitude, box.NorthBoundLatitude));
            var coverages = record.Element.Elements().Where(e => e.Name.LocalName == "dataCoverage").ToList();
            foreach (var coverage in coverages)
            {
                var polygon = ExchangeSetRecord.Child(coverage, "boundingPolygon") is { } element ? AreaOf(S158Part100ExchangeSetRules.ReadPolygon(element)) : null;
                if ((polygon ?? boxArea) is { } area)
                {
                    Coverages.Add(new Coverage(area, polygon is null, Scale("minimumDisplayScale"), Scale("optimumDisplayScale"), Scale("maximumDisplayScale")));
                }

                int? Scale(string name) =>
                    int.TryParse(ExchangeSetRecord.Child(coverage, name)?.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var scale) ? scale : null;
            }

            if (coverages.Count == 0 && boxArea is not null)
            {
                Coverages.Add(new Coverage(boxArea, IsBox: true, null, null, null));
            }

            foreach (var coverage in Coverages)
            {
                Bounds.ExpandToInclude(coverage.Bounds);
            }
        }

        public ExchangeSetRecord Record { get; }

        public List<Coverage> Coverages { get; } = [];

        public Envelope Bounds { get; } = new();

        public DateTimeOffset? Begin { get; }

        public DateTimeOffset? End { get; }

        public bool HasPeriod => Begin is not null || End is not null;

        public bool HasSamePeriod(CataloguedDataset other) => Begin == other.Begin && End == other.End;

        // Periods that only meet don't overlap. An open end reaches every time.
        public bool SharesTime(CataloguedDataset other) =>
            HasSamePeriod(other)
            || ((Begin is null || other.End is null || Begin < other.End) && (other.Begin is null || End is null || other.Begin < End));

        // A polygon that isn't a polygon, or isn't closed, is 100_0318 to 100_0321.
        private static Geometry? AreaOf(S158Part100ExchangeSetRules.CoveragePolygon polygon)
        {
            if (polygon.Exterior is not { Problem: null } exterior || polygon.Interiors.Any(r => r.Problem is not null))
            {
                return null;
            }

            var area = new Polygon(new LinearRing([.. exterior.Positions]), [.. polygon.Interiors.Select(r => new LinearRing([.. r.Positions]))]);
            return area.IsValid ? area : GeometryFixer.Fix(area);
        }
    }
}
