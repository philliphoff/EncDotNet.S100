using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using Grpc.Core;
using Grpc.Net.Client;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Tests that launch a sample add-in process (<c>dotnet EncDotNet.S100.Addins.Ais.Sample.dll</c>
/// or <c>Sonar.Sample.dll</c>). They run one at a time, after <see cref="SampleAddinWarmup"/> has
/// started each sample once.
/// </summary>
/// <remarks>
/// <para>
/// These tests check what the host and the add-in do, not how fast a busy computer does it,
/// so they start the sample with <see cref="HostOptions"/> and wait for events with
/// <see cref="WaitTimeout"/>, never with the production limits of 15 seconds
/// (<see cref="OutOfProcAddinOptions.StartupTimeout"/> and
/// <see cref="Ais.AisEndpointProbe.DefaultTimeout"/>).
/// </para>
/// <para>
/// <c>dotnet test</c> runs one test assembly per core, and each runs several tests at once. On
/// the Windows ARM CI runner, a new process and calls between processes then wait long for their
/// turn, while tests that only compute take no longer than on the Linux ARM runner. Any start
/// can be the slow one, not only the first: starts that take 1–2 seconds took over 15 in runs
/// where the warm-up had already started both samples, and a test that takes no time at all
/// once took 12.
/// </para>
/// <para>
/// Running these tests in one collection keeps their starts from contending with each other,
/// and the warm-up pays the higher first-start cost once.
/// </para>
/// </remarks>
[CollectionDefinition(Name)]
public sealed class SampleAddinCollection : ICollectionFixture<SampleAddinWarmup>
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Sample add-in process";

    /// <summary>
    /// How long the sample may take to start: about four times the longest start seen on the
    /// Windows ARM runner (33 seconds). It bounds a wait for the add-in's <c>READY</c> line and
    /// first answer, so only a start that hangs takes this long.
    /// </summary>
    public static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a test waits for something that may need the sample to start, such as a restart:
    /// longer than <see cref="StartupTimeout"/>, so a start that hangs is reported as one.
    /// </summary>
    public static readonly TimeSpan WaitTimeout = StartupTimeout + TimeSpan.FromSeconds(15);

    /// <summary>The options for a host that starts a sample.</summary>
    public static readonly OutOfProcAddinOptions HostOptions = new() { StartupTimeout = StartupTimeout };

    /// <summary>
    /// Asks a sample's process to exit without telling its host, as if it had crashed.
    /// The process can close the connection before the client has read the answer, so a
    /// lost answer isn't an error; the caller checks that the host saw the exit.
    /// </summary>
    public static async Task ExitAsync(GrpcChannel channel, CancellationToken cancellationToken)
    {
        try
        {
            await new AddinHost.AddinHostClient(channel).ShutdownAsync(new ShutdownRequest(), cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable)
        {
            // The process has gone.
        }
    }
}

/// <summary>Starts and stops each sample add-in once before the tests in <see cref="SampleAddinCollection"/>.</summary>
public sealed class SampleAddinWarmup : IAsyncLifetime
{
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
            SampleAddinCollection.HostOptions);
        await host.StartAsync(TestContext.Current.CancellationToken);
    }
}
