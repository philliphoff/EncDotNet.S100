using EncDotNet.S100.Datasets.S101;

namespace EncDotNet.S100.PerfRunner.Scenarios;

/// <summary>
/// S-101 attribute reads through the Lua data provider's Part 13 host
/// functions (<c>HostFeatureGetSimpleAttribute</c>,
/// <c>HostFeatureGetComplexAttributeCount</c>), without a Lua engine.
/// </summary>
internal sealed class S101HostAttributeScenario : IPerfScenario
{
    public string Name => "s101-host-attribute";
    public string Description => "S-101 Lua provider attribute host calls over every feature of the largest synthetic cell.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S101(ctx);
        var host = PortrayalDataAccessWorkload.CaptureHostFunctions(new S101LuaDataProvider(workload.Dataset, workload.FeatureCatalogue));
        var getSimple = (Func<double, string, string, List<object>>)host["HostFeatureGetSimpleAttribute"]!;
        var getCount = (Func<double, string, string, double>)host["HostFeatureGetComplexAttributeCount"]!;

        long values = 0;
        for (var repeat = 0; repeat < PortrayalDataAccessWorkload.AttributeRepeats; repeat++)
        {
            foreach (var feature in workload.Dataset.Document.Features)
            {
                double id = feature.RecordId;
                foreach (var (path, code, count) in workload.Queries)
                    values += count ? (long)getCount(id, path, code) : getSimple(id, path, code).Count;
            }
        }

        if (values == 0)
            throw new InvalidOperationException("Expected attribute values.");
        return Task.CompletedTask;
    }
}

/// <summary>
/// S-101 spatial reads through the Lua data provider's Part 13 host functions
/// (<c>HostFeatureGetSpatialAssociations</c>, <c>HostGetSpatialData</c>,
/// <c>HostSpatialGetAssociatedFeatureIDs</c>), without a Lua engine.
/// </summary>
internal sealed class S101HostSpatialScenario : IPerfScenario
{
    public string Name => "s101-host-spatial";
    public string Description => "S-101 Lua provider spatial host calls: every feature's geometry, rings and edge users.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S101(ctx);
        var host = PortrayalDataAccessWorkload.CaptureHostFunctions(new S101LuaDataProvider(workload.Dataset, workload.FeatureCatalogue));
        var walker = new HostSpatialWalker(host);

        for (var repeat = 0; repeat < PortrayalDataAccessWorkload.SpatialRepeats; repeat++)
        {
            foreach (var feature in workload.Dataset.Document.Features)
                walker.WalkFeature(feature.RecordId);
        }

        if (walker.Records == 0)
            throw new InvalidOperationException("Expected spatial records.");
        return Task.CompletedTask;
    }
}

/// <summary>
/// S-131 attribute and spatial reads through the Lua data provider's Part 13
/// host functions, without a Lua engine: the generic
/// <c>PortrayalLuaDataProvider</c> over a <c>GmlPortrayalDataView</c> where the
/// library has it (#2081), otherwise the former <c>S131LuaDataProvider</c>.
/// </summary>
internal sealed class S131HostDataScenario : IPerfScenario
{
    public string Name => "s131-host-data";
    public string Description => "S-131 Lua provider attribute and spatial host calls over every fixture.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S131(ctx);
        long values = 0, records = 0;
        foreach (var dataset in workload.Datasets)
        {
#if HAS_PORTRAYAL_LUA_DATA_PROVIDER
            var view = new Pipelines.Vector.Portrayal.GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, workload.FeatureCatalogue);
            var host = PortrayalDataAccessWorkload.CaptureHostFunctions(new Pipelines.Vector.Lua.PortrayalLuaDataProvider(view, workload.FeatureCatalogue));
#else
            var host = PortrayalDataAccessWorkload.CaptureHostFunctions(new global::EncDotNet.S100.Datasets.S131.S131LuaDataProvider(dataset, workload.FeatureCatalogue));
#endif
            var ids = ((Func<List<object>>)host["HostGetFeatureIDs"]!)();
            var getSimple = (Func<double, string, string, List<object>>)host["HostFeatureGetSimpleAttribute"]!;
            var getCount = (Func<double, string, string, double>)host["HostFeatureGetComplexAttributeCount"]!;
            var walker = new HostSpatialWalker(host);
            for (var repeat = 0; repeat < PortrayalDataAccessWorkload.S131Repeats; repeat++)
            {
                foreach (double id in ids)
                {
                    foreach (var (path, code, count) in workload.Queries)
                        values += count ? (long)getCount(id, path, code) : getSimple(id, path, code).Count;
                    walker.WalkFeature(id);
                }
            }

            records += walker.Records;
        }

        if (values + records == 0)
            throw new InvalidOperationException("Expected attribute values or spatial records.");
        return Task.CompletedTask;
    }
}

/// <summary>Walks a feature's geometry through the raw spatial host functions.</summary>
internal sealed class HostSpatialWalker(IReadOnlyDictionary<string, object?> host)
{
    private readonly Func<double, object?> _associations = (Func<double, object?>)host["HostFeatureGetSpatialAssociations"]!;
    private readonly Func<string, object?> _data = (Func<string, object?>)host["HostGetSpatialData"]!;
    private readonly Func<string, List<object>> _users = (Func<string, List<object>>)host["HostSpatialGetAssociatedFeatureIDs"]!;

    public long Records { get; private set; }

    public void WalkFeature(double id)
    {
        if (_associations(id) is not List<object> associations)
            return;
        foreach (Dictionary<string, object?> association in associations)
            Walk((string)association["SpatialID"]!);
    }

    private void Walk(string spatialId)
    {
        if (_data(spatialId) is not Dictionary<string, object?> data)
            return;
        Records++;
        switch (data["RecordType"])
        {
            case "Surface":
                if (data.GetValueOrDefault("ExteriorRing") is Dictionary<string, object?> exterior)
                    WalkRing((string)exterior["SpatialID"]!);
                if (data.GetValueOrDefault("InteriorRings") is List<object> interior)
                {
                    foreach (Dictionary<string, object?> ring in interior)
                        WalkRing((string)ring["SpatialID"]!);
                }

                break;
            case "CompositeCurve":
                if (data.GetValueOrDefault("CurveAssociations") is List<object> components)
                {
                    foreach (Dictionary<string, object?> component in components)
                        Walk((string)component["SpatialID"]!);
                }

                break;
            case "Curve":
                if (data.GetValueOrDefault("StartPointID") is string start)
                    Walk(start);
                if (data.GetValueOrDefault("EndPointID") is string end)
                    Walk(end);
                break;
        }
    }

    private void WalkRing(string spatialId)
    {
        Records += _users(spatialId).Count;
        Walk(spatialId);
    }
}
