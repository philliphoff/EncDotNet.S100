using EncDotNet.S100.Datasets.S102.Bag;

namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// Reads the sidecar <c>.prj</c> file next to a grid (ESRI's convention:
/// the same name with the extension <c>.prj</c>) and identifies its CRS
/// the way <see cref="BagReader"/> identifies a BAG's.
/// </summary>
internal static class PrjFile
{
    /// <summary>
    /// The <c>.prj</c> file's text and the EPSG code identified from it (an
    /// EPSG code, a WKT <c>AUTHORITY</c>, or a geographic CRS or standard UTM
    /// zone recognised from ESRI or OGC WKT or a PROJ string); both
    /// <c>null</c> when there's no <c>.prj</c>, and the code <c>null</c> when
    /// it can't be identified.
    /// </summary>
    public static (string? Text, int? Epsg) Read(string sourcePath)
    {
        foreach (var extension in (string[])[".prj", ".PRJ"])
        {
            var candidate = Path.ChangeExtension(sourcePath, extension);
            if (File.Exists(candidate))
            {
                var text = File.ReadAllText(candidate).Trim();
                return (text, text.Length == 0 ? null : BagReferenceSystems.ResolveHorizontal(new BagReferenceSystem("WKT", text), null));
            }
        }

        return (null, null);
    }
}
