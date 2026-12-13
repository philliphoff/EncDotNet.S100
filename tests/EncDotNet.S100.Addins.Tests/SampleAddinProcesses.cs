using EncDotNet.S100.Addins.Host;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Tests that start the sample add-in as a child process. They run one at a
/// time, apart from the assembly's other tests.
/// </summary>
/// <remarks>
/// Each start is a cold start of an ASP.NET Core gRPC server. On a CI runner
/// with few cores, where <c>dotnet test</c> runs several test assemblies at
/// once, starting three of them together took longer than the host's
/// 15-second startup timeout. The waits below are for a slow computer, not for
/// how fast the add-in should be: a test that fails waits longer, one that
/// passes doesn't.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SampleAddinProcesses
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Sample add-in processes";

    /// <summary>How long the sample add-in may take to start and answer.</summary>
    public static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

    /// <summary>How long to wait for something that needs a start, such as a restart.</summary>
    public static readonly TimeSpan Timeout = StartupTimeout + TimeSpan.FromSeconds(30);

    /// <summary>The host's options with <see cref="StartupTimeout"/>.</summary>
    public static OutOfProcAddinOptions Options(
        TimeSpan? initialRestartBackoff = null,
        int? maxConsecutiveRestarts = null,
        TimeSpan? stableAfter = null)
    {
        var defaults = new OutOfProcAddinOptions();
        return new OutOfProcAddinOptions
        {
            StartupTimeout = StartupTimeout,
            InitialRestartBackoff = initialRestartBackoff ?? defaults.InitialRestartBackoff,
            MaxConsecutiveRestarts = maxConsecutiveRestarts ?? defaults.MaxConsecutiveRestarts,
            StableAfter = stableAfter ?? defaults.StableAfter,
        };
    }

    /// <summary>The path of the built sample add-in.</summary>
    public static string FindSampleAddinDll()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
            {
                foreach (var config in new[] { "Debug", "Release" })
                {
                    var candidate = Path.Combine(
                        dir.FullName,
                        "tools",
                        "EncDotNet.S100.Addins.Ais.Sample",
                        "bin",
                        config,
                        "net10.0",
                        "EncDotNet.S100.Addins.Ais.Sample.dll");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        throw new FileNotFoundException("Could not locate built EncDotNet.S100.Addins.Ais.Sample.dll.");
    }
}
