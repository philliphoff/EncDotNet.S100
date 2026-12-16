using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Pipelines.Vector.Lua;

/// <summary>
/// The Part 13 host functions over an <see cref="IPortrayalDataView"/> and a
/// Feature Catalogue (<see cref="ITypeInformationResolver"/>): data access,
/// type information, spatial access and <c>HostPortrayalEmit</c>
/// (S-100 Part 13 §13-8.2.1 to §13-8.2.3; Part 9a §9a-14.2). One provider
/// serves every Lua portrayal catalogue, whatever the dataset's encoding.
/// </summary>
/// <remarks>
/// <para>
/// <b>Identifiers.</b> Lua sees a feature or information type as the number
/// <c>handle + 1</c>, so the features of a dataset are <c>1</c> to <c>N</c> in
/// dataset order and the information types follow them. The framework's
/// <c>FeaturePortrayalItems</c> array is then indexed by the same numbers as
/// its features (Part 9a <c>PortrayalModel.lua</c>). <c>HostPortrayalEmit</c>
/// replaces the number with the view's external identifier
/// (<see cref="IPortrayalDataView.GetExternalId"/>), which is how the rest of
/// the pipeline finds the feature's geometry. Spatial objects are named by
/// <see cref="SpatialId"/> strings (<c>"RCNM:RCID"</c>).
/// </para>
/// <para>
/// <b>Associations.</b> A Part 13 call names an association and optionally a
/// role. An association of the view matches when its role is that role (if
/// one is named) and either its association code is the one asked for, or its
/// role element is named after that association (as earlier producers write
/// it), or the catalogue binds no association to the role and the rule named
/// the role.
/// </para>
/// <para>
/// <b>Lua shims.</b> <see cref="PostLoadScripts"/> is
/// <see cref="PortrayalLuaShims.Standard"/> followed by the scripts given to
/// the constructor.
/// </para>
/// <para>
/// A provider is render-scoped: it collects what the rules emit. The view and
/// the catalogue are shared and read-only, so build them once per dataset.
/// </para>
/// <para>
/// The data and spatial host functions are compiled optimized at once rather
/// than tiering up from tier 0: they are hot during a dataset's first (cold)
/// portrayal, which for S-101 is most of the time a cell takes to load.
/// </para>
/// </remarks>
public sealed class PortrayalLuaDataProvider : ILuaDataProvider
{
    private readonly IPortrayalDataView _view;
    private readonly ITypeInformationResolver _types;
    private readonly Action<string> _trace;
    private readonly IReadOnlyList<string> _postLoadScripts;
    private readonly int _featureCount;
    private readonly int _handleCount;
    private readonly List<EmittedInstruction> _emitted = [];
    private PortrayalSpatialRelate? _spatialRelate;

    /// <summary>Creates a provider for one render.</summary>
    /// <param name="view">The dataset's portrayal data view.</param>
    /// <param name="types">The Feature Catalogue the rules are written against.</param>
    /// <param name="trace">
    /// Receives the rules' <c>Debug.Trace</c> and <c>HostDebuggerEntry</c>
    /// trace output and host diagnostics; <c>null</c> writes them to
    /// <see cref="System.Diagnostics.Trace"/>.
    /// </param>
    /// <param name="postLoadScripts">
    /// Product scripts to run after the standard shims, in order, such as
    /// patches to upstream rules; <c>null</c> for none.
    /// </param>
    public PortrayalLuaDataProvider(
        IPortrayalDataView view,
        ITypeInformationResolver types,
        Action<string>? trace = null,
        IReadOnlyList<string>? postLoadScripts = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(types);

        _view = view;
        _types = types;
        _trace = trace ?? (message => System.Diagnostics.Trace.WriteLine(message));
        _postLoadScripts = postLoadScripts is { Count: > 0 }
            ? [.. PortrayalLuaShims.Standard, .. postLoadScripts]
            : PortrayalLuaShims.Standard;
        _featureCount = view.FeatureHandles.Length;
        _handleCount = _featureCount + view.InformationHandles.Length;
    }

