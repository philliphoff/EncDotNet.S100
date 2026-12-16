using System.Text;
using System.Xml;
using System.Xml.XPath;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// A read-only, in-memory FeatureXML document (S-100 Part 9 §9-7) that XSLT
/// rules navigate. The nodes are held in document order in fixed-size pages.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FeatureXmlWriter"/> fills it through <see cref="CreateWriter"/>,
/// and <see cref="Xslt.XsltRuleExecutor"/> transforms it through
/// <see cref="CreateNavigator"/>. Nothing is serialised to text and parsed
/// back, and nothing is copied into a second tree. Names are atomized in the
/// document's <see cref="NameTable"/>, and text and attribute values are the
/// writer's own strings.
/// </para>
/// <para>
/// The store holds what FeatureXML uses and nothing more: elements,
/// attributes and text, with no namespaces, comments or processing
/// instructions. The writer refuses anything else. A node records only its
/// kind, name, value, parent and the last node of its subtree. Its first
/// attribute, first child and next sibling follow from document order.
/// </para>
/// </remarks>
internal sealed class FeatureXmlDocument : IXPathNavigable
{
    private const int None = -1;

    // Pages of nodes: page 0 grows by doubling up to PageSize, then pages are
    // added whole, so a large document is never copied while it is written.
    private const int PageShift = 10;
    private const int PageSize = 1 << PageShift;
    private const int PageMask = PageSize - 1;

    private readonly NameTable _nameTable = new();
    private Node[][] _pages = [new Node[32]];
    private int _count;

    private FeatureXmlDocument()
    {
        Append(XPathNodeType.Root, string.Empty, null, parent: None);
    }

    /// <summary>
    /// Creates an empty document and a writer that fills it. The document is
    /// complete once the writer is closed.
    /// </summary>
    /// <param name="document">The document the writer fills.</param>
    /// <returns>The writer.</returns>
    public static XmlWriter CreateWriter(out FeatureXmlDocument document)
    {
        document = new FeatureXmlDocument();
        return new Builder(document);
    }

    /// <inheritdoc/>
    public XPathNavigator CreateNavigator() => new Navigator(this, 0);

    private ref Node At(int index) => ref _pages[index >> PageShift][index & PageMask];

    private int Append(XPathNodeType kind, string name, string? value, int parent)
    {
        var index = _count;
        var page = index >> PageShift;
        if (page == _pages.Length)
        {
            Array.Resize(ref _pages, _pages.Length * 2);
        }
        if (_pages[page] is null)
        {
            _pages[page] = new Node[PageSize];
        }
        else if (page == 0 && index == _pages[0].Length)
        {
            Array.Resize(ref _pages[0], Math.Min(index * 2, PageSize));
        }

        _count++;
        At(index) = new Node { Kind = kind, Name = name, Value = value, Parent = parent, End = index };
        return index;
    }

    private int FirstAttribute(int index)
    {
        var next = index + 1;
        return next < _count && At(next).Kind == XPathNodeType.Attribute && At(next).Parent == index ? next : None;
    }

    private int NextAttribute(int attribute)
    {
        var next = attribute + 1;
        return next < _count && At(next).Kind == XPathNodeType.Attribute && At(next).Parent == At(attribute).Parent ? next : None;
    }

    private int FirstChild(int index)
    {
        var end = At(index).End;
        var child = index + 1;
        while (child <= end && At(child).Kind == XPathNodeType.Attribute)
            child++;
        return child <= end ? child : None;
    }

    private int NextSibling(int index)
    {
        var next = At(index).End + 1;
        return next < _count && At(next).Parent == At(index).Parent ? next : None;
    }

    private int PreviousSibling(int index)
    {
        var parent = At(index).Parent;
        if (parent == None)
            return None;
        var previous = None;
        for (var child = FirstChild(parent); child != None && child != index; child = NextSibling(child))
            previous = child;
        return previous;
    }

