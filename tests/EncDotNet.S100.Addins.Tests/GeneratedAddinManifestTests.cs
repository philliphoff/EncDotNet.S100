using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// The SDK's build writes each sample's addin.json beside its program (#2167). The host
/// discovers it there, and starts the sample from it without a hand-written manifest.
/// </summary>
[Collection(SampleAddinCollection.Name)]
public sealed class GeneratedAddinManifestTests
{
    [Theory]
    [InlineData("EncDotNet.S100.Addins.Ais.Sample", "sample.ais.simulator", AddinCapabilities.AisProviderV1)]
    [InlineData("EncDotNet.S100.Addins.Sonar.Sample", "sample.sonar.seabed", AddinCapabilities.SonarProviderV1)]
    [InlineData("EncDotNet.S100.Addins.Fleet.Sample", "sample.fleet.managed", AddinCapabilities.FleetProviderV1)]
    public async Task The_host_discovers_and_starts_a_sample_from_its_generated_addin_json(string sample, string id, string capability)
    {
        var folder = Path.GetDirectoryName(OutOfProcGrpcAisAddinTests.FindSampleAddinDll(sample));
        Assert.NotNull(folder);

        var manifest = Assert.Single(AddinDiscovery.Discover([folder]));

        Assert.Equal(id, manifest.Id);
        Assert.Equal("SoundCharts", manifest.Publisher);
        Assert.Equal("dotnet", manifest.Executable);
        Assert.Equal([sample + ".dll"], manifest.Arguments);
        Assert.Equal([capability], manifest.Capabilities);
        Assert.NotEmpty(manifest.Options);

        await using var host = new OutOfProcAddinHost(manifest, SampleAddinCollection.HostOptions);
        var runtime = await host.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(id, runtime.Id);
        Assert.Equal(manifest.Options.Select(o => o.Name), runtime.Options.Select(o => o.Name));
    }
}