    /// <inheritdoc/>
    public IReadOnlyList<EmittedInstruction> EmittedInstructions => _emitted;

    /// <inheritdoc/>
    public IReadOnlyList<string> PostLoadScripts => _postLoadScripts;

    /// <inheritdoc/>
    /// <remarks>
    /// Accepts the external identifier that emitted instructions carry, or the
    /// number Lua uses (also written as a decimal, such as <c>"1.0"</c>).
    /// </remarks>
    public string? GetFeatureTypeCode(string featureRef)
    {
        if (string.IsNullOrEmpty(featureRef))
            return null;
        if (_view.TryGetHandle(featureRef, out var handle) && _view.IsFeature(handle))
            return _view.GetCode(handle);
        return double.TryParse(featureRef, NumberStyles.Float, CultureInfo.InvariantCulture, out var id)
            && TryGetHandle(id, feature: true, out handle)
            ? _view.GetCode(handle)
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>Looks <paramref name="featureRef"/> up as the view's external identifier.</remarks>
    public bool TryGetLuaFeatureId(string featureRef, out double luaId)
    {
        ArgumentNullException.ThrowIfNull(featureRef);
        if (_view.TryGetHandle(featureRef, out var handle) && _view.IsFeature(handle))
        {
            luaId = LuaId(handle);
            return true;
        }

        luaId = 0;
        return false;
    }

    /// <inheritdoc/>
    public void RegisterHostFunctions(ILuaContext lua)
    {
        ArgumentNullException.ThrowIfNull(lua);

        lua.SetGlobal("HostDebugTrace", (Action<string>)(message => _trace($"[Lua] {message}")));
        lua.Execute("""
            Debug = {
                Trace = function(msg) if msg then HostDebugTrace(tostring(msg)) end end,
                Break = function() end,
                StartPerformance = function(...) end,
                StopPerformance = function(...) end,
                ResetPerformance = function(...) end,
                FirstChanceError = function(...) end,
            }
            """);

        // Data access (S-100 Part 13 §13-8.2.1).
        lua.SetGlobal("HostGetFeatureIDs", (Func<List<object>>)HostGetFeatureIDs);
        lua.SetGlobal("HostFeatureGetCode", (Func<double, string>)HostFeatureGetCode);
        lua.SetGlobal("HostFeatureGetSimpleAttribute", (Func<double, string, string, List<object>>)HostFeatureGetSimpleAttribute);
        lua.SetGlobal("HostFeatureGetComplexAttributeCount", (Func<double, string, string, double>)HostFeatureGetComplexAttributeCount);
        lua.SetGlobal("HostFeatureGetSpatialAssociations", (Func<double, object?>)HostFeatureGetSpatialAssociations);
        lua.SetGlobal("HostFeatureGetAssociatedFeatureIDs", (Func<double, string, string?, List<object>>)HostFeatureGetAssociatedFeatureIDs);
        lua.SetGlobal("HostFeatureGetAssociatedInformationIDs", (Func<double, string, string?, List<object>>)HostFeatureGetAssociatedInformationIDs);
        lua.SetGlobal("HostInformationTypeGetCode", (Func<double, string>)HostInformationTypeGetCode);
        lua.SetGlobal("HostInformationTypeGetSimpleAttribute", (Func<double, string, string, List<object>>)HostInformationTypeGetSimpleAttribute);
        lua.SetGlobal("HostInformationTypeGetComplexAttributeCount", (Func<double, string, string, double>)HostInformationTypeGetComplexAttributeCount);

        // Spatial access (§13-8.2.1, §13-8.2.3). HostGetSpatial and
        // HostSpatialRelate are Lua shims over these (PortrayalLuaShims).
        lua.SetGlobal("HostGetSpatialData", (Func<string, object?>)HostGetSpatialData);
        lua.SetGlobal("HostSpatialGetAssociatedFeatureIDs", (Func<string, List<object>>)HostSpatialGetAssociatedFeatureIDs);
        lua.SetGlobal("HostSpatialGetAssociatedInformationIDs", (Func<string, string, string?, List<object>>)HostSpatialGetAssociatedInformationIDs);
        lua.SetGlobal("HostSpatialRelateCore", (Func<string, string, string, object>)HostSpatialRelateCore);

        // Type information (§13-8.2.2).
        lua.SetGlobal("HostGetFeatureTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.FeatureType)));
        lua.SetGlobal("HostGetInformationTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.InformationType)));
        lua.SetGlobal("HostGetSimpleAttributeTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.SimpleAttribute)));
        lua.SetGlobal("HostGetComplexAttributeTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.ComplexAttribute)));
        lua.SetGlobal("HostGetRoleTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.Role)));
        lua.SetGlobal("HostGetInformationAssociationTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.InformationAssociation)));
        lua.SetGlobal("HostGetFeatureAssociationTypeCodes", (Func<List<object>>)(() => Codes(CatalogueItemKind.FeatureAssociation)));
        lua.SetGlobal("HostGetFeatureTypeInfo", (Func<string, IReadOnlyDictionary<string, object?>>)HostGetFeatureTypeInfo);
        lua.SetGlobal("HostGetInformationTypeInfo", (Func<string, IReadOnlyDictionary<string, object?>>)HostGetInformationTypeInfo);
        lua.SetGlobal("HostGetSimpleAttributeTypeInfo", (Func<string, IReadOnlyDictionary<string, object?>>)HostGetSimpleAttributeTypeInfo);
        lua.SetGlobal("HostGetComplexAttributeTypeInfo", (Func<string, IReadOnlyDictionary<string, object?>>)HostGetComplexAttributeTypeInfo);

        // Output (§13-8.2.4; Part 9a §9a-14.2).
        lua.SetGlobal("HostPortrayalEmit", (Func<string, string, string, bool>)HostPortrayalEmit);

        // Debugger: HostDebuggerEntry(action, [message, [depth]]).
        lua.SetGlobal("HostDebuggerEntry", (Action<string, string?>)((action, message) =>
        {
            if (action == "trace" && message is not null)
                _trace($"[Lua] {message}");
        }));
    }

    /// <summary>
    /// Whether an association of the view answers a Part 13 call for
    /// <paramref name="associationCode"/> and, when given,
    /// <paramref name="roleCode"/> (S-100 Part 13 §13-8.2.1). See the class
    /// remarks.
    /// </summary>
    /// <param name="association">The association of the view.</param>
    /// <param name="associationCode">The association code the rule asked for.</param>
    /// <param name="roleCode">The role code the rule asked for, or <c>null</c>.</param>
    internal static bool MatchesAssociation(PortrayalAssociation association, string associationCode, string? roleCode)
    {
        var hasRole = !string.IsNullOrEmpty(roleCode);
        if (hasRole && !string.Equals(association.RoleCode, roleCode, StringComparison.OrdinalIgnoreCase))
            return false;

        return string.Equals(association.AssociationCode, associationCode, StringComparison.OrdinalIgnoreCase)
            || string.Equals(association.RoleCode, associationCode, StringComparison.OrdinalIgnoreCase)
            || (association.AssociationCode is null && hasRole);
    }

    // ── Data access ─────────────────────────────────────────────────────

    private List<object> HostGetFeatureIDs()
    {
        var ids = new List<object>(_featureCount);
        for (var handle = 0; handle < _featureCount; handle++)
            ids.Add(LuaId(handle));
        return ids;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private string HostFeatureGetCode(double featureId) =>
        TryGetHandle(featureId, feature: true, out var handle) ? _view.GetCode(handle) : "";

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private List<object> HostFeatureGetSimpleAttribute(double featureId, string attributePath, string attributeCode) =>
        TryGetHandle(featureId, feature: true, out var handle) ? SimpleAttribute(handle, attributePath, attributeCode) : [];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private double HostFeatureGetComplexAttributeCount(double featureId, string attributePath, string attributeCode) =>
        TryGetHandle(featureId, feature: true, out var handle) ? _view.GetComplexAttributeCount(handle, attributePath, attributeCode) : 0;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private object? HostFeatureGetSpatialAssociations(double featureId)
    {
        if (!TryGetHandle(featureId, feature: true, out var handle))
            return null;

        var associations = _view.GetSpatialAssociations(handle);
        if (associations.Count == 0)
            return null;

        var result = new List<object>(associations.Count);
        for (var i = 0; i < associations.Count; i++)
            result.Add(SpatialAssociationData(associations[i]));
        return result;
    }

    private List<object> HostFeatureGetAssociatedFeatureIDs(double featureId, string associationCode, string? roleCode) =>
        TryGetHandle(featureId, feature: true, out var handle)
            ? Associated(_view.GetAssociations(handle), PortrayalAssociationKind.Feature, associationCode, roleCode)
            : [];

    private List<object> HostFeatureGetAssociatedInformationIDs(double featureId, string associationCode, string? roleCode) =>
        TryGetHandle(featureId, feature: true, out var handle)
            ? Associated(_view.GetAssociations(handle), PortrayalAssociationKind.Information, associationCode, roleCode)
            : [];

    private string HostInformationTypeGetCode(double informationId) =>
        TryGetHandle(informationId, feature: false, out var handle) ? _view.GetCode(handle) : "";

    private List<object> HostInformationTypeGetSimpleAttribute(double informationId, string attributePath, string attributeCode) =>
        TryGetHandle(informationId, feature: false, out var handle) ? SimpleAttribute(handle, attributePath, attributeCode) : [];

    private double HostInformationTypeGetComplexAttributeCount(double informationId, string attributePath, string attributeCode) =>
        TryGetHandle(informationId, feature: false, out var handle) ? _view.GetComplexAttributeCount(handle, attributePath, attributeCode) : 0;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private List<object> SimpleAttribute(int handle, string attributePath, string attributeCode)
    {
        var values = _view.GetSimpleAttribute(handle, attributePath, attributeCode);
        var result = new List<object>(values.Count);
        for (var i = 0; i < values.Count; i++)
            result.Add(values[i]);
        return result;
    }

    private static List<object> Associated(
        IReadOnlyList<PortrayalAssociation> associations, PortrayalAssociationKind kind, string associationCode, string? roleCode)
    {
        var result = new List<object>();
        for (var i = 0; i < associations.Count; i++)
        {
            var association = associations[i];
            if (association.Kind == kind && MatchesAssociation(association, associationCode, roleCode))
                result.Add(LuaId(association.Target));
        }

        return result;
    }

    // ── Spatial access ──────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private object? HostGetSpatialData(string spatialId)
    {
        if (!SpatialId.TryParse(spatialId, out var id))
            return null;

        switch (_view.GetSpatial(id))
        {
            case SpatialPoint point:
                return new Dictionary<string, object?>
                {
                    ["RecordType"] = "Point",
                    ["X"] = Format(point.Position.Longitude),
                    ["Y"] = Format(point.Position.Latitude),
                };

            case SpatialMultiPoint multiPoint:
                var points = new List<object>(multiPoint.Positions.Count);
                for (var i = 0; i < multiPoint.Positions.Count; i++)
                {
                    var position = multiPoint.Positions[i];
                    var data = new Dictionary<string, object?>
                    {
                        ["X"] = Format(position.Longitude),
                        ["Y"] = Format(position.Latitude),
                    };
                    if (i < multiPoint.Z.Count)
                        data["Z"] = Format(multiPoint.Z[i]);
                    points.Add(data);
                }

                return new Dictionary<string, object?>
                {
                    ["RecordType"] = "MultiPoint",
                    ["Points"] = points,
                };

            case SpatialCurve curve:
                var controlPoints = new List<object>(curve.ControlPoints.Count);
                for (var i = 0; i < curve.ControlPoints.Count; i++)
                {
                    var position = curve.ControlPoints[i];
                    controlPoints.Add(new Dictionary<string, object?>
                    {
                        ["X"] = Format(position.Longitude),
                        ["Y"] = Format(position.Latitude),
                    });
                }

                return new Dictionary<string, object?>
                {
                    ["RecordType"] = "Curve",
                    ["StartPointID"] = curve.StartPoint?.ToString(),
                    ["EndPointID"] = curve.EndPoint?.ToString(),
                    ["ControlPoints"] = controlPoints,
                };

            case SpatialCompositeCurve composite:
                var components = new List<object>(composite.Components.Count);
                for (var i = 0; i < composite.Components.Count; i++)
                    components.Add(SpatialAssociationData(composite.Components[i]));

                return new Dictionary<string, object?>
                {
                    ["RecordType"] = "CompositeCurve",
                    ["CurveAssociations"] = components,
                };

            case SpatialSurface surface:
                var interiorRings = new List<object>(surface.InteriorRings.Count);
                for (var i = 0; i < surface.InteriorRings.Count; i++)
                    interiorRings.Add(SpatialAssociationData(surface.InteriorRings[i]));

                return new Dictionary<string, object?>
                {
                    ["RecordType"] = "Surface",
                    ["ExteriorRing"] = surface.ExteriorRing is { } exterior ? SpatialAssociationData(exterior) : null,
                    ["InteriorRings"] = interiorRings,
                };

            default:
                return null;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private List<object> HostSpatialGetAssociatedFeatureIDs(string spatialId)
    {
        if (!SpatialId.TryParse(spatialId, out var id))
            return [];

        var handles = _view.GetFeaturesUsingSpatial(id);
        var ids = new List<object>(handles.Length);
        foreach (var handle in handles)
            ids.Add(LuaId(handle));
        return ids;
    }

    private List<object> HostSpatialGetAssociatedInformationIDs(string spatialId, string associationCode, string? roleCode) =>
        SpatialId.TryParse(spatialId, out var id) && _view.GetSpatial(id) is { } record
            ? Associated(record.InformationAssociations, PortrayalAssociationKind.Information, associationCode, roleCode)
            : [];

    private object HostSpatialRelateCore(string spatialId1, string spatialId2, string intersectionPatternMatrix)
    {
        _spatialRelate ??= new PortrayalSpatialRelate(_view);
        var result = _spatialRelate.Relate(spatialId1, spatialId2, intersectionPatternMatrix);
        if (result is string error)
            _trace(error);
        return result;
    }

    private static Dictionary<string, object?> SpatialAssociationData(SpatialAssociation association) => new()
    {
        ["SpatialID"] = association.Spatial.ToString(),
        ["SpatialType"] = SpatialTypeName(association.Spatial.Type),
        ["Orientation"] = association.Orientation == SpatialOrientation.Reverse ? "Reverse" : "Forward",
    };

    // The names of the framework's SpatialType table (Part 9a PortrayalAPI.lua).
    private static string SpatialTypeName(SpatialType type) => type switch
    {
        SpatialType.Point => "Point",
        SpatialType.MultiPoint => "MultiPoint",
        SpatialType.Curve => "Curve",
        SpatialType.CompositeCurve => "CompositeCurve",
        SpatialType.Surface => "Surface",
        _ => "None",
    };

    // ── Type information ────────────────────────────────────────────────

    private List<object> Codes(CatalogueItemKind kind)
    {
        var codes = _types.GetCodes(kind);
        var result = new List<object>(codes.Count);
        for (var i = 0; i < codes.Count; i++)
            result.Add(codes[i]);
        return result;
    }

    private IReadOnlyDictionary<string, object?> HostGetFeatureTypeInfo(string code)
    {
        if (_types.GetFeatureType(code) is { } type)
            return ObjectTypeInfo("FeatureType", type);

        _trace($"[Host] FeatureTypeInfo not found: {code}");
        return new Dictionary<string, object?>();
    }

    private IReadOnlyDictionary<string, object?> HostGetInformationTypeInfo(string code) =>
        _types.GetInformationType(code) is { } type
            ? ObjectTypeInfo("InformationType", type)
            : new Dictionary<string, object?>();

    private IReadOnlyDictionary<string, object?> HostGetSimpleAttributeTypeInfo(string code)
    {
        if (_types.GetSimpleAttribute(code) is not { } attribute)
            return new Dictionary<string, object?>();

        var listed = new Dictionary<string, object?> { ["Type"] = "array:ListedValue" };
        for (var i = 0; i < attribute.ListedValues.Count; i++)
        {
            var value = attribute.ListedValues[i];
            listed[(i + 1).ToString(CultureInfo.InvariantCulture)] = new Dictionary<string, object?>
            {
                ["Type"] = "ListedValue",
                ["Label"] = value.Label,
                ["Code"] = double.TryParse(value.Code, CultureInfo.InvariantCulture, out var number) ? number : 0.0,
            };
        }

        return new Dictionary<string, object?>
        {
            ["Type"] = "SimpleAttribute",
            ["Code"] = attribute.Code,
            ["Name"] = attribute.Name,
            ["ValueType"] = attribute.ValueType,
            ["ListedValues"] = listed,
        };
    }

    private IReadOnlyDictionary<string, object?> HostGetComplexAttributeTypeInfo(string code)
    {
        if (_types.GetComplexAttribute(code) is not { } attribute)
            return new Dictionary<string, object?>();

        var bindings = new Dictionary<string, object?> { ["Type"] = "array:AttributeBinding" };
        foreach (var binding in attribute.SubAttributeBindings)
            bindings[binding.AttributeCode] = BindingInfo(binding, sequential: false);

        return new Dictionary<string, object?>
        {
            ["Type"] = "ComplexAttribute",
            ["Code"] = attribute.Code,
            ["Name"] = attribute.Name,
            ["AttributeBindings"] = bindings,
        };
    }

    private static Dictionary<string, object?> ObjectTypeInfo(string kind, ObjectTypeInformation type)
    {
        var bindings = new Dictionary<string, object?> { ["Type"] = "array:AttributeBinding" };
        foreach (var binding in type.AttributeBindings)
            bindings[binding.AttributeCode] = BindingInfo(binding, sequential: true);

        return new Dictionary<string, object?>
        {
            ["Type"] = kind,
            ["Code"] = type.Code,
            ["Name"] = type.Name,
            ["Abstract"] = type.IsAbstract,
            ["AttributeBindings"] = bindings,
        };
    }

    private static Dictionary<string, object?> BindingInfo(AttributeBindingInformation binding, bool sequential)
    {
        var info = new Dictionary<string, object?>
        {
            ["Type"] = "AttributeBinding",
            ["AttributeCode"] = binding.AttributeCode,
            ["LowerMultiplicity"] = (double)binding.LowerMultiplicity,
            ["UpperMultiplicity"] = binding.UpperMultiplicity is int upper ? (double)upper : null,
        };
        if (sequential)
            info["Sequential"] = binding.Sequential;
        return info;
    }

    // ── Output ──────────────────────────────────────────────────────────

    private bool HostPortrayalEmit(string featureRef, string drawingInstructions, string observedParams)
    {
        if (double.TryParse(featureRef, NumberStyles.Float, CultureInfo.InvariantCulture, out var id)
            && TryGetHandle(id, feature: true, out var handle))
        {
            featureRef = _view.GetExternalId(handle);
        }

        _emitted.Add(new EmittedInstruction
        {
            FeatureRef = featureRef,
            InstructionString = drawingInstructions,
            ObservedParameters = observedParams,
        });
        return true;
    }

    // ── Identifiers ─────────────────────────────────────────────────────

    private static double LuaId(int handle) => handle + 1;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool TryGetHandle(double luaId, bool feature, out int handle)
    {
        handle = -1;
        if (!(luaId >= 1 && luaId <= _handleCount))
            return false;

        var candidate = (int)luaId - 1;
        if (candidate + 1 != luaId || (candidate < _featureCount) != feature)
            return false;

        handle = candidate;
        return true;
    }

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);
}