    // The string value of an element or the root: its descendant text in
    // document order (XPath 1.0 §5).
    private string ConcatenatedText(int index)
    {
        var end = At(index).End;
        string? single = null;
        StringBuilder? builder = null;
        for (var i = index + 1; i <= end; i++)
        {
            ref var node = ref At(i);
            if (node.Kind != XPathNodeType.Text)
                continue;
            var text = node.Value ?? string.Empty;
            if (single is null)
            {
                single = text;
            }
            else
            {
                builder ??= new StringBuilder(single);
                builder.Append(text);
            }
        }
        return builder?.ToString() ?? single ?? string.Empty;
    }

    private struct Node
    {
        public string Name;
        public string? Value;
        public int Parent;

        // The index of the last node in this node's subtree (its own index
        // for an attribute or text).
        public int End;
        public XPathNodeType Kind;
    }

    private sealed class Builder(FeatureXmlDocument document) : XmlWriter
    {
        private int _current;
        private int _attribute = None;
        private bool _closed;

        public override WriteState WriteState =>
            _closed ? WriteState.Closed
            : _attribute != None ? WriteState.Attribute
            : _current == 0 ? WriteState.Start
            : WriteState.Element;

        public override void WriteStartDocument()
        {
        }

        public override void WriteStartDocument(bool standalone)
        {
        }

        public override void WriteEndDocument()
        {
            while (_current != 0)
                WriteEndElement();
            document.At(0).End = document._count - 1;
        }

        public override void WriteStartElement(string? prefix, string localName, string? ns)
        {
            RequireNoNamespace(prefix, ns);
            EndAttribute();
            _current = document.Append(XPathNodeType.Element, document._nameTable.Add(localName), null, _current);
        }

        public override void WriteEndElement()
        {
            EndAttribute();
            if (_current == 0)
                throw new InvalidOperationException("There is no open element to end.");
            document.At(_current).End = document._count - 1;
            _current = document.At(_current).Parent;
        }

        public override void WriteFullEndElement() => WriteEndElement();

        public override void WriteStartAttribute(string? prefix, string localName, string? ns)
        {
            RequireNoNamespace(prefix, ns);
            if (_current == 0)
                throw new InvalidOperationException("An attribute needs an open element.");
            var last = document._count - 1;
            if (last != _current && !(document.At(last).Kind == XPathNodeType.Attribute && document.At(last).Parent == _current))
                throw new InvalidOperationException("Attributes must be written before an element's content.");
            _attribute = document.Append(XPathNodeType.Attribute, document._nameTable.Add(localName), string.Empty, _current);
        }

        public override void WriteEndAttribute() => EndAttribute();

        public override void WriteString(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if (_attribute != None)
            {
                ref var attribute = ref document.At(_attribute);
                attribute.Value = attribute.Value is { Length: > 0 } existing ? existing + text : text;
                return;
            }

            if (_current == 0)
                throw new InvalidOperationException("Text needs an open element.");

            ref var last = ref document.At(document._count - 1);
            if (last.Kind == XPathNodeType.Text && last.Parent == _current)
                last.Value += text;
            else
                document.Append(XPathNodeType.Text, string.Empty, text, _current);
        }

        public override void WriteChars(char[] buffer, int index, int count) =>
            WriteString(new string(buffer, index, count));

        public override void WriteWhitespace(string? ws) => WriteString(ws);

        public override void WriteCharEntity(char ch) => WriteString(ch.ToString());

        public override void WriteSurrogateCharEntity(char lowChar, char highChar) =>
            WriteString(new string([highChar, lowChar]));

        public override void Flush()
        {
        }

        public override void Close()
        {
            WriteEndDocument();
            _closed = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_closed)
                Close();
            base.Dispose(disposing);
        }

        public override string? LookupPrefix(string ns) => ns.Length == 0 ? string.Empty : null;

        public override void WriteBase64(byte[] buffer, int index, int count) => throw Unsupported();

        public override void WriteCData(string? text) => throw Unsupported();

        public override void WriteComment(string? text) => throw Unsupported();

        public override void WriteDocType(string name, string? pubid, string? sysid, string? subset) => throw Unsupported();

        public override void WriteEntityRef(string name) => throw Unsupported();

