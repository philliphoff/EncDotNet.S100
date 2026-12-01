using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EncDotNet.S100.Datasets.S102.Writing;

namespace EncDotNet.S100.Datasets.S102.Bag;

/// <summary>
/// Identifies the EPSG code of a BAG's horizontal reference system and the
/// S-100 vertical datum of its vertical one, refusing (returning
/// <c>null</c>) whenever the definition doesn't identify one.
/// </summary>
internal static partial class BagReferenceSystems
{
    private const int EpsgWgs84 = 4326;
    private const int EpsgNad83 = 4269;
    private const int EpsgEtrs89 = 4258;

    private enum GeodeticDatum
    {
        Wgs84,
        Nad83,
        Etrs89,
    }

    /// <summary>
    /// The horizontal CRS's EPSG code: a stated EPSG code, the top-level
    /// <c>AUTHORITY</c> or <c>ID</c> of WKT, or a geographic CRS or
    /// standard UTM zone on WGS 84, NAD83 or ETRS89 recognised from WKT or
    /// a PROJ string; else the pre-1.5 <c>EPSG=nnnn</c> description.
    /// </summary>
    public static int? ResolveHorizontal(BagReferenceSystem? system, string? transformationDimensionDescription)
    {
        if (system is not null && ResolveDefinition(system) is { } code)
        {
            return code;
        }

        // Pre-1.5 metadata: "EPSG=26918" (libbag's decodeReferenceSystemInfoFromSpatial).
        if (transformationDimensionDescription is { } description &&
            description.StartsWith("EPSG", StringComparison.OrdinalIgnoreCase) &&
            description.IndexOf('=') is >= 0 and var equals &&
            ParseCode(description[(equals + 1)..]) is { } legacy)
        {
            return legacy;
        }

        return null;
    }

    /// <summary>
    /// The S-100 vertical datum code that the vertical reference system's
    /// names (the <c>VERT_CS</c> or <c>VERTCRS</c> name and its datum's
    /// name, or the definition itself when it isn't WKT) resolve to through
    /// <see cref="S102VerticalDatumNames"/>; <c>null</c> when none resolves
    /// or two resolve to different datums. EPSG codes aren't mapped.
    /// </summary>
    public static int? ResolveVertical(BagReferenceSystem? system, string? legacyDatumName)
    {
        var names = new List<string>();
        if (system is not null && !IsEpsg(system.Type))
        {
            var definition = system.Definition.Trim();
            if (WktNode.TryParse(definition) is { } wkt)
            {
                if (wkt.Name is { } crsName)
                {
                    names.Add(crsName);
                }

                foreach (var datum in wkt.Descendants().Where(n => n.Keyword is "VERT_DATUM" or "VDATUM" or "VERTICALDATUM"))
                {
                    if (datum.Name is { } datumName)
                    {
                        names.Add(datumName);
                    }
                }
            }
            else
            {
                names.Add(definition);
            }
        }

        if (legacyDatumName is not null)
        {
            names.Add(legacyDatumName);
        }

        var codes = new HashSet<int>();
        foreach (var name in names)
        {
            // A bare number is an EPSG or other code, not an S-100 one.
            if (!name.Trim().All(char.IsAsciiDigit) && S102VerticalDatumNames.TryResolve(name, out int code))
            {
                codes.Add(code);
            }
        }

        return codes.Count == 1 ? codes.Single() : null;
    }

    private static int? ResolveDefinition(BagReferenceSystem system)
    {
        var definition = system.Definition.Trim();
        if (EpsgCode().Match(definition) is { Success: true } match)
        {
            return ParseCode(match.Groups["code"].Value);
        }

        if (definition.Contains("+proj=", StringComparison.OrdinalIgnoreCase))
        {
            return FromProj(definition);
        }

        return WktNode.TryParse(definition) is { } wkt ? FromWkt(wkt) : null;
    }

    private static int? FromWkt(WktNode crs)
    {
        if (TopLevelEpsg(crs) is { } code)
        {
            return code;
        }

        bool geographic = crs.Keyword is "GEOGCS" or "GEOGCRS" or "GEODCRS" or "GEOGRAPHICCRS";
        bool projected = crs.Keyword is "PROJCS" or "PROJCRS" or "PROJECTEDCRS";
        if (!geographic && !projected)
        {
            return null;
        }

        var datumNode = crs.Descendants().FirstOrDefault(n => n.Keyword is "DATUM" or "GEODETICDATUM" or "TRF" or "ENSEMBLE");
        if (datumNode?.Name is not { } datumName || IdentifyDatum(datumName) is not { } datum)
        {
            return null;
        }

        if (geographic)
        {
            return GeographicCode(datum);
        }

        var method = crs.Descendants().FirstOrDefault(n => n.Keyword is "PROJECTION" or "METHOD")?.Name;
        if (method is null || Normalize(method) != "transversemercator")
        {
            return null;
        }

        var parameters = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var parameter in crs.Descendants().Where(n => n.Keyword is "PARAMETER" or "PARAM"))
        {
            if (parameter.Name is { } name && parameter.Values.Count > 1 && parameter.Values[1] is string text &&
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                parameters[Normalize(name)] = value;
            }
        }

