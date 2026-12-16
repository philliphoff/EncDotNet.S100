using System.Diagnostics;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using System.Xml.Xsl;
using EncDotNet.S100.Diagnostics;

namespace EncDotNet.S100.Pipelines.Vector.Xslt;

/// <summary>
/// Executes the S-100 Part 9 §9-10 XSLT portrayal engine and returns typed
/// drawing instructions. This is the XSLT-engine sibling of the Lua
/// <see cref="Lua.LuaRuleExecutor"/> under the shared
/// <see cref="IVectorRuleExecutor"/> contract.
/// </summary>
/// <remarks>
/// <para>
/// The executor transforms the dataset's FeatureXML with one entry rule — the
/// top-level template <see cref="PortrayalEngineSelector"/> chose (Part 9
/// §9-13.3.29 makes a catalogue's top-level templates alternatives, not
/// passes) — and reads the result with <see cref="Part9DisplayListReader"/>.
/// The entry rule pulls in its sub-templates with <c>xsl:include</c> or
/// <c>xsl:import</c>.
/// </para>
/// <para>
/// Instances are <b>render-bound</b>: the FeatureXML source, catalogue, entry
/// rule and viewport are captured at construction and read at
/// <see cref="ExecuteAsync"/> time. Construct a fresh executor per render; it
/// is cheap, because the compiled transform is cached in the catalogue. The
/// <see cref="MarinerSettings"/> argument to <see cref="ExecuteAsync"/> is
/// ignored: the XSLT engine is driven by the colour palette, display mode and
/// viewport scale, not mariner preferences.
/// </para>
/// </remarks>
public sealed class XsltRuleExecutor : IVectorRuleExecutor
{
    private readonly IFeatureXmlSource _source;
    private readonly IVectorPortrayalCatalogue _catalogue;
    private readonly PortrayalRule _entryRule;
    private readonly Viewport? _viewport;

    /// <summary>Initialises a new render-bound XSLT rule executor.</summary>
    /// <param name="source">Supplies the S-100 Part 9 FeatureXML to transform.</param>
    /// <param name="catalogue">Supplies the compiled XSLT transform and the active colour palette and display mode.</param>
    /// <param name="entryRule">
    /// The top-level XSLT rule to run, usually
    /// <see cref="PortrayalEngineSelection.EntryRule"/>.
    /// </param>
    /// <param name="viewport">Optional viewport; when supplied its scale denominator is passed to the rule as the <c>displayScale</c> XSLT parameter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/>, <paramref name="catalogue"/> or <paramref name="entryRule"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="entryRule"/> is not an XSLT rule.</exception>
    public XsltRuleExecutor(
        IFeatureXmlSource source,
        IVectorPortrayalCatalogue catalogue,
        PortrayalRule entryRule,
        Viewport? viewport = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(entryRule);
        if (entryRule.Type != PortrayalRuleType.Xslt)
            throw new ArgumentException($"Rule '{entryRule.Name}' is not an XSLT rule.", nameof(entryRule));
        _source = source;
        _catalogue = catalogue;
        _entryRule = entryRule;
        _viewport = viewport;
    }

    /// <summary>
    /// The number of distinct dataset feature types observed during the most
    /// recent <see cref="ExecuteAsync"/> call, for process-level telemetry.
    /// </summary>
    public int LastFeatureTypeCount { get; private set; }

    /// <inheritdoc />
    /// <remarks>The <paramref name="mariner"/> argument is ignored; see the type remarks.</remarks>
    public async Task<IReadOnlyList<DrawingInstruction>> ExecuteAsync(MarinerSettings mariner, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageTag = new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "vector");

        var featureTypes = _source.FeatureTypesPresent;
        PipelineMetrics.FeaturesIn.Record(featureTypes.Count, stageTag);
        LastFeatureTypeCount = featureTypes.Count;

        // Stage 1 — load FeatureXML into the read-only store the XSLT
        // processor navigates (the store it would build from a reader itself).
        XPathDocument featureDoc;
        using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.feature_xml"))
        {
            var stageStart = Stopwatch.GetTimestamp();
            using (var reader = _source.GetFeatureXml(cancellationToken))
            {
                featureDoc = new XPathDocument(reader, XmlSpace.Preserve);
            }
            RecordStageDuration(stageStart, "feature_xml");
        }

