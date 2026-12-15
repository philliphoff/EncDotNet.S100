using System.Xml.Linq;

namespace EncDotNet.S100.Features;

/// <summary>
/// Common GML and S-100 GML namespace constants used across all
/// GML-encoded product specifications.
/// </summary>
public static class GmlNamespaces
{
    /// <summary>GML 3.2 namespace (<c>http://www.opengis.net/gml/3.2</c>).</summary>
    public static readonly XNamespace Gml = "http://www.opengis.net/gml/3.2";

    /// <summary>XLink namespace (<c>http://www.w3.org/1999/xlink</c>), used for by-reference properties.</summary>
    public static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    /// <summary>
    /// Returns <c>true</c> when <paramref name="ns"/> is an S-100 GML profile
    /// namespace: <c>http://www.iho.int/s100gml/5.0</c> (canonical),
    /// <c>http://www.iho.int/s100gml/1.0</c> or
    /// <c>http://www.iho.int/S100/profile/s100gml/1.0</c>, matched on the
    /// <c>s100gml/</c> path segment so later minor versions are accepted too.
    /// </summary>
    public static bool IsS100Gml(XNamespace ns)
    {
        ArgumentNullException.ThrowIfNull(ns);
        return ns.NamespaceName.Contains("s100gml/", StringComparison.OrdinalIgnoreCase);
    }
}
