using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Gives XSLT rules the dataset's source document unchanged instead of the
/// Part 9 §9-7 FeatureXML, for a catalogue whose rules are written against the
/// encoding rather than the data input schema (encoding-independent portrayal
/// design note §6, hook H0; S-411's upstream rules match
/// <c>ice:IceDataSet</c> / <c>ice:seaice</c>).
/// </summary>
/// <remarks>
/// The source document is the whole dataset: a feature the render leaves out
/// of the data view is still in it, so a product that filters features per
/// render shouldn't pass its source through.
/// </remarks>
public sealed class SourceDocumentFeatureXmlSource : IFeatureXmlSource
{
    private readonly XDocument _document;
    private readonly IPortrayalDataView _view;
    private IReadOnlyList<string>? _featureTypes;

    /// <summary>Creates the source.</summary>
    /// <param name="document">The dataset's source document.</param>
    /// <param name="view">The dataset's data view, which names the feature types present.</param>
    public SourceDocumentFeatureXmlSource(XDocument document, IPortrayalDataView view)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(view);
        _document = document;
        _view = view;
    }

    /// <inheritdoc/>
    /// <remarks>The codes of the view's features, distinct, in dataset order.</remarks>
    public IReadOnlyList<string> FeatureTypesPresent => _featureTypes ??= ReadFeatureTypes();

    /// <inheritdoc/>
    public XPathNavigator GetFeatureXml(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = _document.CreateReader();
        return new XPathDocument(reader, XmlSpace.Preserve).CreateNavigator();
    }

    private string[] ReadFeatureTypes()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var types = new List<string>();
        foreach (var handle in _view.FeatureHandles)
        {
            var code = _view.GetCode(handle);
            if (seen.Add(code))
                types.Add(code);
        }

        return [.. types];
    }
}
