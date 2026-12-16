using System.Globalization;
using System.Text;
using System.Xml;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Writes the S-100 Part 9 FeatureXML input (Part 9 §9-7) that XSLT portrayal
/// rules read, from an <see cref="IPortrayalDataView"/>, whatever the
/// dataset's encoding.
/// </summary>
/// <remarks>
/// <para>The document has this shape:</para>
/// <code>
/// &lt;Dataset&gt;
///   &lt;Points&gt;&lt;Point id="p1" lat="…" lon="…"/&gt;…&lt;/Points&gt;
///   &lt;Features&gt;
///     &lt;FeatureCode id="…" primitive="Point|Curve|Surface|NoGeometry"&gt;
///       &lt;Point ref="p1"/&gt;…
///       &lt;attributeCode&gt;value&lt;/attributeCode&gt;…
///       &lt;complexCode&gt;&lt;subCode&gt;…&lt;/subCode&gt;&lt;/complexCode&gt;…
///       &lt;roleCode featureRef="…"/&gt; or &lt;roleCode informationRef="…"/&gt;…
///     &lt;/FeatureCode&gt;
///   &lt;/Features&gt;
///   &lt;InformationTypes&gt;
///     &lt;InformationCode id="…"&gt;attributes and associations&lt;/InformationCode&gt;
///   &lt;/InformationTypes&gt;
/// &lt;/Dataset&gt;
/// </code>
/// <para>
/// <b>Geometry.</b> A feature's primitive is that of its first spatial
/// association. Its positions are registered under <c>Points</c> in document
/// order and referenced from the feature: every position of its point and
/// multi-point objects, every position of its curves in order (a composite
/// curve's components and a reversed curve's positions as Part 13 orders them),
/// or the exterior ring of its first surface.
/// </para>
/// <para>
/// <b>Attributes</b> are written as the view visits them
/// (<see cref="IPortrayalDataView.VisitAttributes"/>): one element per value of
/// a multi-valued attribute, nested elements for complex attributes. A complex
/// attribute instance with no valued sub-attribute is not written, so a rule's
/// existence test sees only attributes that carry a value. Data-level
/// adaptations, such as S-201's listed-value labels, are view decorators.
/// </para>
/// <para>
/// <b>Associations</b> of features and information types are written
/// generically as an element named after the role (the association code when
/// the role is unknown) whose <c>featureRef</c> or <c>informationRef</c>
/// attribute is the target's identifier. Rules resolve them with
/// <c>/Dataset/Features/*[@id=$ref]</c> and
/// <c>/Dataset/InformationTypes/*[@id=$ref]</c>.
/// </para>
/// <para>
/// The document is written with a forward-only <see cref="XmlWriter"/> into a
/// buffer, with no intermediate tree, and read back by the
/// <see cref="XmlReader"/> that <see cref="GetFeatureXml"/> returns.
/// </para>
/// </remarks>
public sealed class FeatureXmlWriter : IFeatureXmlSource
{
    private static readonly XmlWriterSettings WriterSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        OmitXmlDeclaration = true,
        Indent = false,
        CheckCharacters = false,
        CloseOutput = false,
    };

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        CheckCharacters = false,
        CloseInput = true,
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
    };

    private readonly IPortrayalDataView _view;
    private IReadOnlyList<string>? _featureTypes;

    /// <summary>Creates a writer over <paramref name="view"/>.</summary>
    /// <param name="view">The dataset to write.</param>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is <see langword="null"/>.</exception>
    public FeatureXmlWriter(IPortrayalDataView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _view = view;
    }

    /// <inheritdoc/>
    /// <remarks>The distinct feature type codes of the view, compared case-insensitively; computed once.</remarks>
    public IReadOnlyList<string> FeatureTypesPresent
    {
        get
        {
            if (_featureTypes is not null)
                return _featureTypes;

            var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var handle in _view.FeatureHandles)
                types.Add(_view.GetCode(handle));
            return _featureTypes = [.. types];
        }
    }

    /// <inheritdoc/>
    public XmlReader GetFeatureXml(CancellationToken cancellationToken = default)
    {
        var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, WriterSettings))
            Write(writer, cancellationToken);
        buffer.Position = 0;
        return XmlReader.Create(buffer, ReaderSettings);
    }

    /// <summary>
    /// Writes the FeatureXML document to <paramref name="writer"/>.
    /// </summary>
    /// <param name="writer">The destination.</param>
    /// <param name="cancellationToken">Checked between features.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public void Write(XmlWriter writer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);
        cancellationToken.ThrowIfCancellationRequested();

        var features = _view.FeatureHandles;
        var positions = new List<GeoPosition>();

        writer.WriteStartElement("Dataset");

        // Points first, numbered in feature order, as the features reference them.
        writer.WriteStartElement("Points");
        var pointId = 0;
        foreach (var handle in features)
        {
            cancellationToken.ThrowIfCancellationRequested();
            positions.Clear();
            CollectGeometry(handle, positions);
            foreach (var position in positions)
            {
                writer.WriteStartElement("Point");
                writer.WriteAttributeString("id", PointId(++pointId));
                writer.WriteAttributeString("lat", position.Latitude.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("lon", position.Longitude.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }
        }

        writer.WriteEndElement();

        var attributes = new AttributeWriter(writer);
        writer.WriteStartElement("Features");
        pointId = 0;
        foreach (var handle in features)
        {
            cancellationToken.ThrowIfCancellationRequested();
            positions.Clear();
            var primitive = CollectGeometry(handle, positions);

            writer.WriteStartElement(ElementName(_view.GetCode(handle)));
            writer.WriteAttributeString("id", _view.GetExternalId(handle));
            writer.WriteAttributeString("primitive", primitive);
            for (var i = 0; i < positions.Count; i++)
            {
                writer.WriteStartElement("Point");
                writer.WriteAttributeString("ref", PointId(++pointId));
                writer.WriteEndElement();
            }

            _view.VisitAttributes(handle, attributes);
            WriteAssociations(writer, handle);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();

        writer.WriteStartElement("InformationTypes");
        foreach (var handle in _view.InformationHandles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartElement(ElementName(_view.GetCode(handle)));
            writer.WriteAttributeString("id", _view.GetExternalId(handle));
            _view.VisitAttributes(handle, attributes);
            WriteAssociations(writer, handle);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static string PointId(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"p{ordinal}");

    // XML element names from catalogue codes. Codes are normally NCNames; a
    // numeric fallback code (an ISO 8211 code its dataset doesn't name) is
    // encoded so the document stays well formed.
    private static string ElementName(string code) =>
        code.Length > 0 && (char.IsAsciiLetter(code[0]) || code[0] == '_') && IsPlainName(code)
            ? code
            : XmlConvert.EncodeLocalName(code.Length == 0 ? "_" : code) ?? "_";

    private static bool IsPlainName(string code)
    {
        foreach (var c in code)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-' && c != '.')
                return false;
        }

        return true;
    }

    private void WriteAssociations(XmlWriter writer, int handle)
    {
        foreach (var association in _view.GetAssociations(handle))
        {
            var name = association.RoleCode ?? association.AssociationCode;
            if (string.IsNullOrEmpty(name))
                continue;

            writer.WriteStartElement(ElementName(name));
            writer.WriteAttributeString(
                association.Kind == PortrayalAssociationKind.Information ? "informationRef" : "featureRef",
                _view.GetExternalId(association.Target));
            writer.WriteEndElement();
        }
    }

    // Collects the positions the feature's FeatureXML references and returns its primitive.
    private string CollectGeometry(int handle, List<GeoPosition> positions)
    {
        var associations = _view.GetSpatialAssociations(handle);
        if (associations.Count == 0)
            return "NoGeometry";

        var primitive = Primitive(associations[0].Spatial.Type);
        foreach (var association in associations)
        {
            if (Primitive(association.Spatial.Type) != primitive)
                continue;

            if (primitive == "Surface")
            {
                if (_view.GetSpatial(association.Spatial) is SpatialSurface { ExteriorRing: { } exterior })
                {
                    AddCurve(exterior, positions);
                    break;
                }

                continue;
            }

            if (primitive == "Curve")
                AddCurve(association, positions);
            else
                AddPoints(association.Spatial, positions);
        }

        return primitive;
    }

    private static string Primitive(SpatialType type) => type switch
    {
        SpatialType.Point or SpatialType.MultiPoint => "Point",
        SpatialType.Curve or SpatialType.CompositeCurve => "Curve",
        SpatialType.Surface => "Surface",
        _ => "NoGeometry",
    };

    private void AddPoints(SpatialId id, List<GeoPosition> positions)
    {
        switch (_view.GetSpatial(id))
        {
            case SpatialPoint point:
                positions.Add(point.Position);
                break;
            case SpatialMultiPoint multi:
                positions.AddRange(multi.Positions);
                break;
        }
    }

    private void AddCurve(SpatialAssociation association, List<GeoPosition> positions)
    {
        var start = positions.Count;
        switch (_view.GetSpatial(association.Spatial))
        {
            case SpatialCurve curve:
                if (curve.StartPoint is { } startPoint && _view.GetSpatial(startPoint) is SpatialPoint first)
                    positions.Add(first.Position);
                positions.AddRange(curve.ControlPoints);
                if (curve.EndPoint is { } endPoint && _view.GetSpatial(endPoint) is SpatialPoint last)
                    positions.Add(last.Position);
                break;
            case SpatialCompositeCurve composite:
                foreach (var component in composite.Components)
                    AddCurve(component, positions);
                break;
            default:
                return;
        }

        if (association.Orientation == SpatialOrientation.Reverse)
            positions.Reverse(start, positions.Count - start);
    }

    // Writes attribute elements, opening a complex attribute's element only
    // once it has a valued sub-attribute.
    private sealed class AttributeWriter(XmlWriter writer) : IPortrayalAttributeVisitor
    {
        private readonly List<string> _open = [];
        private int _written;

        public void SimpleAttribute(string code, string value)
        {
            for (; _written < _open.Count; _written++)
                writer.WriteStartElement(ElementName(_open[_written]));
            writer.WriteElementString(ElementName(code), value);
        }

        public void BeginComplexAttribute(string code) => _open.Add(code);

        public void EndComplexAttribute()
        {
            if (_open.Count == 0)
                return;
            if (_written == _open.Count)
            {
                writer.WriteEndElement();
                _written--;
            }

            _open.RemoveAt(_open.Count - 1);
        }
    }
}
