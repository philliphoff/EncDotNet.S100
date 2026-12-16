using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Generic base class that projects GML-encoded S-100 features into the
/// S-100 Part 9 FeatureXML intermediate format consumed by XSLT portrayal
/// rules.
/// </summary>
/// <remarks>
/// <para>Emits the standard <c>Dataset</c> shape expected by the XSLT
/// pipeline:</para>
/// <code>
/// &lt;Dataset&gt;
///   &lt;Points&gt;…&lt;/Points&gt;
///   &lt;Features&gt;…&lt;/Features&gt;
/// &lt;/Dataset&gt;
/// </code>
/// <para>Every attribute is written as read, with repeated values and nested
/// complex attributes. Subclasses can override
/// <see cref="WriteFeatureExtensions"/> and <see cref="WriteDatasetExtensions"/>
/// to add spec-specific elements (e.g. information types, xlink references),
/// and use <see cref="WriteAttributes"/> to write an information type's
/// attributes the same way.
/// </para>
/// <para>S-411 does not use this class — its FeatureXML is a pass-through
/// of the original GML document.</para>
/// </remarks>
/// <typeparam name="TFeature">
/// The concrete feature type constrained to <see cref="IS100Feature"/>.
/// </typeparam>
public class GmlFeatureXmlSource<TFeature> : IFeatureXmlSource
    where TFeature : IS100Feature
{
    private readonly IReadOnlyList<TFeature> _features;
    private IReadOnlyList<string>? _featureTypes;

    /// <summary>
    /// Initializes a new <see cref="GmlFeatureXmlSource{TFeature}"/>.
    /// </summary>
    public GmlFeatureXmlSource(IReadOnlyList<TFeature> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        _features = features;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> FeatureTypesPresent
    {
        get
        {
            if (_featureTypes is not null) return _featureTypes;
            var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _features)
                types.Add(f.FeatureType);
            _featureTypes = [.. types];
            return _featureTypes;
        }
    }

    /// <inheritdoc/>
    public XmlReader GetFeatureXml(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return BuildFeatureXml().CreateReader();
    }

    private XDocument BuildFeatureXml()
    {
        var pointsElement = new XElement("Points");
        var featuresElement = new XElement("Features");
        int pointCounter = 0;

        foreach (var feature in _features)
        {
            var primitiveType = feature.GeometryType switch
            {
                S100GeometryType.Point => "Point",
                S100GeometryType.Curve => "Curve",
                S100GeometryType.Surface => "Surface",
                _ => "NoGeometry",
            };

            var featureElement = new XElement(feature.FeatureType,
                new XAttribute("id", feature.Id),
                new XAttribute("primitive", primitiveType));

            switch (feature.GeometryType)
            {
                case S100GeometryType.Point:
                    foreach (var (lat, lon) in feature.Points)
                        EmitPointRef(pointsElement, featureElement, ref pointCounter, lat, lon);
                    break;

                case S100GeometryType.Curve:
                    foreach (var curve in feature.Curves)
                        foreach (var (lat, lon) in curve)
                            EmitPointRef(pointsElement, featureElement, ref pointCounter, lat, lon);
                    break;

                case S100GeometryType.Surface:
                    foreach (var (lat, lon) in feature.ExteriorRing)
                        EmitPointRef(pointsElement, featureElement, ref pointCounter, lat, lon);
                    break;
            }

            WriteAttributes(featureElement, feature.Attributes);

            WriteFeatureExtensions(feature, featureElement);

            featuresElement.Add(featureElement);
        }

        var root = new XElement("Dataset",
            pointsElement,
            featuresElement);

        WriteDatasetExtensions(root);

        return new XDocument(root);
    }

    /// <summary>
    /// Called after attributes and complex attributes have been written to a
    /// feature element. Override to add spec-specific elements such as xlink
    /// references or information-type associations.
    /// </summary>
    protected virtual void WriteFeatureExtensions(TFeature feature, XElement featureElement)
    {
    }

    /// <summary>
    /// Called after all features have been written to the root <c>Dataset</c>
    /// element. Override to add spec-specific dataset-level elements such as
    /// an <c>InformationTypes</c> section.
    /// </summary>
    protected virtual void WriteDatasetExtensions(XElement root)
    {
    }

    /// <summary>
    /// Writes every attribute of <paramref name="attributes"/> into
    /// <paramref name="target"/>, in encoded order: one element per value of a
    /// multi-valued attribute, and nested elements for complex attributes
    /// (S-100 Part 9 §9-7 input schema). An attribute present without a value,
    /// and a complex attribute left with no valued sub-attribute, is not
    /// written, so a rule's existence test sees only attributes that carry a
    /// value. An enumeration is written as its code (S-100 Part 10b
    /// §10b-8.2.4), which is what portrayal rules compare against.
    /// </summary>
    /// <param name="target">The feature or information type element.</param>
    /// <param name="attributes">The attributes to write.</param>
    protected void WriteAttributes(XElement target, S100AttributeSet attributes)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(attributes);
        foreach (var attribute in attributes)
        {
            if (BuildAttributeElement(attribute) is { } element)
                target.Add(element);
        }
    }

    /// <summary>
    /// Builds the element for one attribute: its value for a simple
    /// attribute, passed through <see cref="TransformAttributeValue"/>, or its
    /// sub-attributes for a complex one; <c>null</c> when it has no value.
    /// </summary>
    /// <param name="attribute">The attribute instance.</param>
    private XElement? BuildAttributeElement(S100Attribute attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        if (!attribute.IsComplex)
        {
            return string.IsNullOrEmpty(attribute.Value)
                ? null
                : new XElement(attribute.Code, TransformAttributeValue(attribute.Code, attribute.Value));
        }

        var element = new XElement(attribute.Code);
        WriteAttributes(element, attribute.SubAttributes);
        return element.HasElements ? element : null;
    }

    /// <summary>
    /// Transforms an attribute value before it is written to the FeatureXML.
    /// Default returns the value unchanged. Override for specs whose upstream
    /// XSLT portrayal rules require attribute values in a canonical form
    /// (e.g. listed-value numeric codes rather than the human-readable
    /// labels emitted by some producers).
    /// </summary>
    /// <param name="code">The attribute code.</param>
    /// <param name="value">The original attribute value.</param>
    /// <returns>The value to write into FeatureXML.</returns>
    protected virtual string TransformAttributeValue(string code, string value) => value;

    /// <summary>Emits a point into the registry and a reference into the feature.</summary>
    protected static void EmitPointRef(
        XElement pointsElement,
        XElement featureElement,
        ref int counter,
        double lat,
        double lon)
    {
        var pointId = $"p{++counter}";
        pointsElement.Add(new XElement("Point",
            new XAttribute("id", pointId),
            new XAttribute("lat", lat.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("lon", lon.ToString(CultureInfo.InvariantCulture))));
        featureElement.Add(new XElement("Point", new XAttribute("ref", pointId)));
    }
}
