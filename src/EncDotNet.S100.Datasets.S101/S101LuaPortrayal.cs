using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// The S-101 Lua portrayal (S-100 Part 9a) of S-101, S-401 and S-57 cells (the
/// last after translation to an <see cref="S101Dataset"/>): the product-neutral
/// <see cref="LuaRuleExecutor"/> and Part 13 host,
/// <see cref="PortrayalLuaDataProvider"/>, over the dataset's
/// <see cref="S101PortrayalDataView"/>, with the S-101 seams added.
/// </summary>
/// <remarks>
/// <para>
/// The S-101 workarounds (<see cref="S101PortrayalWorkarounds"/>, design note
/// §6) are matched once per catalogue and applied through their hooks: the
/// legacy feature-name view (H3), the catalogue preludes run after the
/// standard host shims (H2) and the SAFCON label merge (H5). The water-level
/// shift is a feature, applied to the data view below them
/// (<see cref="CreateDataView"/>). The executor also gets the shared
/// <see cref="LuaContextParameterBindings"/>, a feature anchor provider for
/// augmented arcs and rays and a spatial-reference resolver that honours
/// curve masks (S-100 Part 9a §9a-11.2.1; S-101 PS §4.8.3).
/// </para>
/// <para>
/// Lua names features by number, <c>1</c> to <c>N</c> in dataset order;
/// drawing instructions name them by record id (<c>RCID</c>), the view's
/// external identifier, which pick, the instruction cache and
/// <see cref="LuaPortrayalSession.Portray"/> use.
/// </para>
/// </remarks>
public static class S101LuaPortrayal
{
    /// <summary>The telemetry tag of the S-101 Lua pass; S-401 and S-57 share it.</summary>
    public const string ProductTag = "S-101";

    /// <summary>
    /// Creates the rule executor for a dataset: the catalogue's entry rule
    /// (<see cref="VectorPortrayalCatalogue.SelectEngine"/>, S-100 Part 9a
    /// §9a-13) run over the dataset's data view with the matched workarounds.
    /// </summary>
    /// <param name="luaEngine">The sandboxed Lua engine.</param>
    /// <param name="dataset">The S-101 dataset to portray.</param>
    /// <param name="catalogue">The S-101 or S-401 portrayal catalogue (Lua rules).</param>
    /// <param name="featureCatalogue">The matching feature catalogue (ISO 19110).</param>
    /// <param name="verticalShift">The water level to apply to depths and vertical clearances, or <see langword="null"/> for charted values.</param>
    /// <param name="workarounds">
    /// The workarounds matched for <paramref name="catalogue"/>, or
    /// <see langword="null"/> to match <see cref="S101PortrayalWorkarounds.All"/> here.
    /// </param>
    /// <returns>The executor.</returns>
    /// <exception cref="ArgumentException"><paramref name="catalogue"/> is not a Lua catalogue.</exception>
    /// <exception cref="PortrayalCatalogueLoadException"><paramref name="catalogue"/> has no single entry rule.</exception>
    public static LuaRuleExecutor CreateRuleExecutor(
        ILuaEngine luaEngine,
        S101Dataset dataset,
        VectorPortrayalCatalogue catalogue,
        FeatureCatalogue featureCatalogue,
        S101VerticalShift? verticalShift = null,
        PortrayalWorkaroundSet? workarounds = null)
    {
        ArgumentNullException.ThrowIfNull(luaEngine);
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(featureCatalogue);

        var selection = catalogue.SelectEngine();
        if (selection.Engine != PortrayalRuleType.Lua)
        {
            throw new ArgumentException(
                $"The {catalogue.Spec.Name} portrayal catalogue is an XSLT catalogue; the S-101 Lua portrayal needs Lua rules.",
                nameof(catalogue));
        }

        workarounds ??= S101PortrayalWorkarounds.Match(catalogue, featureCatalogue);
        var view = CreateDataView(dataset, featureCatalogue, verticalShift, workarounds);
        return new LuaRuleExecutor(
            luaEngine,
            catalogue,
            new PortrayalLuaDataProviderFactory(view, featureCatalogue, workarounds.PreludeScripts),
            ProductTag,
            workarounds.ApplyContextParameters(LuaContextParameterBindings.All),
            new S101FeatureAnchorProvider(dataset),
            workarounds.CreateTransforms(view),
            new S101SpatialReferenceResolver(dataset),
            selection.EntryRule.FileName);
    }

