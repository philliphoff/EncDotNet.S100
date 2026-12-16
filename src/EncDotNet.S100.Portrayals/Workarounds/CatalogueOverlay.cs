namespace EncDotNet.S100.Portrayals;

/// <summary>
/// The files the applied H1 workarounds serve above a catalogue's upstream
/// files (<see cref="CatalogueOverlayHook"/>), with their bytes, as
/// <see cref="VectorPortrayalCatalogue.ApplyOverlay"/> takes them.
/// </summary>
public sealed class CatalogueOverlay
{
    private readonly Dictionary<string, byte[]> _files;
    private readonly Dictionary<string, string> _ruleFiles;

    /// <summary>The overlay with no files.</summary>
    public static CatalogueOverlay Empty { get; } = new(new Dictionary<string, byte[]>(), new Dictionary<string, string>(), string.Empty);

    private CatalogueOverlay(Dictionary<string, byte[]> files, Dictionary<string, string> ruleFiles, string key)
    {
        _files = files;
        _ruleFiles = ruleFiles;
        Key = key;
    }

    /// <summary>
    /// Builds an overlay from materialised files.
    /// </summary>
    /// <param name="files">The files, by name; a later file replaces an earlier one of the same name.</param>
    /// <param name="key">Identifies the overlay in cache keys, e.g. the ids of the workarounds that supplied it.</param>
    /// <returns>The overlay, or <see cref="Empty"/> when there are no files.</returns>
    public static CatalogueOverlay Create(IEnumerable<(string FileName, byte[] Content, string? RuleId)> files, string key)
    {
        ArgumentNullException.ThrowIfNull(files);
        var byName = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var byRule = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fileName, content, ruleId) in files)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(content);
            byName[fileName] = content;
            if (!string.IsNullOrWhiteSpace(ruleId))
                byRule[ruleId] = fileName;
        }

        return byName.Count == 0 ? Empty : new CatalogueOverlay(byName, byRule, key ?? string.Empty);
    }

    /// <summary>Whether the overlay has no files.</summary>
    public bool IsEmpty => _files.Count == 0;

    /// <summary>Identifies the overlay in cache keys; empty for <see cref="Empty"/>.</summary>
    public string Key { get; }

    /// <summary>The overlay's files, by name (case-insensitive).</summary>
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
