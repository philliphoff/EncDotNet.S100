using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>The fleet file can't be read.</summary>
internal sealed class FleetFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads the fleet files SoundCharts exports: a JSON manifest of fleets, or a CSV table of one fleet's vessels.</summary>
internal static class FleetFiles
{
    /// <summary>Reads the fleets in <paramref name="path"/>.</summary>
    /// <param name="path">A <c>.csv</c> vessel table, whose file name names the fleet, or a JSON manifest.</param>
    /// <returns>The fleets, with at least one vessel among them.</returns>
    /// <exception cref="FleetFileException">The file is missing, isn't a fleet file, or has no vessel.</exception>
    public static IReadOnlyList<FleetDefinition> Read(string path)
    {
        if (!File.Exists(path))
            throw new FleetFileException($"Fleet file not found: {path}");

        IReadOnlyList<FleetDefinition> fleets;
        try
        {
            var text = File.ReadAllText(path);
            var name = Path.GetFileNameWithoutExtension(path);
            fleets = string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase)
                ? [FleetCsv.Deserialize(text, name, name)]
                : FleetManifestJson.Deserialize(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or NotSupportedException or ArgumentException)
        {
            throw new FleetFileException($"Not a readable fleet file: {path}: {ex.Message}", ex);
        }

        if (fleets.All(f => f.Vessels.Count == 0))
            throw new FleetFileException($"No vessels in the fleet file: {path}");
        return fleets;
    }

    /// <summary>
    /// The routes in <paramref name="folder"/> and its subfolders, each for the
    /// vessel it names by IMO number, else by MMSI.
    /// </summary>
    /// <param name="folder">The folder of RTZ and S-421 files.</param>
    /// <param name="fleets">The fleets whose vessels to match.</param>
    /// <param name="now">The time that decides which of a vessel's routes it's on: the last to have departed, else the next to.</param>
    /// <param name="warnings">Receives the files and routes that weren't used, and why.</param>
    public static IReadOnlyDictionary<VesselKey, RouteFile> MatchRoutes(
        string folder,
        IReadOnlyList<FleetDefinition> fleets,
        DateTimeOffset now,
        List<string> warnings)
    {
        var vessels = fleets.SelectMany(f => f.Vessels).DistinctBy(v => v.Key).ToList();
        var found = new Dictionary<VesselKey, List<RouteFile>>();
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".rtz" or ".gml")
            .Order(StringComparer.Ordinal);
        foreach (var file in files)
        {
            RouteFile route;
            try
            {
                route = RouteFileReader.Read(file);
            }
            catch (RouteFileException ex)
            {
                warnings.Add($"Skipped {file}: {ex.Message}");
                continue;
            }

            if (Match(route, vessels) is not { } vessel)
            {
                warnings.Add(string.IsNullOrWhiteSpace(route.VesselImo) && string.IsNullOrWhiteSpace(route.VesselMmsi)
                    ? $"Skipped {file}: the route names no vessel (vesselIMO or vesselMMSI)."
                    : $"Skipped {file}: its vessel isn't in the fleet.");
                continue;
            }

            if (!found.TryGetValue(vessel.Key, out var routes))
                found[vessel.Key] = routes = [];
            routes.Add(route);
        }

        var chosen = new Dictionary<VesselKey, RouteFile>();
        foreach (var (vessel, routes) in found)
        {
            var route = routes.Where(r => r.Departure <= now).MaxBy(r => r.Departure)
                ?? routes.Where(r => r.Departure is not null).MinBy(r => r.Departure)
                ?? routes[0];
            chosen[vessel] = route;
            foreach (var other in routes.Where(r => !ReferenceEquals(r, route)))
                warnings.Add($"Skipped {other.Path}: {vessel} is on {route.Path}.");
        }

        return chosen;
    }

    private static VesselProfile? Match(RouteFile route, List<VesselProfile> vessels)
    {
        if (ImoNumber.TryParse(route.VesselImo, out var imo)
            && vessels.FirstOrDefault(v => (v.Imo ?? v.Key.Imo) == imo) is { } byImo)
            return byImo;
        return uint.TryParse(route.VesselMmsi?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi) && mmsi > 0
            ? vessels.FirstOrDefault(v => (v.BoundMmsi ?? v.Key.Mmsi) == mmsi)
            : null;
    }
}
