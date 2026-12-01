using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// The parts of a BAG's ISO 19115/19139 XML metadata (<c>/BAG_root/metadata</c>)
/// the reader uses, matched by local name so any namespace prefix (or the
/// pre-1.5 <c>smXML</c> profile's unqualified names) is accepted.
/// </summary>
internal sealed class BagMetadata
{
    public int? Rows { get; private init; }

    public int? Columns { get; private init; }

    public double? RowResolution { get; private init; }

    public double? ColumnResolution { get; private init; }

    /// <summary>The south-west and north-east cell centres, from <c>gmd:cornerPoints</c>.</summary>
    public (double X1, double Y1, double X2, double Y2)? Corners { get; private init; }

    public BagReferenceSystem? Horizontal { get; private init; }

    public BagReferenceSystem? Vertical { get; private init; }

    /// <summary>A vertical datum name from the pre-1.5 profile's <c>verticalDatum</c> element.</summary>
    public string? LegacyVerticalDatum { get; private init; }

    /// <summary>The pre-1.5 profile's <c>transformationDimensionDescription</c>, which can hold <c>EPSG=nnnn</c>.</summary>
    public string? TransformationDimensionDescription { get; private init; }

    /// <summary>The citation date, else the date stamp, as <c>yyyyMMdd</c>.</summary>
    public string? Date { get; private init; }

    /// <summary>Parses the XML.</summary>
    /// <exception cref="XmlException">The text isn't well-formed XML.</exception>
    public static BagMetadata Parse(string xml)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var document = XDocument.Load(reader);
        var root = document.Root ?? throw new XmlException("The metadata has no root element.");

        var georectified = Descendant(root, "MD_Georectified");
        int? rows = null;
        int? columns = null;
        double? rowResolution = null;
        double? columnResolution = null;
        if (georectified is not null)
        {
            foreach (var dimension in Descendants(georectified, "MD_Dimension"))
            {
                var nameElement = Child(dimension, "dimensionName");
                var name = nameElement is null
                    ? null
                    : Descendant(nameElement, "MD_DimensionNameTypeCode")?.Attribute("codeListValue")?.Value ?? Text(nameElement);
                int? size = ParseInt(Text(Child(dimension, "dimensionSize")));
                double? resolution = ParseDouble(Text(Child(dimension, "resolution")));
                switch (name?.Trim().ToLowerInvariant())
                {
                    case "row":
                        rows = size;
                        rowResolution = resolution;
                        break;
                    case "column":
                        columns = size;
                        columnResolution = resolution;
                        break;
                }
            }
        }

        var referenceSystems = Descendants(root, "referenceSystemInfo").ToList();
        var legacyDatum = Descendant(root, "verticalDatum") is { } verticalDatum
            ? Text(Descendant(verticalDatum, "code") ?? verticalDatum)
            : null;

        return new BagMetadata
        {
            Rows = rows,
            Columns = columns,
            RowResolution = rowResolution,
            ColumnResolution = columnResolution,
            Corners = georectified is null ? null : ParseCorners(Descendant(georectified, "cornerPoints")),
            Horizontal = referenceSystems.Count > 0 ? ReferenceSystem(referenceSystems[0]) : null,
            Vertical = referenceSystems.Count > 1 ? ReferenceSystem(referenceSystems[1]) : null,
            LegacyVerticalDatum = string.IsNullOrWhiteSpace(legacyDatum) ? null : legacyDatum,
            TransformationDimensionDescription = Text(georectified is null ? null : Child(georectified, "transformationDimensionDescription")),
            Date = ParseDate(CitationDate(root)) ?? ParseDate(Text(Child(root, "dateStamp"))),
        };
    }

    private static BagReferenceSystem? ReferenceSystem(XElement info)
    {
        var code = Text(Descendant(info, "code"));
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var codeSpace = Text(Descendant(info, "codeSpace"));
        return new BagReferenceSystem(string.IsNullOrWhiteSpace(codeSpace) ? null : codeSpace, code);
    }

    private static string? CitationDate(XElement root)
    {
        var identification = Descendant(root, "identificationInfo");
        var citationDate = identification is null ? null : Descendant(identification, "CI_Date");
        return citationDate is null ? null : Text(Child(citationDate, "date"));
    }

    private static (double, double, double, double)? ParseCorners(XElement? cornerPoints)
    {
        if (cornerPoints is null)
        {
            return null;
        }

        if (Descendant(cornerPoints, "coordinates") is { } coordinates)
        {
            // GML 2 coordinates: tuples separated by ts, values by cs ("x,y x,y").
            string cs = coordinates.Attribute("cs")?.Value is { Length: > 0 } c ? c : ",";
            string ts = coordinates.Attribute("ts")?.Value is { Length: > 0 } t ? t : " ";
            var tuples = coordinates.Value.Trim().Split(ts, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tuples.Length == 2 &&
                ParsePair(tuples[0], cs) is { } lowerLeft &&
                ParsePair(tuples[1], cs) is { } upperRight)
            {
                return (lowerLeft.X, lowerLeft.Y, upperRight.X, upperRight.Y);
            }

            return null;
        }

        // GML 3 positions: two gml:pos elements, "x y".
        var positions = Descendants(cornerPoints, "pos").Select(p => ParsePair(p.Value.Trim(), " ")).ToList();
        return positions is [{ } first, { } second] ? (first.X, first.Y, second.X, second.Y) : null;
    }

    private static (double X, double Y)? ParsePair(string text, string separator)
    {
        var parts = text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && ParseDouble(parts[0]) is { } x && ParseDouble(parts[1]) is { } y ? (x, y) : null;
    }

    private static string? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        string[] formats = ["yyyy-MM-dd", "yyyyMMdd"];
        foreach (var candidate in (string[])[trimmed.Length >= 10 ? trimmed[..10] : trimmed, trimmed.Length >= 8 ? trimmed[..8] : trimmed])
        {
            if (DateOnly.TryParseExact(candidate, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static int? ParseInt(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

    private static double? ParseDouble(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : null;

    private static string? Text(XElement? element) => element?.Value.Trim();

    private static XElement? Child(XElement element, string localName) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static XElement? Descendant(XElement element, string localName) =>
        element.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);

    private static IEnumerable<XElement> Descendants(XElement element, string localName) =>
        element.Descendants().Where(e => e.Name.LocalName == localName);
}
