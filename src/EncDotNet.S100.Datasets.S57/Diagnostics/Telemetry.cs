using System.Diagnostics;
using EncDotNet.S100.Diagnostics;

namespace EncDotNet.S100.Datasets.S57.Diagnostics;

/// <summary>Per-assembly <see cref="ActivitySource"/> for <c>EncDotNet.S100.Datasets.S57</c>.</summary>
internal static class Telemetry
{
    public static readonly ActivitySource ActivitySource =
        S100Telemetry.CreateActivitySource(typeof(Telemetry));
}
