using System.Globalization;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Where a variable's values are: its latitude and longitude coordinates and
/// the grid geometry they make (regular, curvilinear or unstructured), found
/// from the variable itself (CF §5 <c>coordinates</c>, UGRID <c>mesh</c>)
/// rather than from the first latitude in the file, since a mesh file holds
/// several (FVCOM's <c>lat</c> on nodes and <c>latc</c> on elements).
/// </summary>
internal static class CfPoints
{
    /// <summary>The latitude and longitude of a variable and the geometry they make.</summary>
    internal sealed record Placement(NetCdfGridGeometry Geometry, NetCdfVariable Latitude, NetCdfVariable Longitude)
    {
        /// <summary>The number of trailing horizontal dimensions of the variable: 1 for a mesh, else 2.</summary>
        public int SpatialRank => Geometry == NetCdfGridGeometry.Unstructured ? 1 : 2;
    }

    /// <summary>
    /// Finds the latitude and longitude of <paramref name="variable"/>: the
    /// UGRID mesh's coordinates for the variable's <c>location</c>, else the
    /// variables its <c>coordinates</c> attribute names, else the file's
    /// latitude and longitude variables along the variable's dimensions.
    /// </summary>
    /// <exception cref="CfConventionsException">No latitude and longitude, or several pairs, fit the variable.</exception>
    internal static Placement Locate(NetCdfFile file, NetCdfVariable variable)
    {
        IReadOnlyList<NetCdfVariable>? named = null;
        if (variable.GetText("mesh") is { Length: > 0 } meshName)
        {
            named = MeshCoordinates(file, variable, meshName);
        }
        else if (variable.GetText("coordinates") is { Length: > 0 } coordinates)
        {
            named = coordinates.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(file.FindVariable)
                .OfType<NetCdfVariable>()
                .ToList();
        }

        var placement = (named is null ? null : Pair(variable, named, strict: true)) ?? Pair(variable, file.Variables, strict: false);
        return placement ?? throw new CfConventionsException(
            $"Variable '{variable}' has no latitude and longitude along its dimensions (no 'coordinates' attribute naming them, and no latitude/longitude variable on its dimensions), so its positions are unknown. Variables found: {CfGrid.ListVariables(file)}.");
    }