        return Get(parameters, "latitudeoforigin", "latitudeofnaturalorigin") is { } latitude &&
            Get(parameters, "centralmeridian", "longitudeofnaturalorigin") is { } meridian &&
            Get(parameters, "scalefactor", "scalefactoratnaturalorigin") is { } scale &&
            Get(parameters, "falseeasting") is { } falseEasting &&
            Get(parameters, "falsenorthing") is { } falseNorthing
            ? UtmCode(datum, latitude, meridian, scale, falseEasting, falseNorthing)
            : null;
    }

    private static int? FromProj(string definition)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in definition.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!token.StartsWith('+'))
            {
                continue;
            }

            var parts = token[1..].Split('=', 2);
            parameters[parts[0]] = parts.Length > 1 ? parts[1] : string.Empty;
        }

        if (!parameters.TryGetValue("datum", out var datumName) || IdentifyDatum(datumName) is not { } datum)
        {
            return null;
        }

        switch (parameters.GetValueOrDefault("proj")?.ToLowerInvariant())
        {
            case "longlat" or "latlong" or "lonlat" or "latlon":
                return GeographicCode(datum);
            case "utm" when int.TryParse(parameters.GetValueOrDefault("zone"), NumberStyles.None, CultureInfo.InvariantCulture, out int zone):
                bool south = parameters.ContainsKey("south");
                return UtmCode(datum, 0, (6 * zone) - 183, 0.9996, 500_000, south ? 10_000_000 : 0);
            default:
                return null;
        }
    }

    private static int GeographicCode(GeodeticDatum datum) => datum switch
    {
        GeodeticDatum.Wgs84 => EpsgWgs84,
        GeodeticDatum.Nad83 => EpsgNad83,
        _ => EpsgEtrs89,
    };

    /// <summary>The EPSG code of a standard UTM zone (EPSG 326zz/327zz, 269zz, 258zz), or <c>null</c>.</summary>
    private static int? UtmCode(GeodeticDatum datum, double latitudeOfOrigin, double centralMeridian, double scale, double falseEasting, double falseNorthing)
    {
        double zoneValue = (centralMeridian + 183) / 6;
        int zone = (int)Math.Round(zoneValue);
        bool standard = latitudeOfOrigin == 0 && Math.Abs(scale - 0.9996) < 1e-9 && falseEasting == 500_000 &&
            Math.Abs(zoneValue - zone) < 1e-9 && zone is >= 1 and <= 60;
        if (!standard)
        {
            return null;
        }

        return (datum, falseNorthing) switch
        {
            (GeodeticDatum.Wgs84, 0) => 32600 + zone,
            (GeodeticDatum.Wgs84, 10_000_000) => 32700 + zone,
            (GeodeticDatum.Nad83, 0) when zone <= 23 => 26900 + zone,
            (GeodeticDatum.Etrs89, 0) when zone is >= 28 and <= 38 => 25800 + zone,
            _ => null,
        };
    }

    private static GeodeticDatum? IdentifyDatum(string name) => Normalize(name) switch
    {
        "wgs84" or "wgs1984" or "dwgs1984" or "worldgeodeticsystem1984" or "worldgeodeticsystem1984ensemble" => GeodeticDatum.Wgs84,
        "nad83" or "northamericandatum1983" or "dnorthamerican1983" => GeodeticDatum.Nad83,
        "etrs89" or "europeanterrestrialreferencesystem1989" or "europeanterrestrialreferencesystem1989ensemble" or "detrs1989" => GeodeticDatum.Etrs89,
        _ => null,
    };

    private static int? TopLevelEpsg(WktNode crs)
    {
        foreach (var child in crs.Children.Where(n => n.Keyword is "AUTHORITY" or "ID"))
        {
            if (child.Name is { } authority && authority.Equals("EPSG", StringComparison.OrdinalIgnoreCase) &&
                child.Values.Count > 1 && child.Values[1] is string code)
            {
                return ParseCode(code);
            }
        }

        return null;
    }

    private static double? Get(Dictionary<string, double> parameters, params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out double value))
            {
                return value;
            }
        }

        return null;
    }

    private static bool IsEpsg(string? type) => type?.Trim().Equals("EPSG", StringComparison.OrdinalIgnoreCase) == true;

    private static int? ParseCode(string text) =>
        int.TryParse(text.Trim().Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out int code) && code > 0 ? code : null;

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    // "26918", "EPSG:26918", "EPSG::26918" or "urn:ogc:def:crs:EPSG::26918".
    [GeneratedRegex(@"^(?:urn:ogc:def:crs:)?(?:EPSG:{1,2})?(?<code>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex EpsgCode();
}