    /// <summary>
    /// Creates the data view the S-101 rules read: the dataset's
    /// <see cref="S101PortrayalDataView"/>, with the water level applied when
    /// given, wrapped in the matched data-view workarounds (design note §6,
    /// hook H3), such as <see cref="S101PortrayalWorkarounds.LegacyFeatureNames"/>.
    /// </summary>
    /// <param name="dataset">The S-101 dataset.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    /// <param name="verticalShift">The water level to apply, or <see langword="null"/> for charted values.</param>
    /// <param name="workarounds">
    /// The matched workarounds, or <see langword="null"/> to match
    /// <see cref="S101PortrayalWorkarounds.All"/> for the feature catalogue's product.
    /// </param>
    /// <returns>The view; build it once per dataset and share it between renders.</returns>
    public static IPortrayalDataView CreateDataView(
        S101Dataset dataset,
        FeatureCatalogue featureCatalogue,
        S101VerticalShift? verticalShift = null,
        PortrayalWorkaroundSet? workarounds = null)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        var records = new S101PortrayalDataView(dataset, featureCatalogue);
        IPortrayalDataView view = verticalShift is { } shift ? new S101WaterLevelView(records, shift) : records;
        return (workarounds ?? MatchFor(featureCatalogue)).Decorate(view);
    }

    /// <summary>
    /// Creates a render-scoped Part 13 host over the dataset's data view
    /// (<see cref="CreateDataView"/>), with the workarounds of
    /// <see cref="S101PortrayalWorkarounds.All"/> that apply to the Lua
    /// catalogue of the feature catalogue's product (S-101 or S-401).
    /// </summary>
    /// <param name="dataset">The S-101 dataset.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    /// <param name="verticalShift">The water level to apply, or <see langword="null"/> for charted values.</param>
    /// <param name="trace">
    /// Receives the rules' <c>Debug.Trace</c> output and host diagnostics;
    /// <see langword="null"/> writes them to <see cref="System.Diagnostics.Trace"/>,
    /// which keeps expected fallbacks (such as <c>OBSTRN07</c> drawing the
    /// default symbol for a feature with neither <c>valueOfSounding</c> nor
    /// <c>defaultClearanceDepth</c>) off standard output.
    /// </param>
    /// <returns>The provider.</returns>
    public static PortrayalLuaDataProvider CreateDataProvider(
        S101Dataset dataset,
        FeatureCatalogue featureCatalogue,
        S101VerticalShift? verticalShift = null,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        var workarounds = MatchFor(featureCatalogue);
        return new(CreateDataView(dataset, featureCatalogue, verticalShift, workarounds), featureCatalogue, trace, workarounds.PreludeScripts);
    }

    internal static ILuaDataProviderFactory CreateDataProviderFactory(
        S101Dataset dataset, FeatureCatalogue featureCatalogue, S101VerticalShift? verticalShift)
    {
        var workarounds = MatchFor(featureCatalogue);
        return new PortrayalLuaDataProviderFactory(
            CreateDataView(dataset, featureCatalogue, verticalShift, workarounds), featureCatalogue, workarounds.PreludeScripts);
    }

    // The workarounds for the Lua catalogue of the feature catalogue's product.
    private static PortrayalWorkaroundSet MatchFor(FeatureCatalogue featureCatalogue) =>
        S101PortrayalWorkarounds.Match(
            string.Equals(featureCatalogue.ProductId, S401PortrayalPatches.ProductId, StringComparison.Ordinal) ? "S-401" : "S-101",
            featureCatalogue);

    /// <summary>
    /// Lua patch that corrects the upstream <c>GetFeatureName</c> and
    /// <c>PortrayFeatureName</c> functions in <c>PortrayalModel.lua</c>. The
    /// upstream implementation requires both <c>name</c> AND <c>nameUsage</c>
    /// on every <c>featureName</c> entry, but the S-101 Feature Catalogue
    /// (Editions 1.x to 2.1.0) declares <c>nameUsage</c> with multiplicity
    /// <c>0..1</c> — it is optional. FC-conformant ENCs that omit
    /// <c>nameUsage</c> for a single default-display name would get no label
    /// rendered at all.
    /// <para/>
    /// This patch reimplements the global <c>GetFeatureName</c> (and the
    /// <c>PortrayFeatureName</c> helper that wraps it) so a missing
    /// <c>nameUsage</c> is treated as <c>1</c> (Default Name Display),
    /// matching the FC's optional semantics. It reads the language from
    /// whichever parameter the catalogue declares: <c>PreferredLanguage</c>
    /// (S-101 PC 2.1.0, an ordered comma-separated list of ISO 639-2/T codes,
    /// tried in order) or <c>NationalLanguage</c> (S-101 PC 2.0.0 and S-401, a
    /// single code). A name in a preferred language with <c>nameUsage</c> 1,
    /// 2 or absent wins; otherwise the first default-display name is used, as
    /// upstream does.
    /// <para/>
    /// A name labelled <c>und</c> (ISO 639-2 undetermined) is national text whose
    /// language the producer didn't state, as in cells converted from S-57
    /// (S-65 Annex B §14). It stands for any preferred language other than
    /// English that no label matches. <c>GetInformationText</c> chooses its
    /// text the same way. <see cref="EncDotNet.S100.Pipelines.PreferredLanguages.BestMatch"/> is the
    /// same rule for hosts.
    /// </summary>
    internal const string FeatureNamePatch = """
        local function _preferredLanguages(contextParameters)
            local languages = {}
            local raw = contextParameters._underlyingTable
            local value = nil
            if raw == nil then
                return languages
            elseif raw.PreferredLanguage ~= nil then
                value = contextParameters.PreferredLanguage
            elseif raw.NationalLanguage ~= nil then
                value = contextParameters.NationalLanguage
            end
            if type(value) == 'string' then
                for language in string.gmatch(value, '([^,%s]+)') do
                    languages[#languages + 1] = language
                end
            end
            return languages
        end

        -- The first usable item in a preferred language. An item labelled 'und'
        -- (undetermined) is national text, so it stands for a preferred
        -- language other than English that no label matches, and comes before
        -- an English item the mariner ranked lower.
        local function _inPreferredLanguage(items, contextParameters, isUsable)
            local function labelled(language)
                for _, item in ipairs(items) do
                    if item.language and string.lower(item.language) == language and isUsable(item) then
                        return item
                    end
                end
                return nil
            end

            local wantsNational = false
            for _, language in ipairs(_preferredLanguages(contextParameters)) do
                local item = nil
                if language == 'eng' and wantsNational then
                    item = labelled('und')
                end
                item = item or labelled(language)
                if item then
                    return item
                end
                wantsNational = wantsNational or language ~= 'eng'
            end

            return wantsNational and labelled('und') or nil
        end

        function GetFeatureName(feature, contextParameters)
            -- Match upstream featurePortrayal:GetFeatureName side effect so
            -- main.lua's fallback PortrayFeatureName guard sees this call and
            -- does not re-emit the name with a different default offset.
            if feature._featurePortrayal then
                feature._featurePortrayal.GetFeatureNameCalled = true
            end

            if not feature['!featureName'] or #feature.featureName == 0 then
                return nil
            end

            local preferred = _inPreferredLanguage(feature.featureName, contextParameters, function(featureName)
                local nameUsage = featureName.nameUsage
                return featureName.name and (nameUsage == nil or nameUsage == 1 or nameUsage == 2)
            end)
            if preferred then
                return preferred.name
            end

            for _, featureName in ipairs(feature.featureName) do
                local nameUsage = featureName.nameUsage
                if featureName.name and (nameUsage == nil or nameUsage == 1) then
                    return featureName.name
                end
            end

            return nil
        end

        function PortrayFeatureName(feature, featurePortrayal, contextParameters, textViewingGroup, textPriority, viewingGroup, priority, textStyleInstructions)
            local name = GetFeatureName(feature, contextParameters)
            if name then
                local textStyle = textStyleInstructions or 'FontColor:CHBLK'
                featurePortrayal:AddInstructions(textStyle)
                featurePortrayal:AddTextInstruction(EncodeString(name, '%s'), textViewingGroup, textPriority, viewingGroup, priority)
            end
        end

        local _upstreamGetInformationText = GetInformationText
        function GetInformationText(information, contextParameters)
            local preferred = information.information
                and _inPreferredLanguage(information.information, contextParameters, function(item)
                    return item.text and item.text ~= ''
                end)
            if preferred then
                return preferred.text
            end
            return _upstreamGetInformationText(information, contextParameters)
        end
        """;

    /// <summary>
    /// Lua patch for the S-101 PC 2.1.0 <c>SpanFixed</c> and
    /// <c>SpanOpening</c> rules, which compare
    /// <c>feature.verticalClearanceFixed.verticalClearanceValue</c> (and
    /// <c>verticalClearanceClosed</c>) with <c>SafetyHeight</c> without first
    /// checking that the complex attribute is present. A span without it
    /// fails the rule ("attempt to index a nil value") and falls back to
    /// DEFAULT symbology. The FC binds these attributes <c>1..1</c>, so such a
    /// span is non-conformant, but it is the case the rule's own comment
    /// means to alert on ("If clearance is missing (nil) OR ...").
    /// <para/>
    /// The patch runs the rule on a view of the feature in which a missing
    /// clearance reads as an empty complex attribute, so the rule draws the
    /// span and raises <c>NavHazard</c>. Features that carry the attribute
    /// reach the rule unchanged, and so does every span under a catalogue
    /// whose rule doesn't index the attribute (2.0.0).
    /// </summary>
    internal const string SpanClearanceGuard = """
        local function _guardSpanRule(ruleName, clearances)
            if not pcall(require, ruleName) then
                return
            end
            local rule = _G[ruleName]
            if type(rule) ~= 'function' then
                return
            end
            _G[ruleName] = function(feature, featurePortrayal, contextParameters)
                local missing = nil
                for _, clearance in ipairs(clearances) do
                    -- '!' reads nil rather than erroring when the
                    -- catalogue doesn't bind the attribute (PortrayalAPI).
                    if feature['!' .. clearance] == nil then
                        missing = missing or {}
                        missing[clearance] = {}
                    end
                end
                if missing == nil then
                    return rule(feature, featurePortrayal, contextParameters)
                end
                local view = setmetatable(missing, { __index = feature })
                return rule(view, featurePortrayal, contextParameters)
            end
        end

        _guardSpanRule('SpanFixed', { 'verticalClearanceFixed' })
        _guardSpanRule('SpanOpening', { 'verticalClearanceClosed', 'verticalClearanceOpen' })
        """;
}

