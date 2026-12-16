using System.Xml.XPath;

namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Provides S-100 Part 9 FeatureXML for vector portrayal pipeline consumption.
/// Implementations project dataset features (e.g. from ISO 8211 records) into
/// the XML intermediate form that XSLT portrayal rules operate on.
/// </summary>
public interface IFeatureXmlSource
{
    /// <summary>
    /// Returns the feature type codes present in the dataset, used to select
    /// applicable portrayal rules before running any XSLT transforms.
    /// </summary>
    IReadOnlyList<string> FeatureTypesPresent { get; }

    /// <summary>
    /// Returns the S-100 FeatureXML document (Part 9 §9-7) as a navigator, on
    /// the root, over the read-only store the XSLT processor reads. Each call
    /// returns a new document.
    /// </summary>
    /// <param name="cancellationToken">
    /// Signals that the render has been cancelled. Implementations project
    /// FeatureXML from already-in-memory dataset state, so the work is
    /// CPU-bound rather than I/O-bound; the token lets a long projection be
    /// abandoned cooperatively (the method remains synchronous).
    /// </param>
    XPathNavigator GetFeatureXml(CancellationToken cancellationToken = default);
}
