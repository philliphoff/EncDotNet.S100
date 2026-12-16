using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;

namespace EncDotNet.S100.PerfRunner.Scenarios;

/// <summary>
/// S-131 portrayal: the Lua rules over every S-131 fixture, through the real
/// processor and without rendering.
/// </summary>
internal sealed class S131PortrayWarmScenario : IPerfScenario
{
    private readonly GmlLuaPortrayWorkload _workload = new("S131");

    public string Name => "s131-portray-warm";
    public string Description => "S-131 Lua portrayal (no render) over every fixture, iterated after warmup.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct) => _workload.RunAsync(ctx, ct);
}

/// <summary>
/// S-125 portrayal: the status XSLT and the S-101 AtoN Lua rules over every
/// S-125 fixture, through the real processor and without rendering.
/// </summary>
internal sealed class S125PortrayWarmScenario : IPerfScenario
{
    private readonly GmlLuaPortrayWorkload _workload = new("S125");

    public string Name => "s125-portray-warm";
    public string Description => "S-125 XSLT and S-101 AtoN Lua portrayal (no render) over every fixture, iterated after warmup.";

    public Task RunAsync(PerfContext ctx, CancellationToken ct) => _workload.RunAsync(ctx, ct);
}

/// <summary>
/// Opens every <c>.gml</c> fixture of a product once, then builds each one's
/// vector portrayal per iteration.
/// </summary>
internal sealed class GmlLuaPortrayWorkload(string product)
{
    private IReadOnlyList<IVectorPortrayalSource>? _sources;

    public async Task RunAsync(PerfContext ctx, CancellationToken ct)
    {
        _sources ??= Open(ctx);
        long instructions = 0;
        foreach (var source in _sources)
        {
            var result = await source.BuildVectorPortrayalAsync(new RenderContext(), ct);
            instructions += result.SubLayers.Sum(l => l.Instructions.Count);
        }

        if (instructions == 0)
            throw new InvalidOperationException($"Expected {product} drawing instructions.");
    }

    private IReadOnlyList<IVectorPortrayalSource> Open(PerfContext ctx)
    {
        var dir = Path.Combine(ctx.CorpusPath, product);
        var files = Directory.GetFiles(dir, "*.gml").Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
            throw new InvalidOperationException($"No .gml files found in {dir}");

        var factory = SharedInfrastructure.CreatePipelineFactory();
        return [.. files.Select(f => (IVectorPortrayalSource)factory.CreateProcessor(f))];
    }
}