/// <summary>
/// Supplies the primary point anchor of an S-101 feature for augmented line
/// tessellation during drawing-instruction parsing (sector lights, all-around
/// lights). Wraps a <see cref="FeatureGeometryProvider{TFeature}"/> over the
/// dataset's resolved vector features.
/// </summary>
internal sealed class S101FeatureAnchorProvider : IFeatureAnchorProvider
{
    private readonly IFeatureGeometryProvider _geometryProvider;

    public S101FeatureAnchorProvider(S101Dataset dataset)
    {
        _geometryProvider = new FeatureGeometryProvider<Feature>(new S101VectorSource(dataset).GetFeatures());
    }

    public GeoPosition? GetAnchor(string featureRef)
    {
        var geom = _geometryProvider.GetGeometry(featureRef);
        if (geom is null || geom.Coordinates.Count == 0)
            return null;
        return geom.Coordinates[0];
    }
}

/// <summary>
/// Resolves the curves S-101 portrayal rules name with <c>SpatialReference</c>
/// (spatial ids <c>RCNM:RCID</c>) from the dataset's curve records, so edge
/// lines such as the safety contour follow just those edges. A curve the
/// referencing feature masks is left out (S-100 Part 9a §9a-11.2.1; S-101 PS
/// §4.8.3).
/// </summary>
internal sealed class S101SpatialReferenceResolver(S101Dataset dataset) : ISpatialReferenceResolver
{
    // The masks of each feature that has any, by record id; built on first use.
    // Null when no feature of the cell masks a curve.
    private readonly Lazy<Dictionary<uint, S101CurveMasks>?> _masks = new(
        () => MasksByFeature(dataset.Document),
        LazyThreadSafetyMode.ExecutionAndPublication);

