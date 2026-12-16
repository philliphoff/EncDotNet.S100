namespace EncDotNet.S100.Pipelines.Vector.Lua;

/// <summary>
/// The Lua side of the Part 13 host functions that this host implements in
/// Lua over a C# function (S-100 Part 13 §13-8.2; Part 9a §9a-14.2). They run
/// after <c>main.lua</c> loads, for every Lua portrayal catalogue.
/// </summary>
/// <remarks>
/// They are part of the host, not workarounds: <c>HostGetSpatial</c> and
/// <c>HostFeatureGetSpatialAssociations</c> must return framework objects,
/// which only the Lua side can build, and <c>HostSpatialRelate</c> must raise
/// a Lua error for a relation the host can't evaluate.
/// </remarks>
public static class PortrayalLuaShims
{
    /// <summary>
    /// The standard scripts in the order they run:
    /// <see cref="SpatialAssociationShim"/>, <see cref="HostGetSpatialShim"/>,
    /// <see cref="HostSpatialRelateShim"/> and <see cref="ContainsGuard"/>.
    /// </summary>
    public static IReadOnlyList<string> Standard { get; } =
    [
        SpatialAssociationShim,
        HostGetSpatialShim,
        HostSpatialRelateShim,
        ContainsGuard,
    ];

    /// <summary>
    /// Wraps <c>HostFeatureGetSpatialAssociations</c> so the raw host data (a
    /// list of <c>{SpatialID, SpatialType, Orientation}</c>) becomes
    /// <c>SpatialAssociation</c> objects, built with the framework's
    /// <c>CreateSpatialAssociation</c> (S-100 Part 13 §13-8.2.1; Part 9a
    /// <c>PortrayalAPI.lua</c>).
    /// </summary>
    public const string SpatialAssociationShim = """
        local _rawHostGetSpatial = HostFeatureGetSpatialAssociations
        HostFeatureGetSpatialAssociations = function(featureID)
            local raw = _rawHostGetSpatial(featureID)
            if raw == nil then return nil end
            local result = {}
            for i, sa in ipairs(raw) do
                result[i] = CreateSpatialAssociation(sa.SpatialType, sa.SpatialID, sa.Orientation)
            end
            if #result == 0 then return nil end
            result.Type = 'array:SpatialAssociation'
            return result
        end
        """;

    /// <summary>
    /// Implements <c>HostGetSpatial</c> (S-100 Part 13 §13-8.2.1) over the C#
    /// <c>HostGetSpatialData</c>, building the spatial objects with the
    /// framework's <c>CreatePoint</c>, <c>CreateMultiPoint</c>,
    /// <c>CreateCurve</c>, <c>CreateCompositeCurve</c> and
    /// <c>CreateSurface</c>.
    /// </summary>
    public const string HostGetSpatialShim = """
        local _rawHostGetSpatialData = HostGetSpatialData
        function HostGetSpatial(spatialID)
            local data = _rawHostGetSpatialData(spatialID)
            if data == nil then return nil end

            if data.RecordType == 'Point' then
                return CreatePoint(data.X, data.Y)
            elseif data.RecordType == 'MultiPoint' then
                local points = {}
                for _, pt in ipairs(data.Points) do
                    points[#points + 1] = CreatePoint(pt.X, pt.Y, pt.Z)
                end
                points.Type = 'array:Spatial'
                return CreateMultiPoint(points)
            elseif data.RecordType == 'Curve' then
                local startSA = CreateSpatialAssociation('Point', data.StartPointID, 'Forward')
                local endSA = CreateSpatialAssociation('Point', data.EndPointID, 'Forward')
                local controlPoints = {}
                if data.ControlPoints then
                    for _, cp in ipairs(data.ControlPoints) do
                        controlPoints[#controlPoints + 1] = CreatePoint(cp.X, cp.Y)
                    end
                end
                local segment = CreateCurveSegment(controlPoints)
                return CreateCurve(startSA, endSA, { segment })
            elseif data.RecordType == 'CompositeCurve' then
                local curveAssocs = {}
                for _, ca in ipairs(data.CurveAssociations) do
                    curveAssocs[#curveAssocs + 1] = CreateSpatialAssociation(ca.SpatialType, ca.SpatialID, ca.Orientation)
                end
                curveAssocs.Type = 'array:SpatialAssociation'
                return CreateCompositeCurve(curveAssocs)
            elseif data.RecordType == 'Surface' then
                local exteriorRing = nil
                if data.ExteriorRing then
                    exteriorRing = CreateSpatialAssociation(data.ExteriorRing.SpatialType, data.ExteriorRing.SpatialID, data.ExteriorRing.Orientation)
                end
                local interiorRings = {}
                if data.InteriorRings then
                    for _, ir in ipairs(data.InteriorRings) do
                        interiorRings[#interiorRings + 1] = CreateSpatialAssociation(ir.SpatialType, ir.SpatialID, ir.Orientation)
                    end
                end
                interiorRings.Type = 'array:SpatialAssociation'
                return CreateSurface(exteriorRing, interiorRings)
            end
            return nil
        end
        """;

    /// <summary>
    /// Implements <c>HostSpatialRelate</c> (S-100 Part 13 §13-8.2.3.1) over the
    /// C# <c>HostSpatialRelateCore</c>, which returns either the relation or an
    /// error message. The message is raised as a Lua error, so an unsupported
    /// relation fails the calling rule (Default symbology plus a trace naming
    /// the feature) instead of reading as <c>false</c>.
    /// </summary>
    public const string HostSpatialRelateShim = """
        local _rawHostSpatialRelate = HostSpatialRelateCore
        function HostSpatialRelate(spatialID1, spatialID2, intersectionPatternMatrix)
            local result = _rawHostSpatialRelate(spatialID1, spatialID2, intersectionPatternMatrix)
            if type(result) == 'string' then
                error(result, 2)
            end
            return result
        end
        """;

    /// <summary>
    /// Makes the framework's <c>contains</c> tolerate a missing value and a
    /// single value where a rule expects an array.
    /// </summary>
    /// <remarks>
    /// MoonSharp can return <c>DynValue.Void</c> rather than <c>nil</c> from
    /// <c>__index</c> for a missing attribute, which makes <c>type()</c> fail.
    /// And the scripting framework delivers a single-valued attribute as a
    /// scalar, so a rule written for a <c>0..*</c> attribute fails at
    /// <c>#array</c> on a catalogue that binds it <c>1..1</c>; the S-401
    /// <c>Dolphin</c> rule does this with <c>contains(2, categoryOfDolphin)</c>.
    /// </remarks>
    public const string ContainsGuard = """
        local _orig_contains = contains
        function contains(value, array)
            if value == nil then return false end
            if array ~= nil and type(array) ~= 'table' then
                if type(value) == 'table' then
                    for i = 1, #value do
                        if value[i] == array then return true end
                    end
                    return false
                end
                return value == array
            end
            return _orig_contains(value, array)
        end
        """;
}
