using System.Globalization;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Shared helpers for assembling <see cref="PickAttribute"/> trees from
/// the attribute shapes the dataset readers expose: the GML attribute tree
/// (<see cref="S100AttributeSet"/>), ISO 8211 attribute rows and flat
/// dictionaries. Centralised here so each product processor's
/// <c>GetFeatureInfo</c> implementation stays a thin adapter.
/// </summary>
public static class FeatureInfoBuilder
{
    /// <summary>
    /// Builds a <see cref="PickAttribute"/> tree from a GML feature's or
    /// information type's attribute tree (S-100 Part 3 §3-5.3): every
    /// attribute is kept in encoded order, so a repeated attribute gives one
    /// row per value, and each complex attribute nests its sub-attributes, to
    /// any depth, as <see cref="PickAttribute.Children"/>. Leaves with no
    /// value and complex attributes with no valued leaves are left out. When
    /// <paramref name="decoder"/> is non-null, each row is decorated with its
    /// FC-resolved name and listed-value label.
    /// </summary>
    /// <param name="attributes">The attribute tree.</param>
    /// <param name="decoder">Decodes names and listed values, or <c>null</c>.</param>
    /// <returns>The top-level rows, in encoded order.</returns>
    public static IReadOnlyList<PickAttribute> Build(
        S100AttributeSet attributes,
        FeatureCatalogueDecoder? decoder)
    {
        ArgumentNullException.ThrowIfNull(attributes);

        var result = new List<PickAttribute>(attributes.Count);
        foreach (var attribute in attributes)
        {
            if (attribute.IsComplex)
            {
                var children = Build(attribute.SubAttributes, decoder);

                // Skip complex rows whose sub-attributes were all empty so the
                // panel doesn't render a header with no body underneath.
                if (children.Count == 0)
                    continue;

                result.Add(new PickAttribute
                {
                    Code = attribute.Code,
                    Name = decoder?.ResolveAttributeName(attribute.Code),
                    RawValue = string.Empty,
                    DisplayValue = null,
                    Children = children,
                });
                continue;
            }

            if (string.IsNullOrWhiteSpace(attribute.Value))
                continue;

            var leaf = BuildLeaf(attribute.Code, attribute.Value, decoder);

            // An enumeration encoded with code and label (Part 10b §10b-8.2.4)
            // shows the dataset's label when the catalogue doesn't decode it.
            result.Add(leaf.DisplayValue is null && !string.IsNullOrWhiteSpace(attribute.Label)
                ? new PickAttribute
                {
                    Code = leaf.Code,
                    Name = leaf.Name,
                    RawValue = leaf.RawValue,
                    DisplayValue = attribute.Label.Trim(),
                    DepthMetresValue = leaf.DepthMetresValue,
                    Children = [],
                }
                : leaf);
        }

        return result;
    }

    private static PickAttribute BuildLeaf(
        string code, string value, FeatureCatalogueDecoder? decoder, FeatureCatalogueDecoder? chartDecoder = null)
    {
        double? depthMetres = TryParseKnownDepthMetres(code, value);
        // A nested complex attribute's leaf is keyed by its path ("information.text",
        // S-124 Edition 2.0.0, #921): it is named segment by segment, and its last
        // segment is the attribute whose listed values apply.
        var leaf = code.LastIndexOf('.') is var dot and > 0 ? code[(dot + 1)..] : code;
        if (chartDecoder is not null && decoder is not null && NotInEdition(leaf, value, decoder, chartDecoder) is { } label)
        {
            // The chart's edition defines the value and the drawing one doesn't:
            // show it as the chart's edition names it (D10).
            return new PickAttribute
            {
                Code = code,
                Name = ResolveName(code, decoder) ?? ResolveName(code, chartDecoder),
                RawValue = value,
                DisplayValue = label,
                DepthMetresValue = depthMetres,
                IsNotInEdition = true,
                Children = [],
            };
        }

        return new PickAttribute
        {
            Code = code,
            Name = ResolveName(code, decoder),
            RawValue = value,
            DisplayValue = decoder?.ResolveListedValue(leaf, value) ?? FormatValue(leaf, value, decoder),
            DepthMetresValue = depthMetres,
            Children = [],
        };
    }

    // The chart edition's label for a listed value, or an attribute, that the
    // drawing edition doesn't define; null when the drawing edition has it.
    private static string? NotInEdition(string leaf, string value, FeatureCatalogueDecoder drawing, FeatureCatalogueDecoder chart)
    {
        if (drawing.ResolveListedValue(leaf, value) is not null)
            return null;
        var drawn = drawing.ResolveSimpleAttribute(leaf);
        var charted = chart.ResolveSimpleAttribute(leaf);
        if (charted is null)
            return null;
        if (drawn is null)
            return chart.ResolveListedValue(leaf, value) ?? FormatValue(leaf, value, chart) ?? value;
        return drawn.ListedValues.Count > 0 ? chart.ResolveListedValue(leaf, value) : null;
    }