        // Stage 2 — XSLT transformation
        XDocument drawingInstructionsDoc;
        using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.xslt"))
        {
            var stageStart = Stopwatch.GetTimestamp();
            drawingInstructionsDoc = await RunEntryRuleAsync(featureDoc, cancellationToken).ConfigureAwait(false);
            RecordStageDuration(stageStart, "xslt");
        }

        // Stage 3 — assemble typed drawing instructions from the XSLT output
        // using the canonical S-100 Part 9 lower-camel-case display-list reader.
        List<DrawingInstruction> instructions;
        using (Telemetry.ActivitySource.StartActivity("s100.pipeline.vector.stage.assemble"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stageStart = Stopwatch.GetTimestamp();
            instructions = Part9DisplayListReader.Read(drawingInstructionsDoc).ToList();
            RecordStageDuration(stageStart, "assemble");
            PipelineMetrics.StageInstructionsCount.Record(
                instructions.Count,
                new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, "assemble"));
        }

        return instructions;
    }

    private static void RecordStageDuration(long stageStart, string stageName)
    {
        PipelineMetrics.StageDuration.Record(
            (Stopwatch.GetTimestamp() - stageStart) * 1000.0 / Stopwatch.Frequency,
            new KeyValuePair<string, object?>(TelemetryTags.PipelineStage, stageName));
    }

    private async Task<XDocument> RunEntryRuleAsync(XPathDocument featureDoc, CancellationToken cancellationToken)
    {
        var drawingInstructions = new XElement("DrawingInstructions");

        // A single XslCompiledTransform.Transform call is not interruptible,
        // so cancellation is honoured before it starts.
        cancellationToken.ThrowIfCancellationRequested();

        var args = new XsltArgumentList();

        // Pass colour palette tokens as XSLT parameters
        foreach (var (token, color) in _catalogue.ActivePalette.Colors)
        {
            // Some product specs (e.g. S-122) include colour tokens whose
            // names are not valid XML NCNames (e.g. "00011"). XSLT
            // parameter names must be NCNames, so skip any that aren't —
            // the XSLT cannot reference them by name in any case.
            if (!IsValidNCName(token))
            {
                continue;
            }

            args.AddParam(token, string.Empty, color);
        }

        // Pass display scale if a viewport is available
        if (_viewport is not null)
        {
            args.AddParam("displayScale", string.Empty, _viewport.ScaleDenominator);
        }

        // Pass the active S-100 Part 9 §11.7 display-mode id (empty when
        // none is active). Rules that don't declare a `displayMode` param
        // ignore it, so this is harmless across every spec; the S-411
        // adapter branches its colour ramp on it.
        args.AddParam("displayMode", string.Empty, _catalogue.DisplayModes.ActiveDisplayModeId ?? string.Empty);

        var transform = await _catalogue.GetCompiledRuleAsync(_entryRule.Name, cancellationToken).ConfigureAwait(false);
        var resultFragment = new XDocument();

        var transformStart = Stopwatch.GetTimestamp();
        using (var transformActivity = Telemetry.ActivitySource.StartActivity("s100.xslt.transform"))
        {
            transformActivity?.SetTag(TelemetryTags.XsltRule, _entryRule.Name);

            using (var writer = resultFragment.CreateWriter())
            {
                transform.Transform(featureDoc, args, writer);
            }
        }
        PipelineMetrics.XsltTransformDuration.Record(
            (Stopwatch.GetTimestamp() - transformStart) * 1000.0 / Stopwatch.Frequency,
            new KeyValuePair<string, object?>(TelemetryTags.XsltRule, _entryRule.Name));

        if (resultFragment.Root is not null)
        {
            drawingInstructions.Add(resultFragment.Root.Elements());
        }

        return new XDocument(drawingInstructions);
    }

    private static bool IsValidNCName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        try
        {
            XmlConvert.VerifyNCName(name);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
