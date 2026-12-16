#if HAS_PORTRAYAL_DATA_VIEW
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.PerfRunner.Scenarios;

/// <summary>
/// The <see cref="S101HostAttributeScenario"/> queries against
/// <see cref="S101PortrayalDataView"/>.
/// </summary>
internal sealed class S101ViewAttributeScenario : IPerfScenario
{
    public string Name => "s101-view-attribute";
    public string Description => "S-101 portrayal data view attribute reads over every feature of the largest synthetic cell.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S101(ctx);
        var view = new S101PortrayalDataView(workload.Dataset, workload.FeatureCatalogue);

        long values = 0;
        for (var repeat = 0; repeat < PortrayalDataAccessWorkload.AttributeRepeats; repeat++)
        {
            foreach (var handle in view.FeatureHandles)
            {
                foreach (var (path, code, count) in workload.Queries)
                    values += count ? view.GetComplexAttributeCount(handle, path, code) : view.GetSimpleAttribute(handle, path, code).Count;
            }
        }

        if (values == 0)
            throw new InvalidOperationException("Expected attribute values.");
        return Task.CompletedTask;
    }
}

/// <summary>
/// The <see cref="S101HostSpatialScenario"/> walk against
/// <see cref="S101PortrayalDataView"/>, reading every coordinate.
/// </summary>
internal sealed class S101ViewSpatialScenario : IPerfScenario
{
    public string Name => "s101-view-spatial";
    public string Description => "S-101 portrayal data view spatial reads: every feature's geometry, rings and edge users.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S101(ctx);
        var view = new S101PortrayalDataView(workload.Dataset, workload.FeatureCatalogue);
        var walker = new ViewSpatialWalker(view);

        for (var repeat = 0; repeat < PortrayalDataAccessWorkload.SpatialRepeats; repeat++)
        {
            foreach (var handle in view.FeatureHandles)
                walker.WalkFeature(handle);
        }

        if (walker.Records == 0)
            throw new InvalidOperationException("Expected spatial records.");
        return Task.CompletedTask;
    }
}

/// <summary>
/// The <see cref="S131HostDataScenario"/> queries against
/// <see cref="GmlPortrayalDataView"/>.
/// </summary>
internal sealed class S131ViewDataScenario : IPerfScenario
{
    public string Name => "s131-view-data";
    public string Description => "S-131 GML portrayal data view attribute and spatial reads over every fixture.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        var workload = PortrayalDataAccessWorkload.S131(ctx);
        long values = 0, records = 0;
        foreach (var dataset in workload.Datasets)
        {
            var view = new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, workload.FeatureCatalogue);
            var walker = new ViewSpatialWalker(view);
            for (var repeat = 0; repeat < PortrayalDataAccessWorkload.S131Repeats; repeat++)
            {
                foreach (var handle in view.FeatureHandles)
                {
                    foreach (var (path, code, count) in workload.Queries)
                        values += count ? view.GetComplexAttributeCount(handle, path, code) : view.GetSimpleAttribute(handle, path, code).Count;
                    walker.WalkFeature(handle);
                }
            }

            records += walker.Records;
        }

        if (values + records == 0)
            throw new InvalidOperationException("Expected attribute values or spatial records.");
        return Task.CompletedTask;
    }
}

/// <summary>Walks a feature's geometry through an <see cref="IPortrayalDataView"/>.</summary>
internal sealed class ViewSpatialWalker(IPortrayalDataView view)
{
    public long Records { get; private set; }

    public double Checksum { get; private set; }

    public void WalkFeature(int handle)
    {
        foreach (var association in view.GetSpatialAssociations(handle))
            Walk(association.Spatial);
    }

    private void Walk(SpatialId id)
    {
        switch (view.GetSpatial(id))
        {
            case SpatialPoint point:
                Records++;
                Checksum += point.Position.Latitude;
                break;
            case SpatialMultiPoint multiPoint:
                Records++;
                foreach (var position in multiPoint.Positions)
                    Checksum += position.Latitude;
                foreach (var z in multiPoint.Z)
                    Checksum += z;
                break;
            case SpatialCurve curve:
                Records++;
                foreach (var position in curve.ControlPoints)
                    Checksum += position.Latitude;
                if (curve.StartPoint is { } start)
                    Walk(start);
                if (curve.EndPoint is { } end)
                    Walk(end);
                break;
            case SpatialCompositeCurve composite:
                Records++;
                foreach (var component in composite.Components)
                    Walk(component.Spatial);
                break;
            case SpatialSurface surface:
                Records++;
                if (surface.ExteriorRing is { } exterior)
                    WalkRing(exterior.Spatial);
                foreach (var ring in surface.InteriorRings)
                    WalkRing(ring.Spatial);
                break;
        }
    }

    private void WalkRing(SpatialId id)
    {
        Records += view.GetFeaturesUsingSpatial(id).Length;
        Walk(id);
    }
}
#endif
