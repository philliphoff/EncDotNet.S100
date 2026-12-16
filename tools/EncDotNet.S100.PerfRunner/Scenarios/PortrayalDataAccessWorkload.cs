using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S131;
using EncDotNet.S100.Features;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.PerfRunner.Scenarios;

/// <summary>
/// The data the portrayal data-access micro-benchmarks query: the largest
/// synthetic S-101 cell and every S-131 fixture, with their feature
/// catalogues, and the attribute queries to run against each feature.
/// </summary>
/// <remarks>
/// The <c>*-host-*</c> scenarios call the Lua data providers' Part 13 host
/// functions directly, without a Lua engine, so the base and candidate of a
/// pull request compare the providers' data access. The <c>*-view-*</c>
/// scenarios run the same queries against an <c>IPortrayalDataView</c>.
/// </remarks>
internal static class PortrayalDataAccessWorkload
{
    /// <summary>How many times each attribute scenario runs its query set per iteration.</summary>
    public const int AttributeRepeats = 4;

    /// <summary>How many times each spatial scenario walks every feature's geometry per iteration.</summary>
    public const int SpatialRepeats = 8;

    /// <summary>How many times the S-131 scenarios run their queries per iteration.</summary>
    public const int S131Repeats = 400;

    private static S101Workload? _s101;
    private static S131Workload? _s131;

    public static S101Workload S101(PerfContext ctx) => _s101 ??= LoadS101(ctx.CorpusPath);

    public static S131Workload S131(PerfContext ctx) => _s131 ??= LoadS131(ctx.CorpusPath);

    /// <summary>
    /// Captures the delegates an <see cref="ILuaDataProvider"/> registers, so a
    /// scenario can call the host functions without a Lua engine.
    /// </summary>
    public static IReadOnlyDictionary<string, object?> CaptureHostFunctions(Pipelines.Vector.Lua.ILuaDataProvider provider)
    {
        var context = new RecordingLuaContext();
        provider.RegisterHostFunctions(context);
        return context.Globals;
    }

    private static S101Workload LoadS101(string corpusPath)
    {
        var datasetDir = Path.Combine(corpusPath, "S101", "S-101", "DATASET_FILES");
        var largest = new DirectoryInfo(datasetDir).GetFiles("*.000").OrderByDescending(f => f.Length).ThenBy(f => f.Name, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidOperationException($"No .000 files found in {datasetDir}");
        var dataset = S101Dataset.Open(largest.FullName);
        using var fcStream = Specification.TryOpenFeatureCatalogue("S-101")
            ?? throw new InvalidOperationException("S-101 feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);

        var complex = new HashSet<string>(fc.ComplexAttributes.Select(a => a.Code), StringComparer.OrdinalIgnoreCase);
        var names = dataset.Document.AttributeTypeCatalogue.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var simple = names.Where(n => !complex.Contains(n)).ToArray();
        var complexNames = names.Where(complex.Contains).ToArray();

        // Top-level lookups of every simple code, a count of every complex
        // code, and the first instance of every complex code read for every
        // simple code: the shape of the S-101 rules' attribute reads.
        var queries = new List<(string Path, string Code, bool Count)>();
        foreach (var code in simple)
            queries.Add(("", code, false));
        foreach (var code in complexNames)
        {
            queries.Add(("", code, true));
            foreach (var sub in simple)
                queries.Add(($"{code}:1", sub, false));
        }

        return new S101Workload(dataset, fc, [.. queries]);
    }

    private static S131Workload LoadS131(string corpusPath)
    {
        using var fcStream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);
        var datasets = Directory.GetFiles(Path.Combine(corpusPath, "S131"), "*.gml")
            .Order(StringComparer.Ordinal)
            .Select(S131Dataset.Open)
            .ToArray();

        var queries = new List<(string Path, string Code, bool Count)>();
        foreach (var code in new[] { "featureName", "dimensions", "fixedDateRange", "periodicDateRange", "information" })
        {
            queries.Add(("", code, true));
            foreach (var sub in new[] { "name", "language", "nameUsage", "dateStart", "dateEnd", "text" })
                queries.Add(($"{code}:1", sub, false));
        }

        foreach (var code in new[] { "categoryOfHarbourFacility", "status", "colour", "berthIdentifier", "scaleMinimum", "verticalLength" })
            queries.Add(("", code, false));

        return new S131Workload(datasets, fc, [.. queries]);
    }

    public sealed record S101Workload(S101Dataset Dataset, FeatureCatalogue FeatureCatalogue, (string Path, string Code, bool Count)[] Queries);

    public sealed record S131Workload(S131Dataset[] Datasets, FeatureCatalogue FeatureCatalogue, (string Path, string Code, bool Count)[] Queries);

    private sealed class RecordingLuaContext : ILuaContext
    {
        public Dictionary<string, object?> Globals { get; } = new(StringComparer.Ordinal);

        public void Execute(string source)
        {
        }

        public void SetModuleLoader(Func<string, string?> loader)
        {
        }

        public void SetGlobal(string name, object? value) => Globals[name] = value;

        public object? GetGlobal(string name) => Globals.GetValueOrDefault(name);

        public object? Call(string functionName, params object?[] args) => null;

        public object?[] CallMultiReturn(string functionName, params object?[] args) => [];

        public string DescribeError(Exception exception) => exception.Message;

        public void Dispose()
        {
        }
    }
}
