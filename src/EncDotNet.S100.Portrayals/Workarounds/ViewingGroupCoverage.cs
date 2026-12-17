using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Portrayals;

/// <summary>
/// Which viewing groups a catalogue's Lua rules emit, and which of them no
/// display mode of the catalogue shows (S-100 Part 9 §9-11.1.3,
/// §9-13.3.12 to §9-13.3.18), for a workaround that repairs a catalogue
/// whose display modes leave out the groups its rules draw in.
/// </summary>
/// <remarks>
/// <para>
/// The emitted groups are found by a static scan of the upstream Lua rule
/// files (Part 9a), not by running them, so the scan is a defensible
/// approximation: it finds numeric literals in the places the Part 9a rules
/// write viewing groups and misses a group computed at run time. It reads,
/// with comments removed:
/// </para>
/// <list type="bullet">
///   <item><c>ViewingGroup:21010</c> in an instruction string (Part 9a §9a-11.2.2.1);</item>
///   <item><c>.. ',90020;</c>: a further group appended to a computed one;</item>
///   <item><c>viewingGroup = 31020</c>, <c>textViewingGroup = 11</c>: a number
///   assigned to a name ending in <c>ViewingGroup</c> (case-insensitive first letter);</item>
///   <item>the text group of <c>PortrayFeatureName(feature, featurePortrayal, contextParameters, 32, …)</c>
///   and of <c>AddTextInstruction(text, 11, …)</c> when given as a literal.</item>
/// </list>
/// <para>
/// A group counts as shown when a display mode's viewing-group layers hold it,
/// or when it is in the catalogue's <c>Chart text</c> layer, which the mariner
/// switches independently of the mode (<see cref="DisplayModeMembership.ResolveChartText"/>).
/// </para>
/// </remarks>
public static partial class ViewingGroupCoverage
{
    /// <summary>
    /// The viewing groups that the Lua source <paramref name="source"/> emits,
    /// by the scan described on <see cref="ViewingGroupCoverage"/>.
    /// </summary>
    /// <param name="source">The Lua source of one rule file.</param>
    /// <returns>The groups found.</returns>
    public static IReadOnlySet<int> ScanLua(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var code = LineComment().Replace(BlockComment().Replace(source, string.Empty), string.Empty);
        var groups = new SortedSet<int>();
        foreach (var pattern in new[] { InstructionGroup(), AppendedGroup(), AssignedGroup(), FeatureNameTextGroup(), TextInstructionGroup() })
        {
            foreach (Match match in pattern.Matches(code))
            {
                if (int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var group))
                    groups.Add(group);
            }
        }