    public IReadOnlyList<IReadOnlyList<GeoPosition>> ResolveCurve(string featureReference, string spatialId)
    {
        if (!S101VectorSource.TryParseCurveId(spatialId, out var rcnm, out var rcid))
            return [];

        if (S101VectorSource.ResolveSpatialCurve(dataset.Document, spatialId) is not { } curve)
            return [];

        if (_masks.Value is { } byFeature
            && TryParseFeatureId(featureReference, out var featureId)
            && byFeature.TryGetValue(featureId, out var masks))
        {
            var runs = new S101StrokeRuns(dataset.Document, masks, curve);
            runs.Add(rcnm, rcid, orientation: 1);
            if (!runs.Invalid)
                return runs.Runs;
        }

        return [curve];
    }

    private static Dictionary<uint, S101CurveMasks>? MasksByFeature(S101Document document)
    {
        Dictionary<uint, S101CurveMasks>? byFeature = null;
        foreach (var feature in document.Features)
        {
            if (feature.Masks.Count == 0)
                continue;
            var masks = S101CurveMasks.For(feature);
            if (!masks.IsEmpty)
                (byFeature ??= [])[feature.RecordId] = masks;
        }
        return byFeature;
    }

    // Drawing instructions name features by record id ("12"); a Lua number
    // ("12.0") is accepted too.
    private static bool TryParseFeatureId(string featureReference, out uint featureId)
    {
        if (uint.TryParse(featureReference, NumberStyles.None, CultureInfo.InvariantCulture, out featureId))
            return true;
        if (double.TryParse(featureReference, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number >= 0 && number <= uint.MaxValue && number == Math.Floor(number))
        {
            featureId = (uint)number;
            return true;
        }
        return false;
    }
}

/// <summary>
/// Post-parse transform that merges adjacent SAFCON (safety contour) labels
/// per S-101 portrayal conventions. Wraps <see cref="S101SafconLabelMerger"/>.
/// </summary>
internal sealed class S101SafconTransform : IDrawingInstructionTransform
{
    public IReadOnlyList<DrawingInstruction> Transform(IReadOnlyList<DrawingInstruction> instructions)
        => S101SafconLabelMerger.Merge(instructions);
}
