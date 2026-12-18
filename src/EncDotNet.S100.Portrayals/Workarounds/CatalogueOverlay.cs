namespace EncDotNet.S100.Portrayals;

/// <summary>
/// The files the applied H1 workarounds serve above a catalogue's upstream
/// files (<see cref="CatalogueOverlayHook"/>), with their bytes, as
/// <see cref="VectorPortrayalCatalogue.ApplyOverlay"/> takes them: rule files
/// and their includes (<see cref="Files"/>) and, optionally, the catalogue
/// document itself (<see cref="Document"/>).
/// </summary>
public sealed class CatalogueOverlay
{
    /// <summary>
    /// The name of the catalogue document, <c>portrayal_catalogue.xml</c>
    /// (S-100 Part 9 §9-13.2). An overlay entry of this name replaces the
    /// catalogue's viewing groups, foundation mode, viewing-group layers and
    /// display modes (Part 9 §9-13.3.12 to §9-13.3.18).
    /// </summary>
    public const string CatalogueDocumentFileName = "portrayal_catalogue.xml";

    private readonly Dictionary<string, byte[]> _files;
    private readonly Dictionary<string, string> _ruleFiles;

    /// <summary>The overlay with no files.</summary>
    public static CatalogueOverlay Empty { get; } = new(new Dictionary<string, byte[]>(), new Dictionary<string, string>(), null, string.Empty);

    private CatalogueOverlay(Dictionary<string, byte[]> files, Dictionary<string, string> ruleFiles, PortrayalCatalogue? document, string key)
    {
        _files = files;
        _ruleFiles = ruleFiles;
        Document = document;
        Key = key;
    }

    /// <summary>
    /// Builds an overlay from materialised files.
    /// </summary>
    /// <param name="files">
    /// The files, by name; a later file replaces an earlier one of the same
    /// name. A file named <see cref="CatalogueDocumentFileName"/> is parsed
    /// into <see cref="Document"/> instead of being served as a rule file.
    /// </param>
    /// <param name="key">Identifies the overlay in cache keys, e.g. the ids of the workarounds that supplied it.</param>
    /// <returns>The overlay, or <see cref="Empty"/> when there are no files.</returns>
    /// <exception cref="System.Xml.XmlException">The catalogue document isn't well-formed XML.</exception>
    public static CatalogueOverlay Create(IEnumerable<(string FileName, byte[] Content, string? RuleId)> files, string key)
    {
        ArgumentNullException.ThrowIfNull(files);
        var byName = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var byRule = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        byte[]? document = null;
        foreach (var (fileName, content, ruleId) in files)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(content);
            if (IsCatalogueDocument(fileName))
            {
                document = content;
                continue;
            }

            byName[fileName] = content;
            if (!string.IsNullOrWhiteSpace(ruleId))
                byRule[ruleId] = fileName;
        }

        if (byName.Count == 0 && document is null)
            return Empty;

        var parsed = document is null ? null : PortrayalCatalogueReader.Read(new MemoryStream(document, writable: false));
        return new CatalogueOverlay(byName, byRule, parsed, key ?? string.Empty);
    }

    /// <summary>Whether <paramref name="fileName"/> names the catalogue document (<see cref="CatalogueDocumentFileName"/>).</summary>
    /// <param name="fileName">A file name.</param>
    public static bool IsCatalogueDocument(string fileName) =>
        string.Equals(fileName, CatalogueDocumentFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the overlay has no files and no catalogue document.</summary>
    public bool IsEmpty => _files.Count == 0 && Document is null;

    /// <summary>
    /// The overlaid catalogue document, or <see langword="null"/> when the
    /// overlay doesn't replace it. Its viewing groups, foundation mode,
    /// viewing-group layers and display modes (Part 9 §9-13.3.12 to
    /// §9-13.3.18) take the place of the upstream ones; see
    /// <see cref="VectorPortrayalCatalogue.ApplyOverlay"/>.
    /// </summary>
    public PortrayalCatalogue? Document { get; }

    /// <summary>Identifies the overlay in cache keys; empty for <see cref="Empty"/>.</summary>
    public string Key { get; }

    /// <summary>The overlay's rule files and includes, by name (case-insensitive); never the catalogue document.</summary>
    public IReadOnlyDictionary<string, byte[]> Files => _files;

    /// <summary>
    /// The file a rule is compiled from instead of its own, when the overlay
    /// redirects it (<see cref="CatalogueOverlayEntry.RuleId"/>).
    /// </summary>
    /// <param name="ruleId">The rule id.</param>
    /// <param name="fileName">The overlay file that serves it.</param>
    /// <returns><see langword="true"/> when the rule is redirected.</returns>
    public bool TryGetRuleFile(string ruleId, out string fileName)
    {
        if (_ruleFiles.TryGetValue(ruleId, out var name))
        {
            fileName = name;
            return true;
        }

        fileName = string.Empty;
        return false;
    }
}