        return groups;
    }

    /// <summary>
    /// The viewing groups the catalogue's upstream Lua rule files emit
    /// (<see cref="ScanLua"/> over every declared Lua rule file).
    /// </summary>
    /// <param name="catalogue">The catalogue.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The groups found; empty for an XSLT catalogue.</returns>
    public static async ValueTask<IReadOnlySet<int>> ScanRulesAsync(VectorPortrayalCatalogue catalogue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        var groups = new SortedSet<int>();
        var files = catalogue.Rules
            .Where(r => r.Type == PortrayalRuleType.Lua)
            .Select(r => r.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var fileName in files)
        {
            if (await catalogue.ReadRuleFileAsync(fileName, cancellationToken).ConfigureAwait(false) is { } bytes)
                groups.UnionWith(ScanLua(Encoding.UTF8.GetString(bytes)));
        }

        return groups;
    }

    /// <summary>
    /// The viewing groups that a display mode of <paramref name="document"/>
    /// shows, or that its <c>Chart text</c> layer holds.
    /// </summary>
    /// <param name="document">The catalogue document.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlySet<int> Shown(PortrayalCatalogue document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var shown = new SortedSet<int>(DisplayModeMembership.ResolveChartText(document));
        foreach (var mode in document.DisplayModes)
            shown.UnionWith(DisplayModeMembership.Resolve(document, mode.Id));
        return shown;
    }

    /// <summary>
    /// The viewing groups the catalogue's upstream rules emit that no display
    /// mode of its upstream document shows. Empty when the catalogue declares
    /// no display modes, since then every group is drawn.
    /// </summary>
    /// <param name="catalogue">The catalogue.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The groups, ascending.</returns>
    public static async ValueTask<IReadOnlySet<int>> FindUnshownAsync(VectorPortrayalCatalogue catalogue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        var bytes = await catalogue.ReadCatalogueDocumentAsync(cancellationToken).ConfigureAwait(false);
        var document = PortrayalCatalogueReader.Read(new MemoryStream(bytes, writable: false));
        if (document.DisplayModes.Count == 0)
            return new SortedSet<int>();

        var unshown = new SortedSet<int>(await ScanRulesAsync(catalogue, cancellationToken).ConfigureAwait(false));
        unshown.ExceptWith(Shown(document));
        return unshown;
    }

    /// <summary>
    /// An H1 overlay entry for <c>portrayal_catalogue.xml</c>
    /// (<see cref="CatalogueOverlay.CatalogueDocumentFileName"/>): the upstream
    /// document with every viewing group of <see cref="FindUnshownAsync"/>
    /// added to the viewing-group layer <paramref name="layerId"/>, and
    /// declared under <c>viewingGroups</c> when it isn't (Part 9
    /// §9-13.3.12, §9-13.3.16). The groups then show in every display mode
    /// that lists the layer.
    /// </summary>
    /// <param name="layerId">The id of the viewing-group layer to add the groups to.</param>
    /// <returns>The entry.</returns>
    public static CatalogueOverlayEntry AddUnshownGroupsToLayer(string layerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        return new CatalogueOverlayEntry(
            CatalogueOverlay.CatalogueDocumentFileName,
            async (context, cancellationToken) =>
            {
                var catalogue = context.RequireCatalogue();
                var upstream = await catalogue.ReadCatalogueDocumentAsync(cancellationToken).ConfigureAwait(false);
                var groups = await FindUnshownAsync(catalogue, cancellationToken).ConfigureAwait(false);
                return AddToLayer(upstream, layerId, groups);
            });
    }

    /// <summary>
    /// Adds <paramref name="groups"/> to the viewing-group layer
    /// <paramref name="layerId"/> of the catalogue document
    /// <paramref name="document"/>, declaring each under
    /// <c>viewingGroups</c> when it isn't declared yet.
    /// </summary>
    /// <param name="document">The catalogue document's bytes.</param>
    /// <param name="layerId">The layer's id.</param>
    /// <param name="groups">The viewing groups to add.</param>
    /// <returns>The amended document, UTF-8 encoded.</returns>
    /// <exception cref="InvalidOperationException">The document has no such layer.</exception>
    public static byte[] AddToLayer(byte[] document, string layerId, IEnumerable<int> groups)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentNullException.ThrowIfNull(groups);

        var xml = XDocument.Load(new MemoryStream(document, writable: false));
        var root = xml.Root ?? throw new InvalidOperationException("The catalogue document has no root element.");
        var layer = Children(root, "viewingGroupLayers")
            .SelectMany(c => Children(c, "viewingGroupLayer"))
            .FirstOrDefault(l => string.Equals((string?)l.Attribute("id"), layerId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"The catalogue document has no viewing-group layer '{layerId}'.");

        var declarations = Children(root, "viewingGroups").FirstOrDefault();
        if (declarations is null)
        {
            declarations = new XElement(XName.Get("viewingGroups", layer.Name.NamespaceName));
            root.Add(declarations);
        }

        var declared = Children(declarations, "viewingGroup")
            .Select(e => (string?)e.Attribute("id"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var inLayer = Children(layer, "viewingGroup").Select(e => e.Value.Trim()).ToHashSet(StringComparer.Ordinal);
        var ns = layer.Name.Namespace;

        foreach (var group in groups.Distinct().Order())
        {
            var id = group.ToString(CultureInfo.InvariantCulture);
            if (declared.Add(id))
            {
                declarations.Add(new XElement(
                    ns + "viewingGroup",
                    new XAttribute("id", id),
                    new XElement(
                        ns + "description",
                        new XElement(ns + "name", $"Viewing group {id}"),
                        new XElement(ns + "description", "Emitted by the rules; declared by a portrayal workaround"),
                        new XElement(ns + "language", "eng"))));
            }

            if (inLayer.Add(id))
                layer.Add(new XElement(ns + "viewingGroup", id));
        }

        xml.Declaration = new XDeclaration("1.0", "utf-8", null);
        using var buffer = new MemoryStream();
        xml.Save(buffer);
        return buffer.ToArray();
    }

    // The catalogue's sections are unqualified in the bundled catalogues but
    // may be in the catalogue namespace (as PortrayalCatalogueReader reads them).
    private static IEnumerable<XElement> Children(XElement parent, string localName) =>
        parent.Elements().Where(e => e.Name.LocalName == localName);

    [GeneratedRegex(@"--\[(=*)\[.*?\]\1\]", RegexOptions.Singleline)]
    private static partial Regex BlockComment();

    [GeneratedRegex(@"--[^\r\n]*")]
    private static partial Regex LineComment();

    [GeneratedRegex(@"ViewingGroup:(\d+)")]
    private static partial Regex InstructionGroup();

    [GeneratedRegex(@"\.\.\s*['""],(\d+)[;'""]")]
    private static partial Regex AppendedGroup();

    [GeneratedRegex(@"[vV]iewingGroup\s*=(?!=)\s*(\d+)\b")]
    private static partial Regex AssignedGroup();

    [GeneratedRegex(@"PortrayFeatureName\(\s*[^,()]+,\s*[^,()]+,\s*[^,()]+,\s*(\d+)\s*,")]
    private static partial Regex FeatureNameTextGroup();

    [GeneratedRegex(@"AddTextInstruction\((?:[^(),]|\([^()]*\))+,\s*(\d+)\s*,")]
    private static partial Regex TextInstructionGroup();
}
