using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Xslt;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Builds a <see cref="VectorPipeline"/> that runs a test catalogue's entry
/// rule (chosen by <see cref="PortrayalEngineSelector"/>) over a FeatureXML
/// source, as the vector dataset processors do for an XSLT catalogue.
/// </summary>
internal static class XsltTestPipeline
{
    public static VectorPipeline Create(IFeatureXmlSource source, IVectorPortrayalCatalogue catalogue) =>
        new(new XsltRuleExecutor(source, catalogue, PortrayalEngineSelector.Select(catalogue.Rules).EntryRule));

    public static Task<IVectorLayer> ProcessAsync(
        IFeatureXmlSource source, IVectorPortrayalCatalogue catalogue, CancellationToken cancellationToken) =>
        Create(source, catalogue).ProcessAsync(catalogue, cancellationToken: cancellationToken);
}
