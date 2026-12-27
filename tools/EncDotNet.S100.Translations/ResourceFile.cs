using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EncDotNet.S100.Translations;

/// <summary>An entry of a <c>.resx</c> file.</summary>
/// <param name="Key">The resource name.</param>
/// <param name="Value">The text.</param>
/// <param name="Comment">The comment, if it has one.</param>
/// <param name="Line">The line it starts on.</param>
internal sealed record ResourceEntry(string Key, string Value, string? Comment, int Line);

/// <summary>A <c>.resx</c> file, whose layout is kept when it is changed.</summary>
internal sealed class ResourceFile
{
    private readonly XDocument _document;

    private ResourceFile(string path, XDocument document)
    {
        Path = path;
        _document = document;
    }

    /// <summary>Where it is.</summary>
    public string Path { get; }

    /// <summary>Its entries, in file order.</summary>
    public IEnumerable<ResourceEntry> Entries => Elements().Select(e => new ResourceEntry(
        Key(e), (string?)e.Element("value") ?? "", (string?)e.Element("comment"), ((IXmlLineInfo)e).LineNumber));

    /// <summary>Reads a file.</summary>
    /// <param name="path">Where it is.</param>
    public static ResourceFile Load(string path)
        => new(path, XDocument.Load(path, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo));

    /// <summary>Sets the comment of every entry named <paramref name="key"/>.</summary>
    /// <param name="key">The resource name.</param>
    /// <param name="comment">The comment.</param>
    public void SetComment(string key, string comment)
    {
        foreach (var element in Elements().Where(e => Key(e) == key))
        {
            if (element.Element("comment") is { } existing)
            {
                existing.Value = comment;
            }
            else if (element.Element("value") is { } value)
            {
                value.AddAfterSelf(new XText("\n    "), new XElement("comment", comment));
            }
        }
    }

    /// <summary>Removes every entry named <paramref name="key"/>, with the line break before it.</summary>
    /// <param name="key">The resource name.</param>
    public void Remove(string key)
    {
        foreach (var element in Elements().Where(e => Key(e) == key).ToList())
        {
            if (element.PreviousNode is XText space && string.IsNullOrWhiteSpace(space.Value))
                space.Remove();
            element.Remove();
        }
    }

    /// <summary>Writes the file back.</summary>
    public void Save()
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            // The line breaks are those in the document, on every system.
            NewLineHandling = NewLineHandling.None,
        };
        using var writer = XmlWriter.Create(Path, settings);
        _document.Save(writer);
    }

    private static string Key(XElement element) => (string?)element.Attribute("name") ?? "";

    private IEnumerable<XElement> Elements() => _document.Root?.Elements("data") ?? [];
}