    /// <summary>
    /// Reads one time step (and level) of <paramref name="variable"/>: every
    /// value along its trailing horizontal dimensions, unpacked, missing
    /// values as NaN, in the variable's own order (row-major).
    /// </summary>
    internal static float[] ReadSlab(
        NetCdfFile file,
        NetCdfVariable variable,
        int timeDimension,
        int step,
        IReadOnlyDictionary<int, int>? fixedIndices,
        CfPacking packing)
    {
        int rank = variable.Dimensions.Count;
        var start = new long[rank];
        var count = new long[rank];
        for (int d = 0; d < rank; d++)
        {
            if (d == timeDimension)
            {
                start[d] = step;
                count[d] = 1;
            }
            else if (fixedIndices is not null && fixedIndices.TryGetValue(d, out int index))
            {
                start[d] = index;
                count[d] = 1;
            }
            else
            {
                count[d] = variable.Dimensions[d].Length;
            }
        }

        var raw = file.Read(variable, start, count);
        var values = new float[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            values[i] = packing.Unpack(raw[i]);
        return values;
    }

    /// <summary>
    /// The values of a coordinate variable, unpacked, with its fill and
    /// missing values (and anything not finite) as NaN.
    /// </summary>
    internal static double[] ReadCoordinate(NetCdfFile file, NetCdfVariable coordinate)
    {
        var values = CfGrid.UnpackCoordinate(coordinate, file.ReadAll(coordinate));
        var fills = new List<double>();
        foreach (var name in (string[])["_FillValue", "missing_value"])
        {
            if (coordinate.FindAttribute(name) is { } attribute && attribute.FirstNumber is { } fill)
                fills.Add(CfGrid.UnpackCoordinate(coordinate, [fill])[0]);
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (!double.IsFinite(values[i]) || fills.Contains(values[i]))
                values[i] = double.NaN;
        }

        return values;
    }

    /// <summary>
    /// The ROMS land mask <c>mask_rho</c> (1 water, 0 land) when it's on
    /// <paramref name="dimensions"/>, else <see langword="null"/>.
    /// </summary>
    internal static double[]? FindMask(NetCdfFile file, IReadOnlyList<NetCdfDimension> dimensions) =>
        file.FindVariable("mask_rho") is { IsNumeric: true } mask &&
            mask.Dimensions.Select(d => d.Name).SequenceEqual(dimensions.Select(d => d.Name), StringComparer.Ordinal)
            ? ReadCoordinate(file, mask)
            : null;

    /// <summary>A longitude in degrees, wrapped to −180° up to 180°.</summary>
    internal static double NormalizeLongitude(double longitude)
    {
        double wrapped = ((longitude + 180) % 360 + 360) % 360 - 180;
        return wrapped == -180 && longitude > 0 ? 180 : wrapped;
    }

    // UGRID 1.0: the variable's mesh (cf_role mesh_topology) names the
    // coordinates of each location: node_coordinates, face_coordinates, edge_coordinates.
    private static IReadOnlyList<NetCdfVariable> MeshCoordinates(NetCdfFile file, NetCdfVariable variable, string meshName)
    {
        var mesh = file.FindVariable(meshName)
            ?? throw new CfConventionsException($"Variable '{variable.Name}' is on mesh '{meshName}', which the file doesn't have.");
        var location = variable.GetText("location")
            ?? throw new CfConventionsException($"Variable '{variable.Name}' is on mesh '{meshName}' but has no 'location' (node, face or edge), so its positions are unknown.");
        var names = mesh.GetText($"{location}_coordinates")
            ?? throw new CfConventionsException(
                $"Variable '{variable.Name}' is on the {location}s of mesh '{meshName}', which has no '{location}_coordinates' attribute, so their positions are unknown.");
        return names.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(file.FindVariable)
            .OfType<NetCdfVariable>()
            .ToList();
    }

    private static Placement? Pair(NetCdfVariable variable, IReadOnlyList<NetCdfVariable> pool, bool strict)
    {
        bool OnVariable(NetCdfVariable candidate) =>
            candidate.Dimensions.Count is 1 or 2 &&
            candidate.Dimensions.All(d => CfGrid.IndexOf(variable, d) >= 0);

        var latitudes = pool.Where(v => CfGrid.IsAxis(v, CfGrid.Axis.Latitude) && OnVariable(v)).ToList();
        var longitudes = pool.Where(v => CfGrid.IsAxis(v, CfGrid.Axis.Longitude) && OnVariable(v)).ToList();
        if (latitudes.Count == 0 || longitudes.Count == 0)
            return null;

        var pairs = new List<Placement>();
        foreach (var latitude in latitudes)
        {
            foreach (var longitude in longitudes)
            {
                if (Classify(latitude, longitude) is { } geometry)
                    pairs.Add(new Placement(geometry, latitude, longitude));
            }
        }

        // A coordinate variable outranks an auxiliary one, as CF §5 intends.
        if (pairs.Count > 1)
        {
            var coordinates = pairs.Where(p => p.Latitude.IsCoordinateVariable && p.Longitude.IsCoordinateVariable).ToList();
            if (coordinates.Count == 1)
                return coordinates[0];
        }

        return pairs.Count switch
        {
            1 => pairs[0],
            0 when strict => null,
            0 => throw new CfConventionsException(
                $"Variable '{variable}' has latitude ({string.Join(", ", latitudes)}) and longitude ({string.Join(", ", longitudes)}) variables that don't make a grid or a mesh together."),
            _ => throw new CfConventionsException(
                string.Create(CultureInfo.InvariantCulture,
                    $"Variable '{variable}' has {pairs.Count} pairs of latitude and longitude along its dimensions ({string.Join("; ", pairs.Select(p => $"{p.Latitude.Name}, {p.Longitude.Name}"))}); name them in its 'coordinates' attribute.")),
        };
    }

    private static NetCdfGridGeometry? Classify(NetCdfVariable latitude, NetCdfVariable longitude)
    {
        var latitudeDimensions = latitude.Dimensions.Select(d => d.Name).ToList();
        var longitudeDimensions = longitude.Dimensions.Select(d => d.Name).ToList();
        return (latitudeDimensions.Count, longitudeDimensions.Count) switch
        {
            (1, 1) when latitudeDimensions[0] == longitudeDimensions[0] => NetCdfGridGeometry.Unstructured,
            (1, 1) => NetCdfGridGeometry.Regular,
            (2, 2) when latitudeDimensions.SequenceEqual(longitudeDimensions, StringComparer.Ordinal) => NetCdfGridGeometry.Curvilinear,
            _ => null,
        };
    }
}
