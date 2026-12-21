using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>The add-in writes the addin.json the host reads, and notices one that disagrees with it.</summary>
public sealed class AddinManifestJsonTests : IDisposable
{
    private static readonly AddinIdentity Identity = new("tests.manifest", "2.0.1")
    {
        DisplayName = "Manifest test",
        Description = "Writes its own manifest.",
        Publisher = "Example Marine",
    };

    private readonly string _folder = Directory.CreateTempSubdirectory("s100-manifest-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_host_loads_the_written_manifest_and_accepts_the_addin_against_it()
    {
        await using var app = Build([]);
        var path = Path.Combine(_folder, "addin.json");
        await File.WriteAllTextAsync(path, app.CreateManifestJson("dotnet", ["Tests.Manifest.dll", "--fast"]), TestContext.Current.CancellationToken);

        var file = AddinManifestFile.Load(path);

        Assert.Equal("tests.manifest", file.Id);
        Assert.Equal("2.0.1", file.Version);
        Assert.Equal("Manifest test", file.DisplayName);
        Assert.Equal("Writes its own manifest.", file.Description);
        Assert.Equal("Example Marine", file.Publisher);
        Assert.Equal("dotnet", file.Executable);
        Assert.Equal(["Tests.Manifest.dll", "--fast"], file.Arguments);
        Assert.Equal([AddinCapabilities.AisProviderV1], file.Capabilities);
        Assert.Equal(TestOptions.Descriptors.Select(d => d.Name), file.Options.Select(o => o.Name));
        Assert.Equal(SourceOptionKind.Secret, file.Options.Single(o => o.Name == "ApiKey").Kind);
        Assert.True(file.Options.Single(o => o.Name == "ApiKey").Required);
        Assert.Null(file.Options.Single(o => o.Name == "ApiKey").DefaultValue);
        Assert.Equal(SourceOptionKind.Duration, file.Options.Single(o => o.Name == "PollInterval").Kind);
        Assert.Equal("00:00:10", file.Options.Single(o => o.Name == "PollInterval").DefaultValue);
        Assert.Equal(SourceOptionKind.Url, file.Options.Single(o => o.Name == "endpoint_url").Kind);
        Assert.Equal(["Global", "NorthAtlantic"], file.Options.Single(o => o.Name == "Region").Choices);

        OutOfProcAddinHost.ValidateRuntimeManifest(file, app.Manifest);
    }

    [Fact]
    public async Task The_written_manifest_is_the_same_bytes_every_time()
    {
        await using var first = Build([]);
        await using var second = Build([]);

        var json = first.CreateManifestJson("Tests.Manifest.exe", []);

        Assert.Equal(json, second.CreateManifestJson("Tests.Manifest.exe", []));
        Assert.DoesNotContain('\r', json);
        Assert.EndsWith("}\n", json, StringComparison.Ordinal);
        Assert.Empty(first.CompareWithManifestJson(json));
    }

    [Fact]
    public async Task Each_difference_from_the_addin_is_reported()
    {
        await using var app = Build([]);
        var json = app.CreateManifestJson("dotnet", ["Tests.Manifest.dll"])
            .Replace("\"2.0.1\"", "\"2.0.0\"", StringComparison.Ordinal)
            .Replace("\"ais.provider.v1\"", "\"position.provider.v1\"", StringComparison.Ordinal)
            .Replace("\"00:00:10\"", "\"00:00:30\"", StringComparison.Ordinal)
            .Replace("\"name\": \"Station\"", "\"name\": \"HomeStation\"", StringComparison.Ordinal);

        var differences = app.CompareWithManifestJson(json);

        Assert.Equal(
            [
                "version is '2.0.0' in addin.json but '2.0.1' in the add-in.",
                "capabilities are [position.provider.v1] in addin.json but [ais.provider.v1] in the add-in.",
                "option 'Station' is missing from addin.json.",
                "option 'PollInterval' defaultValue is '00:00:30' in addin.json but '00:00:10' in the add-in.",
                "option 'HomeStation' is in addin.json but not in the add-in.",
            ],
            differences);
    }

    [Fact]
    public async Task Declared_host_services_go_into_the_manifest_and_addin_json()
    {
        await using var app = Build([], AddinHostServices.OwnShipV1);
        var path = Path.Combine(_folder, "addin.json");
        var json = app.CreateManifestJson("dotnet", []);
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        var file = AddinManifestFile.Load(path);

        Assert.Equal([AddinHostServices.OwnShipV1], app.Manifest.HostServices);
        Assert.Equal([AddinHostServices.OwnShipV1], file.HostServices);
        OutOfProcAddinHost.ValidateRuntimeManifest(file, app.Manifest);

        await using var without = Build([]);
        Assert.DoesNotContain("hostServices", without.CreateManifestJson("dotnet", []), StringComparison.Ordinal);
        Assert.Equal(
            ["hostServices are [host.ownship.v1] in addin.json but [] in the add-in."],
            without.CompareWithManifestJson(json));
    }

    [Theory]
    [InlineData("host.ownship.v1:dimensions")]
    [InlineData("ownship")]
    public void A_scope_or_malformed_host_service_is_refused(string serviceId)
    {
        var builder = AddinApplication.CreateBuilder([], Identity);
        Assert.Throws<ArgumentException>(() => builder.AddHostService(serviceId));
    }

    [Fact]
    public async Task The_hosts_aliases_for_option_kinds_and_a_differently_cased_id_agree()
    {
        await using var app = Build([]);
        var json = app.CreateManifestJson("dotnet", [])
            .Replace("\"tests.manifest\"", "\"Tests.Manifest\"", StringComparison.Ordinal)
            .Replace("\"kind\": \"text\"", "\"kind\": \"string\"", StringComparison.Ordinal)
            .Replace("\"kind\": \"boolean\"", "\"kind\": \"bool\"", StringComparison.Ordinal);

        Assert.Empty(app.CompareWithManifestJson(json));
        Assert.Equal(["addin.json isn't a JSON object."], app.CompareWithManifestJson("[]"));
        Assert.Single(app.CompareWithManifestJson("{"));
    }

    [Fact]
    public async Task RunAsync_writes_the_manifest_instead_of_listening_when_asked()
    {
        var path = Path.Combine(_folder, "out", "addin.json");
        await using var app = Build(
            ["--write-manifest", path, "--manifest-executable", "dotnet", "--manifest-argument", "Tests.Manifest.dll", "--manifest-argument", "--fast"]);

        Assert.Equal(0, await app.RunAsync(TestContext.Current.CancellationToken));

        Assert.Null(app.Address);
        Assert.Equal(app.CreateManifestJson("dotnet", ["Tests.Manifest.dll", "--fast"]), await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunAsync_returns_1_when_the_manifest_cant_be_written()
    {
        var blocker = Path.Combine(_folder, "a-file");
        await File.WriteAllTextAsync(blocker, "not a folder", TestContext.Current.CancellationToken);
        await using var app = Build(["--write-manifest", Path.Combine(blocker, "addin.json"), "--manifest-executable", "dotnet"]);

        Assert.Equal(1, await app.RunAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData((object)new[] { "--write-manifest", "a.json" })]
    [InlineData((object)new[] { "--manifest-executable", "dotnet" })]
    [InlineData((object)new[] { "--write-manifest" })]
    public void An_incomplete_manifest_request_is_refused(string[] args) =>
        Assert.Throws<ArgumentException>(() => AddinManifestRequest.Parse(args));

    [Fact]
    public void A_manifest_request_keeps_the_arguments_in_order()
    {
        Assert.Null(AddinManifestRequest.Parse(["--uds", "/tmp/a.sock"]));
        var request = AddinManifestRequest.Parse(
            ["--manifest-argument", "a", "--write-manifest", "m.json", "--manifest-argument", "b", "--manifest-executable", "prog"]);

        Assert.NotNull(request);
        Assert.Equal("m.json", request.Path);
        Assert.Equal("prog", request.Executable);
        Assert.Equal(["a", "b"], request.Arguments);
    }

    private static AddinApplication Build(string[] args, params string[] hostServices)
    {
        var builder = AddinApplication.CreateBuilder(args, Identity);
        builder.AddOptions<TestOptions>();
        builder.AddCapability<EmptyAisProvider>(AddinCapabilities.AisProviderV1);
        foreach (var service in hostServices)
        {
            builder.AddHostService(service);
        }

        return builder.Build();
    }

    private sealed class EmptyAisProvider : AisProvider.AisProviderBase
    {
    }
}