        public override void WriteProcessingInstruction(string name, string? text) => throw Unsupported();

        public override void WriteRaw(char[] buffer, int index, int count) => throw Unsupported();

        public override void WriteRaw(string data) => throw Unsupported();

        private void EndAttribute() => _attribute = None;

        private static void RequireNoNamespace(string? prefix, string? ns)
        {
            if (!string.IsNullOrEmpty(prefix) || !string.IsNullOrEmpty(ns))
                throw new NotSupportedException("FeatureXML has no namespaces.");
        }

        private static NotSupportedException Unsupported() =>
            new("FeatureXML holds only elements, attributes and text.");
    }

    private sealed class Navigator(FeatureXmlDocument document, int index) : XPathNavigator
    {
        private readonly FeatureXmlDocument _document = document;
        private int _index = index;

        private ref Node Current => ref _document.At(_index);

        public override XmlNameTable NameTable => _document._nameTable;

        public override XPathNodeType NodeType => Current.Kind;

        public override string LocalName => Current.Name;

        public override string Name => Current.Name;

        public override string NamespaceURI => string.Empty;

        public override string Prefix => string.Empty;

        public override string BaseURI => string.Empty;

        public override bool IsEmptyElement =>
            Current.Kind == XPathNodeType.Element && _document.FirstChild(_index) == None;

        public override string Value =>
            Current.Kind is XPathNodeType.Element or XPathNodeType.Root
                ? _document.ConcatenatedText(_index)
                : Current.Value ?? string.Empty;

        public override bool HasAttributes =>
            Current.Kind == XPathNodeType.Element && _document.FirstAttribute(_index) != None;

        public override bool HasChildren =>
            Current.Kind is XPathNodeType.Element or XPathNodeType.Root && _document.FirstChild(_index) != None;

        public override XPathNavigator Clone() => new Navigator(_document, _index);

        public override bool IsSamePosition(XPathNavigator other) =>
            other is Navigator n && ReferenceEquals(n._document, _document) && n._index == _index;

        public override bool MoveTo(XPathNavigator other)
        {
            if (other is not Navigator n || !ReferenceEquals(n._document, _document))
                return false;
            _index = n._index;
            return true;
        }

        public override void MoveToRoot() => _index = 0;

        public override bool MoveToFirstAttribute() =>
            Current.Kind == XPathNodeType.Element && MoveIfAny(_document.FirstAttribute(_index));

        public override bool MoveToNextAttribute() =>
            Current.Kind == XPathNodeType.Attribute && MoveIfAny(_document.NextAttribute(_index));

        public override bool MoveToFirstChild() =>
            Current.Kind is XPathNodeType.Element or XPathNodeType.Root && MoveIfAny(_document.FirstChild(_index));

        public override bool MoveToNext() =>
            Current.Kind is XPathNodeType.Element or XPathNodeType.Text && MoveIfAny(_document.NextSibling(_index));

        public override bool MoveToPrevious() =>
            Current.Kind is XPathNodeType.Element or XPathNodeType.Text && MoveIfAny(_document.PreviousSibling(_index));

        public override bool MoveToParent() => MoveIfAny(Current.Parent);

        public override bool MoveToFirstNamespace(XPathNamespaceScope namespaceScope) => false;

        public override bool MoveToNextNamespace(XPathNamespaceScope namespaceScope) => false;

        public override bool MoveToId(string id) => false;

        public override bool IsDescendant(XPathNavigator? nav) =>
            nav is Navigator n && ReferenceEquals(n._document, _document)
            && n._index > _index && n._index <= Current.End;

        public override XmlNodeOrder ComparePosition(XPathNavigator? nav)
        {
            if (nav is not Navigator n || !ReferenceEquals(n._document, _document))
                return XmlNodeOrder.Unknown;
            return _index == n._index ? XmlNodeOrder.Same
                : _index < n._index ? XmlNodeOrder.Before
                : XmlNodeOrder.After;
        }

        private bool MoveIfAny(int target)
        {
            if (target == None)
                return false;
            _index = target;
            return true;
        }
    }
}
