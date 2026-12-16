using System.Text.RegularExpressions;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Decides, from the root element of a GML-encoded dataset, whether the
/// document belongs to a particular product. Contributed per
/// <see cref="ProductRegistration"/> so a GML product is <em>recognized</em>
/// in the same place it is <em>constructed</em>, rather than in a central
/// <c>switch</c> inside <see cref="DatasetPipelineFactory"/>. The factory reads
/// the document's root once (see <see cref="GmlRootInfo"/>) and returns the spec
/// of the first registered product whose matcher claims it. Returns
/// <see langword="true"/> when the document belongs to the registering product.
/// <para>
/// Matchers must be <b>mutually exclusive</b>: each recognizes only its own
/// product's namespace / local name / <c>productIdentifier</c>, so at most one
/// matcher claims any valid single-product dataset. Because of this the result
/// does not depend on the order registrations are enumerated (the registry is
/// unordered). Behavior on a malformed document that declares more than one
/// product's namespace is unspecified.
/// </para>
/// </summary>
/// <param name="root">A cheap, parsed view of the document's root element.</param>
public delegate bool DatasetGmlMatcher(GmlRootInfo root);

/// <summary>
/// A cheap, parse-once view of a GML dataset's root element, handed to each
/// product's <see cref="DatasetGmlMatcher"/> so it can recognize its own
/// documents without re-parsing. Real-world S-100 GML datasets declare their
/// product through the root element's namespace, the root's local name, an
/// S-100 <c>productIdentifier</c> element, or — for generically-rooted
/// <c>&lt;DataSet&gt;</c> documents — a namespace declared on the root's
/// attributes.
/// </summary>
public readonly partial record struct GmlRootInfo
{
    /// <summary>The namespace URI of the root element.</summary>
    public required string NamespaceUri { get; init; }

    /// <summary>The local (unprefixed) name of the root element.</summary>
    public required string LocalName { get; init; }

    /// <summary>
    /// The values of the root element's attributes (typically the declared
    /// <c>xmlns:*</c> namespaces). Used to recognize a generic
    /// <c>&lt;DataSet&gt;</c> root that names its product only through a
    /// declared namespace rather than the root element's own namespace.
    /// </summary>
    public required IReadOnlyList<string> AttributeValues { get; init; }

    /// <summary>
    /// The document text — the whole document for file-path detection, or a
    /// bounded leading prefix for exchange-set source sniffing. Only the leading
    /// portion is ever inspected: <see cref="ContainsProductIdentifier"/> scans
    /// the first 8&#160;KB for an S-100 <c>productIdentifier</c> element, used by
    /// products (e.g. S-411 1.2.1 samples, the mislabelled S-122 2.0.0 sample)
    /// that omit an application-schema namespace on the root.
    /// </summary>
    public required string Xml { get; init; }

    /// <summary>Whether the root element is a generic GML <c>&lt;DataSet&gt;</c>.</summary>
    // Static string.Equals so a default(GmlRootInfo) (null LocalName) yields false
    // rather than throwing — the struct is public and can be default-constructed.
    public bool IsDataSetRoot => string.Equals(LocalName, "DataSet", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The text of the first S-100 <c>&lt;productIdentifier&gt;</c> element in
    /// the first 8&#160;KB of the document (e.g. <c>"S-123"</c> or
    /// <c>"INT.IHO.S-122.1.0.0"</c>), trimmed; or <see langword="null"/> when
    /// there is none. Unlike <see cref="ContainsProductIdentifier"/> this reads
    /// the element's own value, so a product id mentioned later in the
    /// document doesn't count.
    /// </summary>
    public string? DeclaredProductIdentifier
    {
        get
        {
            if (string.IsNullOrEmpty(Xml)) return null;
            var match = ProductIdentifierElement().Match(Xml, 0, Math.Min(Xml.Length, 8192));
            if (!match.Success) return null;
            var value = match.Groups["id"].Value.Trim();
            return value.Length == 0 ? null : value;
        }
    }

    /// <summary>
    /// Whether <see cref="DeclaredProductIdentifier"/> names
    /// <paramref name="productId"/>, either bare (<c>"S-123"</c>) or inside a
    /// dotted identifier (<c>"INT.IHO.S-123.2.0"</c>), with or without the
    /// hyphen (<c>"S123"</c>). <see langword="false"/> when the document
    /// declares no product identifier.
    /// </summary>
    /// <param name="productId">The canonical product id, e.g. <c>"S-123"</c>.</param>
    public bool DeclaresProductIdentifier(string productId)
    {
        ArgumentException.ThrowIfNullOrEmpty(productId);
        if (DeclaredProductIdentifier is not { } declared) return false;
        var digits = productId.StartsWith("S-", StringComparison.OrdinalIgnoreCase) ? productId[2..] : productId;
        return Regex.IsMatch(
            declared,
            @"(?<![0-9A-Za-z])S-?" + Regex.Escape(digits) + @"(?![0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"<(?:[\w.-]+:)?productIdentifier(?:\s[^>]*)?>(?<id>[^<]*)<", RegexOptions.CultureInvariant)]
    private static partial Regex ProductIdentifierElement();

    /// <summary>
    /// Sniffs the document prefix for an S-100
    /// <c>&lt;productIdentifier&gt;{productId}&lt;/productIdentifier&gt;</c>
    /// element. Used for products (e.g. S-411 1.2.1 samples) that don't declare
    /// an application-schema namespace on the dataset root.
    /// </summary>
    /// <param name="productId">The canonical product id to look for (e.g. <c>"S-411"</c>).</param>
    public bool ContainsProductIdentifier(string productId)
    {
        // Validate up front: a null id would NRE on AsSpan, and an empty id would
        // spuriously match (IndexOf of an empty span returns 0).
        ArgumentException.ThrowIfNullOrEmpty(productId);
        // Xml can be null on a default(GmlRootInfo); treat that as "no match".
        if (string.IsNullOrEmpty(Xml)) return false;
        var span = Xml.AsSpan(0, Math.Min(Xml.Length, 8192));
        var marker = "productIdentifier".AsSpan();
        var idx = span.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        var rest = span[(idx + marker.Length)..];
        return rest.IndexOf(productId.AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