    // Numbers without padding and with their unit, dates as DD-MMM-YYYY
    // (S-98 15.1), by the catalogue's value type.
    private static string? FormatValue(string code, string value, FeatureCatalogueDecoder? decoder) =>
        decoder?.ResolveSimpleAttribute(code) is { } attribute
            ? PickValueFormatter.Format(attribute, value)
            : null;

    private static string? ResolveName(string code, FeatureCatalogueDecoder? decoder)
    {
        if (decoder is null)
            return null;
        if (!code.Contains('.', StringComparison.Ordinal))
            return decoder.ResolveAttributeName(code);
        var names = code.Split('.').Select(segment => decoder.ResolveAttributeName(segment) ?? segment).ToArray();
        return names.Length > 1 && names.Any(n => !code.Split('.').Contains(n, StringComparer.Ordinal))
            ? string.Join(" › ", names)
            : null;
    }

    /// <summary>
    /// Well-known S-100 depth-typed attribute codes (and their S-57-era
    /// aliases) whose raw values are interpreted as metres below the
    /// vertical datum. The set is intentionally narrow: it covers the
    /// attributes whose semantics demand mariner-selectable depth units
    /// (S-100 Part 9 §4.2) and excludes vertical-distance attributes that
    /// represent heights, elevations, or clearances above the water.
    /// </summary>
    private static readonly HashSet<string> KnownDepthAttributeCodes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // S-101 (Edition 2.0.0, Feature Catalogue §SimpleAttributes).
            "buriedDepth",                "BURDEP",
            "depthRangeMinimumValue",     "DRVAL1",
            "depthRangeMaximumValue",     "DRVAL2",
            "valueOfDepthContour",        "VALDCO",
            "valueOfSounding",            "VALSOU",
            "defaultClearanceDepth",
            "soundingDatumDepth",
            // S-102 coverage pick (synthesised attributes — depth + vertical uncertainty in metres).
            "depth",
            "uncertainty",
        };

    /// <summary>
    /// Returns the metres value of <paramref name="rawValue"/> when
    /// <paramref name="code"/> is a known depth-typed attribute and the
    /// value parses as a finite real (invariant culture). Returns
    /// <c>null</c> for non-depth codes, non-numeric values, NaN/Infinity,
    /// and dataset sentinel "NoData" markers (e.g. <c>"—"</c>) so the
    /// presentation layer keeps showing the raw text untouched.
    /// </summary>
    internal static double? TryParseKnownDepthMetres(string code, string rawValue)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(rawValue))
            return null;
        if (!KnownDepthAttributeCodes.Contains(code))
            return null;
        if (!double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var metres))
            return null;
        if (!double.IsFinite(metres))
            return null;
        return metres;
    }

    /// <summary>
    /// Builds a depth-typed <see cref="PickAttribute"/> for a value that
    /// is already known to be metres (e.g. an S-102 coverage sample).
    /// Sets <see cref="PickAttribute.DepthMetresValue"/> so the viewer
    /// can re-format the value through the active <see cref="DepthUnit"/>
    /// without re-parsing <see cref="PickAttribute.RawValue"/>.
    /// </summary>
    public static PickAttribute BuildDepthLeaf(string code, string name, double metres)
    {
        var raw = metres.ToString("0.##########", CultureInfo.InvariantCulture);
        return new PickAttribute
        {
            Code = code,
            Name = name,
            RawValue = raw,
            DisplayValue = DepthFormatting.Format(metres, DepthUnit.Metres),
            DepthMetresValue = metres,
            Children = [],
        };
    }

    /// <summary>
    /// Creates a flat <see cref="PickAttribute"/> list from a plain
    /// dictionary of code → value pairs. ISO 8211 records keep their
    /// repeated and complex attributes through <see cref="BuildTree"/>.
    /// </summary>
    public static IReadOnlyList<PickAttribute> BuildFlat(
        IEnumerable<KeyValuePair<string, string?>> attributes,
        FeatureCatalogueDecoder? decoder)
    {
        var result = new List<PickAttribute>();
        foreach (var (code, value) in attributes)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            result.Add(BuildLeaf(code, value!, decoder));
        }
        return result;
    }

    /// <summary>
    /// One attribute row of an ISO 8211 encoded feature or information record
    /// (S-100 Part 10a ATTR field): its code, its value (empty for a complex
    /// attribute) and the 1-based position of its parent row in the same list
    /// (<c>PAIX</c>; 0 for a top-level attribute).
    /// </summary>
    /// <param name="Code">The attribute code, e.g. <c>"colour"</c>.</param>
    /// <param name="Value">The encoded value; empty or <c>null</c> for a complex attribute.</param>
    /// <param name="Parent">The 1-based row of the complex attribute this row belongs to, or 0.</param>
    public readonly record struct AttributeRow(string Code, string? Value, int Parent);

    /// <summary>
    /// Builds a <see cref="PickAttribute"/> tree from ISO 8211 attribute rows
    /// (S-100 Part 10a ATTR with its <c>PAIX</c> parent index): every row is
    /// kept, so a repeated attribute gives one row per value, and each
    /// complex attribute nests its sub-attributes, to any depth, as
    /// <see cref="PickAttribute.Children"/>. Leaves with no value and complex
    /// attributes with no valued leaves are left out. A row whose parent
    /// index doesn't name an earlier row is treated as top-level.
    /// </summary>
    /// <param name="rows">The record's attribute rows, in record order.</param>
    /// <param name="decoder">Decodes names and listed values, or <c>null</c>.</param>
    /// <param name="chartDecoder">
    /// The catalogue of the edition the chart was made for, when another
    /// edition draws it: a value or attribute only it defines is kept, named
    /// by it and marked <see cref="PickAttribute.IsNotInEdition"/>.
    /// </param>
    /// <returns>The top-level rows, in record order.</returns>
    public static IReadOnlyList<PickAttribute> BuildTree(
        IReadOnlyList<AttributeRow> rows,
        FeatureCatalogueDecoder? decoder,
        FeatureCatalogueDecoder? chartDecoder = null)
    {
        ArgumentNullException.ThrowIfNull(rows);

        // Children of each row (index = 1-based row; 0 = top level), in order.
        var children = new List<int>[rows.Count + 1];
        for (var i = 0; i < rows.Count; i++)
        {
            var parent = rows[i].Parent;
            if (parent < 0 || parent > i)
                parent = 0;
            (children[parent] ??= []).Add(i);
        }

        return BuildLevel(0);

        List<PickAttribute> BuildLevel(int parent)
        {
            var result = new List<PickAttribute>();
            if (children[parent] is not { } members)
                return result;

            foreach (var i in members)
            {
                var row = rows[i];
                if (children[i + 1] is not null)
                {
                    var nested = BuildLevel(i + 1);
                    if (nested.Count == 0)
                        continue;
                    result.Add(new PickAttribute
                    {
                        Code = row.Code,
                        Name = decoder?.ResolveAttributeName(row.Code) ?? chartDecoder?.ResolveAttributeName(row.Code),
                        RawValue = string.Empty,
                        Children = nested,
                    });
                }
                else if (!string.IsNullOrWhiteSpace(row.Value))
                {
                    result.Add(BuildLeaf(row.Code, row.Value, decoder, chartDecoder));
                }
            }

            return result;
        }
    }

    /// <summary>
    /// S-100 attribute codes (and their S-57-era aliases) whose value names
    /// an externally referenced text file co-located in the exchange set.
    /// Defined by the S-101 Feature Catalogue simple attribute
    /// <c>fileReference</c> ("The file name of an externally referenced
    /// text file"), aliases <c>TXTDSC</c> and <c>NTXTDS</c>. Matched
    /// case-insensitively when resolving file references.
    /// </summary>
    public static readonly IReadOnlySet<string> FileReferenceAttributeCodes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "fileReference",
            "TXTDSC",
            "NTXTDS",
        };

    /// <summary>
    /// Returns a copy of <paramref name="attributes"/> in which every
    /// file-reference leaf (see <see cref="FileReferenceAttributeCodes"/>)
    /// has its <see cref="PickAttribute.ExternalText"/> populated from
    /// <paramref name="resolver"/>. The resolver is invoked with the
    /// referenced file name (the attribute's <see cref="PickAttribute.RawValue"/>)
    /// and should return the file's textual content, or <c>null</c> when it
    /// cannot be resolved (missing, oversized, unreadable). Complex-attribute
    /// children are walked recursively, since <c>fileReference</c> is bound
    /// as a sub-attribute of the S-101 <c>information</c> / <c>textContent</c>
    /// complex attributes (S-101 Feature Catalogue).
    /// </summary>
    /// <param name="attributes">The attribute tree to enrich.</param>
    /// <param name="resolver">
    /// File-name → text resolver, typically backed by the dataset's
    /// exchange-set asset source. Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// A new list with resolved file references; rows that are not file
    /// references, carry no value, or whose file could not be resolved are
    /// returned with <see cref="PickAttribute.ExternalText"/> left
    /// <c>null</c>. The input list is returned unchanged when it contains no
    /// file references.
    /// </returns>
    public static IReadOnlyList<PickAttribute> ResolveFileReferences(
        IReadOnlyList<PickAttribute> attributes,
        Func<string, string?> resolver)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(resolver);

        if (!ContainsFileReference(attributes))
            return attributes;

        var result = new List<PickAttribute>(attributes.Count);
        foreach (var attr in attributes)
            result.Add(ResolveFileReference(attr, resolver));
        return result;
    }

    /// <summary>
    /// <c>true</c> when <paramref name="attr"/> is a file-reference leaf
    /// (see <see cref="FileReferenceAttributeCodes"/>) whose external text
    /// has already been resolved (<see cref="PickAttribute.HasExternalText"/>).
    /// Such rows are surfaced as standalone "referenced text" blocks rather
    /// than crammed into the key/value attribute table.
    /// </summary>
    public static bool IsResolvedFileReference(PickAttribute attr)
    {
        ArgumentNullException.ThrowIfNull(attr);
        return FileReferenceAttributeCodes.Contains(attr.Code) && attr.HasExternalText;
    }

    /// <summary>
    /// Walks <paramref name="attributes"/> (including complex-attribute
    /// children) and returns every resolved file-reference leaf in document
    /// order. Used by presentation layers to lift externally referenced text
    /// out of the attribute table into a dedicated section.
    /// </summary>
    public static IReadOnlyList<PickAttribute> CollectResolvedFileReferences(
        IReadOnlyList<PickAttribute> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        var result = new List<PickAttribute>();
        CollectResolvedFileReferences(attributes, result);
        return result;
    }

    private static void CollectResolvedFileReferences(
        IReadOnlyList<PickAttribute> attributes, List<PickAttribute> sink)
    {
        foreach (var attr in attributes)
        {
            if (IsResolvedFileReference(attr))
                sink.Add(attr);
            if (attr.Children.Count > 0)
                CollectResolvedFileReferences(attr.Children, sink);
        }
    }

    /// <summary>
    /// Returns a copy of <paramref name="attributes"/> with every resolved
    /// file-reference leaf (see <see cref="IsResolvedFileReference"/>)
    /// removed. Complex-attribute parents whose children become empty after
    /// pruning are dropped as well, so the attribute table never shows a
    /// header with no rows beneath it. The input list is returned unchanged
    /// when it contains no resolved file references.
    /// </summary>
    public static IReadOnlyList<PickAttribute> WithoutResolvedFileReferences(
        IReadOnlyList<PickAttribute> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);

        if (CollectResolvedFileReferences(attributes).Count == 0)
            return attributes;

        var result = new List<PickAttribute>(attributes.Count);
        foreach (var attr in attributes)
        {
            if (IsResolvedFileReference(attr))
                continue;

            if (attr.Children.Count == 0)
            {
                result.Add(attr);
                continue;
            }

            var prunedChildren = WithoutResolvedFileReferences(attr.Children);
            if (prunedChildren.Count == 0)
                continue;

            result.Add(ReferenceEquals(prunedChildren, attr.Children)
                ? attr
                : new PickAttribute
                {
                    Code = attr.Code,
                    Name = attr.Name,
                    RawValue = attr.RawValue,
                    DisplayValue = attr.DisplayValue,
                    DateTimeValue = attr.DateTimeValue,
                    DateTimeRangeValue = attr.DateTimeRangeValue,
                    DepthMetresValue = attr.DepthMetresValue,
                    ExternalText = attr.ExternalText,
                    Children = prunedChildren,
                });
        }

        return result;
    }

    private static bool ContainsFileReference(IReadOnlyList<PickAttribute> attributes)
    {
        foreach (var attr in attributes)
        {
            if (FileReferenceAttributeCodes.Contains(attr.Code) && !attr.HasExternalText)
                return true;
            if (attr.Children.Count > 0 && ContainsFileReference(attr.Children))
                return true;
        }
        return false;
    }

    private static PickAttribute ResolveFileReference(
        PickAttribute attr, Func<string, string?> resolver)
    {
        var children = attr.Children.Count == 0
            ? attr.Children
            : ResolveFileReferences(attr.Children, resolver);

        var isFileReference =
            FileReferenceAttributeCodes.Contains(attr.Code)
            && !attr.HasExternalText
            && !string.IsNullOrWhiteSpace(attr.RawValue);

        var text = isFileReference ? resolver(attr.RawValue) : null;

        if (text is null && ReferenceEquals(children, attr.Children))
            return attr;

        return new PickAttribute
        {
            Code = attr.Code,
            Name = attr.Name,
            RawValue = attr.RawValue,
            DisplayValue = attr.DisplayValue,
            DateTimeValue = attr.DateTimeValue,
            DateTimeRangeValue = attr.DateTimeRangeValue,
            DepthMetresValue = attr.DepthMetresValue,
            ExternalText = text ?? attr.ExternalText,
            Children = children,
        };
    }
}
