using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Valid;

namespace EncDotNet.S100.ExchangeSets.Validation;

// S-100 Part 17 §17-4.5 to §17-4.9: data coverage polygons, contacts, locales,
// maintenance frequency and temporal extents.
public static partial class S158Part100ExchangeSetRules
{
    private const string Epsg4326Uri = "http://www.opengis.net/def/crs/EPSG/0/4326";

    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> MetadataRules() =>
    [
        // Only a polygon whose rings can be read has a geometry to test.
        PolygonCheck("100_0294", "Data coverage polygons are valid geometry", polygon =>
            polygon.Structure is null && polygon.Exterior?.Problem is null && polygon.Interiors.All(r => r.Problem is null)
                ? GeometryProblem(polygon)
                : null),

        PartyCheck("100_0295", "Individuals in contacts have a name, position or identifier", party =>
            party.Name.LocalName == "CI_Individual" && !HasAny(party, "name", "positionName", "partyIdentifier")
                ? (ValidationMessage)$"an individual has no name, positionName or partyIdentifier"
                : null),

        PartyCheck("100_0297", "Organisations in contacts have a name or identifier", party =>
            party.Name.LocalName == "CI_Organisation" && !HasAny(party, "name", "positionName", "partyIdentifier")
                ? (ValidationMessage)$"an organisation has no name, positionName or partyIdentifier"
                : null),

        // The contact of a member of an organisation is enough for both.
        PartyCheck("100_0298", "Contacts say how to reach them", party =>
            party.Parent?.Name.LocalName != "individual"
            && !party.Descendants().Where(e => e.Name.LocalName == "CI_Contact").Any(c => HasAny(c, "phone", "address", "onlineResource", "contactInstructions"))
                ? party.Name.LocalName == "CI_Individual"
                    ? (ValidationMessage)$"an individual has no phone, address, online resource or contact instructions"
                    : $"an organisation has no phone, address, online resource or contact instructions"
                : null),

        Check("100_0305", "Locales use ISO 639-2 language codes", (view, rule) => ElementFindings(view, rule, "LanguageCode",
            language => ((string?)language.Attribute("codeListValue"))?.Trim() is var code && Iso639LanguageCodes.Contains(code ?? string.Empty)
                ? null
                : (ValidationMessage)$"the language code '{code}' isn't an ISO 639-2/T code",
            inLocale: true)),

        Check("100_0306", "Locale ids are unique",
            (view, rule) => (view.Root?.Descendants() ?? [])
                .Where(e => e.Name.LocalName == "PT_Locale")
                .Select(e => ((string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id"))?.Trim())
                .Where(id => !string.IsNullOrEmpty(id))
                .GroupBy(id => id, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => rule.On(view, $"{g.Count()} locales in the exchange catalogue have the id '{g.Key}'."))),

        DurationCheck("100_0307", "Fractional seconds in a maintenance frequency have digits after the point", DurationFault.Fraction,
            (record, duration) => $"{record.Label} has the maintenance frequency '{duration}', which has a decimal point in its seconds with no digit after it."),
        DurationCheck("100_0308", "A maintenance frequency has at least one number and its designator", DurationFault.Component,
            (record, duration) => $"{record.Label} has the maintenance frequency '{duration}', which isn't made of numbers that each have a designator (PnYnMnDTnHnMnS)."),
        DurationCheck("100_0309", "A maintenance frequency has T only before a time", DurationFault.TimeDesignator,
            (record, duration) => $"{record.Label} has the maintenance frequency '{duration}', which must have the designator T if, and only if, it has hours, minutes or seconds."),
        DurationCheck("100_0310", "A maintenance frequency starts with P", DurationFault.PeriodDesignator,
            (record, duration) => $"{record.Label} has the maintenance frequency '{duration}', which doesn't start with the designator P."),
        DurationCheck("100_0311", "A maintenance frequency is more than zero", DurationFault.NotPositive,
            (record, duration) => $"{record.Label} has the maintenance frequency '{duration}', which must be more than zero."),

        CheckRecords("100_0312", "A maintenance frequency isn't finer than the issue date and time",
            (_, record) => record.Kind == ExchangeSetRecordKind.Dataset && record.Text("issueTime") is null
                && MaintenanceFrequencies(record).FirstOrDefault(d => FaultOf(d) == DurationFault.None && d.Contains('T')) is { } duration
                    ? (ValidationMessage)$"{record.Label} is maintained every {duration}, which has a time part, but has no issueTime to count from."
                    : null),

        CheckRecords("100_0316", "Temporal extents begin before they end",
            (_, record) => record.Element.Descendants().Where(e => e.Name.LocalName == "temporalExtent")
                .Select(e => (Begin: ExchangeSetText.Instant(ExchangeSetRecord.Child(e, "timeInstantBegin")?.Value.Trim()),
                    End: ExchangeSetText.Instant(ExchangeSetRecord.Child(e, "timeInstantEnd")?.Value.Trim())))
                .Where(e => e.Begin >= e.End)
                .Select(e => (ValidationMessage)$"{record.Label} has a temporal extent that begins at {Iso(e.Begin)}, which isn't before its end, {Iso(e.End)}.")
                .FirstOrDefault()),

        PolygonCheck("100_0318", "Data coverages are one polygon of linear rings", polygon => polygon.Structure),
        PolygonCheck("100_0319", "Data coverage polygons use EPSG:4326",
            polygon => polygon.Element is not { } element || (string?)element.Attribute("srsName") is var srs && srs?.Trim() == Epsg4326Uri
                ? null
                : srs is null
                    ? (ValidationMessage)$"has no srsName; it must be {Epsg4326Uri}"
                    : $"has the srsName '{srs}'; it must be {Epsg4326Uri}"),
        PolygonCheck("100_0320", "Exterior rings are closed and have at least four positions",
            polygon => polygon.Exterior?.Problem is { } problem ? (ValidationMessage)$"has an exterior ring that {problem}" : null),
        PolygonCheck("100_0321", "Interior rings are closed and have at least four positions",
            polygon => polygon.Interiors.Select(r => r.Problem).FirstOrDefault(p => p is not null) is { } problem ? (ValidationMessage)$"has an interior ring that {problem}" : null),
        PolygonCheck("100_0322", "Data coverage polygons have a gml:id",
            polygon => polygon.Element is not { } element || element.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value is var id
                && id is not null && NcName().IsMatch(id)
                    ? null
                    : id is null ? (ValidationMessage)$"has no gml:id" : $"has the gml:id '{id}', which isn't a valid XML id"),
    ];

    private static string Iso(DateTimeOffset? instant) => instant?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? string.Empty;

    private static bool HasAny(XElement element, params string[] names)
        => element.Elements().Any(e => names.Contains(e.Name.LocalName, StringComparer.Ordinal) && (e.HasElements || !string.IsNullOrWhiteSpace(e.Value)) && (e.Name.LocalName is not ("name" or "positionName") || !string.IsNullOrWhiteSpace(e.Value)));

    // ── Contacts ────────────────────────────────────────────────────────

    private static IValidationRule<ExchangeSetValidationView> PartyCheck(string checkId, string description, Func<XElement, ValidationMessage?> problem)
        => Check(checkId, description, (view, rule) => ElementFindings(view, rule, null,
            e => e.Name.LocalName is "CI_Individual" or "CI_Organisation" ? problem(e) : null, inLocale: false));

    // One finding per record (or for the catalogue's own metadata) and problem.
    private static IEnumerable<ValidationFinding> ElementFindings(
        ExchangeSetValidationView view, Rule rule, string? name, Func<XElement, ValidationMessage?> problem, bool inLocale)
    {
        if (view.Root is not { } root) yield break;
        var records = view.Records.Select(r => r.Element).ToHashSet();
        foreach (var message in Problems(root.Elements().Where(e => !e.DescendantsAndSelf().Any(records.Contains))))
            yield return rule.On(view, $"In the exchange catalogue's own metadata, {message}.");
        foreach (var record in view.Records)
        {
            foreach (var message in Problems(record.Element.Elements()))
                yield return rule.On(record, $"{record.Label}: {message}.");
        }

        IEnumerable<ValidationMessage> Problems(IEnumerable<XElement> elements) => elements
            .Where(e => !inLocale || e.Name.LocalName is "defaultLocale" or "otherLocale")
            .SelectMany(e => e.DescendantsAndSelf())
            .Where(e => name is null || e.Name.LocalName == name)
            .Select(problem)
            .OfType<ValidationMessage>()
            .Distinct();
    }

    // ── Maintenance frequency (S-100 Part 17 §17-4.9) ───────────────────

    private enum DurationFault
    {
        None,
        PeriodDesignator,
        NotPositive,
        Fraction,
        TimeDesignator,
        Component,
    }

    private static IValidationRule<ExchangeSetValidationView> DurationCheck(string checkId, string description, DurationFault fault, Func<ExchangeSetRecord, string, ValidationMessage> problem)
        => CheckRecords(checkId, description, (_, record) =>
            MaintenanceFrequencies(record).FirstOrDefault(d => FaultOf(d) == fault) is { } duration
                ? problem(record, duration)
                : null);

    private static IEnumerable<string> MaintenanceFrequencies(ExchangeSetRecord record)
        => record.Element.Descendants().Where(e => e.Name.LocalName == "userDefinedMaintenanceFrequency").Select(e => e.Value.Trim());

    /// <summary>The one thing wrong with an xs:duration, so a value gives one finding.</summary>
    private static DurationFault FaultOf(string duration)
    {
        if (duration.StartsWith('-')) return DurationFault.NotPositive;
        if (!duration.StartsWith('P')) return DurationFault.PeriodDesignator;
        if (EmptyFraction().IsMatch(duration)) return DurationFault.Fraction;
        if (Duration().Match(duration) is { Success: true } match)
        {
            var numbers = match.Groups.Values.Skip(1).Where(g => g.Success).Select(g => g.Value).ToList();
            var time = duration.IndexOf('T', StringComparison.Ordinal);
            if (time >= 0 && time == duration.Length - 1) return numbers.Count == 0 ? DurationFault.Component : DurationFault.TimeDesignator;
            if (numbers.Count == 0) return DurationFault.Component;
            return numbers.All(n => n.All(c => c is '0' or '.')) ? DurationFault.NotPositive : DurationFault.None;
        }

        return DurationWithoutTimeDesignator().IsMatch(duration) ? DurationFault.TimeDesignator : DurationFault.Component;
    }

    [GeneratedRegex(@"\AP(?:([0-9]+)Y)?(?:([0-9]+)M)?(?:([0-9]+)D)?(?:T(?:([0-9]+)H)?(?:([0-9]+)M)?(?:([0-9]+(?:\.[0-9]+)?)S)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(@"\AP(?:[0-9]+Y)?(?:[0-9]+M)?(?:[0-9]+D)?(?:[0-9]+H)?(?:[0-9]+M)?(?:[0-9]+(?:\.[0-9]+)?S)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DurationWithoutTimeDesignator();

    [GeneratedRegex(@"[0-9]*\.S", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyFraction();

    // ── Data coverage polygons (S-100 Part 17 §17-4.5) ──────────────────

    internal sealed record Ring(IReadOnlyList<Coordinate> Positions, ValidationMessage? Problem);

    /// <summary>A data coverage polygon. <see cref="Structure"/> says why it isn't one GML polygon of linear rings.</summary>
    internal sealed record CoveragePolygon(XElement? Element, ValidationMessage? Structure, Ring? Exterior, IReadOnlyList<Ring> Interiors);

    private static IValidationRule<ExchangeSetValidationView> PolygonCheck(string checkId, string description, Func<CoveragePolygon, ValidationMessage?> problem)
        => Check(checkId, description, (view, rule) => view.Datasets.SelectMany(record => record.Element.Elements()
            .Where(e => e.Name.LocalName == "dataCoverage")
            .Select((coverage, i) => (Number: i + 1, Polygon: ExchangeSetRecord.Child(coverage, "boundingPolygon")))
            .Where(c => c.Polygon is not null)
            .SelectMany(c => c.Polygon is { } element && problem(ReadPolygon(element)) is { } found
                ? [rule.On(record, $"{record.Label}: the polygon of data coverage {c.Number} {found}.")]
                : Array.Empty<ValidationFinding>())));

    internal static CoveragePolygon ReadPolygon(XElement boundingPolygon)
    {
        // The wrappers are the ISO 19115-3 gex:EX_BoundingPolygon and gex:polygon.
        var geometries = boundingPolygon.Descendants()
            .Where(e => e.Name.NamespaceName.StartsWith("http://www.opengis.net/gml", StringComparison.Ordinal))
            .Where(e => e.Parent?.Name.NamespaceName.StartsWith("http://www.opengis.net/gml", StringComparison.Ordinal) != true)
            .ToList();
        if (geometries is not [{ Name.LocalName: "Polygon" } polygon])
        {
            return new CoveragePolygon(null, geometries.Count switch
            {
                0 => (ValidationMessage)$"isn't a GML Polygon",
                1 => $"is a GML {geometries[0].Name.LocalName}, not a Polygon",
                _ => $"has {geometries.Count} GML geometries, not one Polygon",
            }, null, []);
        }

        var exteriors = polygon.Elements().Where(e => e.Name.LocalName == "exterior").ToList();
        var interiors = polygon.Elements().Where(e => e.Name.LocalName == "interior").ToList();
        var structure = exteriors.Count != 1
            ? (ValidationMessage)$"has {exteriors.Count} exterior rings, not one"
            : exteriors.Concat(interiors).Any(e => e.Elements().ToList() is not [{ Name.LocalName: "LinearRing" }])
                ? (ValidationMessage)$"has a ring that isn't a GML LinearRing"
                : null;
        return structure is null
            ? new CoveragePolygon(polygon, null, ReadRing(exteriors[0]), [.. interiors.Select(ReadRing)])
            : new CoveragePolygon(polygon, structure, null, []);
    }

    private static Ring ReadRing(XElement boundary)
    {
        var numbers = new List<double>();
        foreach (var text in boundary.Descendants().Where(e => e.Name.LocalName is "pos" or "posList")
            .SelectMany(e => e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                return new Ring([], $"has the coordinate '{text}', which isn't a number");
            numbers.Add(number);
        }

        if (numbers.Count % 2 != 0) return new Ring([], $"has an odd number of coordinates");

        // The order of the axes doesn't matter to any test here.
        var positions = numbers.Chunk(2).Select(p => new Coordinate(p[1], p[0])).ToList();
        return new Ring(positions, positions.Count < 4
            ? (ValidationMessage)$"has {positions.Count} positions; a ring needs at least 4"
            : !positions[0].Equals2D(positions[^1]) ? (ValidationMessage)$"isn't closed: its first and last positions differ" : null);
    }

    // Level 3a surfaces have simple rings, interiors inside the exterior and
    // no overlaps (S-100 Part 7 §7-5.3): the OGC rules for a valid polygon.
    private static ValidationMessage? GeometryProblem(CoveragePolygon polygon)
    {
        if (polygon.Exterior is not { } exterior) return null;
        var geometry = new Polygon(new LinearRing([.. exterior.Positions]), [.. polygon.Interiors.Select(r => new LinearRing([.. r.Positions]))]);
        var error = new IsValidOp(geometry).ValidationError;
        return error is null
            ? null
            : (ValidationMessage)$"isn't valid geometry: {error.Message.ToLowerInvariant()} near {error.Coordinate?.Y:0.######}, {error.Coordinate?.X:0.######}";
    }

    [GeneratedRegex(@"\A[\p{L}_][\p{L}\p{Nd}\p{Mn}\p{Mc}._-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NcName();
}
