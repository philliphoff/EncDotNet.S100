using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Tests that launch a sample add-in process (<c>dotnet EncDotNet.S100.Addins.Ais.Sample.dll</c>
/// or <c>Sonar.Sample.dll</c>). They run one at a time, after <see cref="SampleAddinWarmup"/> has
/// started each sample once.
/// </summary>
/// <remarks>
/// <para>
/// On the Windows ARM CI runner the first start of the freshly built sample is slow: in the
/// runs that timed out, the first add-ins took 5–33 seconds to answer their first gRPC call,
/// while later starts in the same run were quick: a test that starts it three times took
/// 1–2 seconds. Three test classes each started the sample at once, alongside the other test
/// assemblies, so all of them paid that cost together and some passed the 15-second limit
/// (<see cref="OutOfProcAddinOptions.StartupTimeout"/> and
/// <see cref="Ais.AisEndpointProbe.DefaultTimeout"/>).
/// </para>
/// <para>
/// Running these tests in one collection keeps their starts from contending with each other,
/// and the warm-up pays the first-start cost once, with its own explicit limit, so the tests
/// keep the production limits.
/// </para>
/// </remarks>
[CollectionDefinition(Name)]
public sealed class SampleAddinCollection : ICollectionFixture<SampleAddinWarmup>
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Sample add-in process";

    /// <summary>
    /// How long a test waits for something that needs the sample to start, such as a restart:
    /// longer than <see cref="OutOfProcAddinOptions.StartupTimeout"/> allows a start, so the
    /// host's own limit decides whether a start was too slow, not the test's wait.
    /// </summary>
    public static readonly TimeSpan WaitTimeout = new OutOfProcAddinOptions().StartupTimeout + TimeSpan.FromSeconds(15);
}

/// <summary>Starts and stops each sample add-in once before the tests in <see cref="SampleAddinCollection"/>.</summary>
public sealed class SampleAddinWarmup : IAsyncLifetime
{
    /// <summary>
    /// How long the first start may take: well above the 33 seconds seen on the Windows ARM
    /// runner, and waited on the add-in's <c>READY</c> line and first answer, not slept.
    /// </summary>
    private static readonly TimeSpan FirstStartTimeout = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        await StartAsync("sample.ais.simulator", "EncDotNet.S100.Addins.Ais.Sample", AddinCapabilities.AisProviderV1);
        await StartAsync("sample.sonar.seabed", "EncDotNet.S100.Addins.Sonar.Sample", AddinCapabilities.SonarProviderV1);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static async Task StartAsync(string id, string sample, string capability)
    {
        await using var host = new OutOfProcAddinHost(
            new AddinManifestFile
            {
                Id = id,
                Version = "1.0.0",
                Executable = "dotnet",
                Arguments = [OutOfProcGrpcAisAddinTests.FindSampleAddinDll(sample)],
                Capabilities = [capability],
                Options = [new AddinManifestOption { Name = "ApiToken", Kind = SourceOptionKind.Secret }],
            },
            new OutOfProcAddinOptions { StartupTimeout = FirstStartTimeout });
        await host.StartAsync(TestContext.Current.CancellationToken);
    }
}
