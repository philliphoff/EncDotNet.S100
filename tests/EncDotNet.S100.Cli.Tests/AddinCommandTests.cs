using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>The <c>s100 addin</c> commands, against the sample AIS add-in.</summary>
[Collection(ConsoleCollection.Name)]
public sealed class AddinCommandTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("s100-addin-cli-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // An add-in that was slow to exit may still hold the folder on Windows.
        }
    }

    [Fact]
    public async Task Validate_reports_a_built_addin_as_valid_with_its_fingerprint()
    {
        var folder = SampleFolder();

        var (exit, stdout, _) = await RunAsync(["addin", "validate", folder, "--format", "json"]);

        Assert.Equal(0, exit);
        var result = JsonNode.Parse(stdout)?.AsObject();
        Assert.NotNull(result);
        Assert.True(result["valid"]?.GetValue<bool>());
        var addin = Assert.Single(result["addins"]?.AsArray() ?? []);
        Assert.Equal("sample.ais.simulator", addin?["id"]?.GetValue<string>());
        Assert.Equal("serving", addin?["health"]?.GetValue<string>());
        Assert.Matches("^[0-9a-f]{64}$", addin?["fingerprint"]?.GetValue<string>());
        Assert.Empty(addin?["errors"]?.AsArray() ?? []);
        Assert.Empty(addin?["warnings"]?.AsArray() ?? []);
    }

    [Fact]
    public async Task Validate_warns_of_a_stale_addin_json_and_fails_one_the_host_refuses()
    {
        WriteSampleManifest("stale", m => m["version"] = "9.9.9");
        WriteSampleManifest("other", m =>
        {
            m["id"] = "example.other";
            m["capabilities"] = new JsonArray(AddinCapabilities.PositionProviderV1);
        });

        var (exit, stdout, _) = await RunAsync(["addin", "validate", _temp]);

        Assert.Equal(AddinValidateCommand.AddinFailedExitCode, exit);
        Assert.Contains("Warning: version is '9.9.9' in addin.json but '1.0.0' in the add-in.", stdout);
        Assert.Contains("Error: SND3107: ", stdout);
        Assert.Contains("Add-in 'example.other' reported mismatched runtime id 'sample.ais.simulator'.", stdout);
        Assert.Contains("  Not valid.", stdout);
    }

    [Fact]
    public async Task Validate_refuses_a_folder_without_an_addin()
    {
        Assert.Equal(2, (await RunAsync(["addin", "validate", Path.Combine(_temp, "missing")])).Exit);
        var (exit, _, stderr) = await RunAsync(["addin", "validate", _temp]);
        Assert.Equal(2, exit);
        Assert.Contains("there's no addin.json", stderr);
    }

    [Fact]
    public async Task Probe_writes_each_message_as_a_line_of_json()
    {
        var folder = SampleFolder();

        var (exit, stdout, stderr) = await RunAsync(["addin", "probe", folder, "--count", "3", "--bbox", "-122.6,47.4,-122.2,47.8"]);

        Assert.Equal(0, exit);
        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(3, lines.Length);
        Assert.All(lines, line => JsonDocument.Parse(line).Dispose());
        Assert.Contains(lines, line => line.Contains("\"positions\"", StringComparison.Ordinal));
        Assert.Contains("sample.ais.simulator 1.0.0: ais.provider.v1", stderr);
        Assert.Contains("Capabilities: {", stderr);
    }

    [Fact]
    public async Task Probe_reads_fleet_provider_messages_as_json_lines()
    {
        var folder = SampleFolder("EncDotNet.S100.Addins.Fleet.Sample");

        var (exit, stdout, stderr) = await RunAsync(["addin", "probe", folder, "--capability", "fleet", "--count", "2", "--option", "IntervalMs=50"]);

        Assert.Equal(0, exit);
        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => JsonDocument.Parse(line).Dispose());
        Assert.Contains(lines, line => line.Contains("\"fleets\"", StringComparison.Ordinal));
        Assert.Contains("sample.fleet.managed 1.0.0: fleet.provider.v1", stderr);
        Assert.Contains("Capabilities: {", stderr);
    }

    [Fact]
    public async Task Probe_refuses_a_capability_the_addin_doesnt_offer()
    {
        var (exit, _, stderr) = await RunAsync(["addin", "probe", SampleFolder(), "--capability", "sonar", "--timeout", "15"]);

        Assert.Equal(2, exit);
        Assert.Contains("doesn't offer sonar.provider.v1", stderr);
    }

    [Fact]
    public async Task Probe_refuses_an_unencrypted_address_on_another_computer()
    {
        var (exit, _, stderr) = await RunAsync(["addin", "probe", "http://example.com:5000"]);

        Assert.Equal(2, exit);
        Assert.Contains("must use https", stderr);
    }

    [Theory]
    [InlineData(null, new[] { "ais.provider.v1" }, "ais.provider.v1")]
    [InlineData("position", new[] { "ais.provider.v1", "position.provider.v1" }, "position.provider.v1")]
    [InlineData("SONAR.provider.v1", new[] { "sonar.provider.v1" }, "sonar.provider.v1")]
    [InlineData("alerts", new[] { "sonar.provider.v1", "alerts.provider.v1" }, "alerts.provider.v1")]
    [InlineData("fleet", new[] { "ais.provider.v1", "fleet.provider.v1" }, "fleet.provider.v1")]
    [InlineData("FLEET.provider.v1", new[] { "fleet.provider.v1" }, "fleet.provider.v1")]
    [InlineData(null, new[] { "ais.provider.v1", "position.provider.v1" }, null)]
    [InlineData(null, new[] { "weather.provider.v1" }, null)]
    [InlineData("weather", new[] { "ais.provider.v1" }, null)]
    public void Probe_chooses_the_capability(string? requested, string[] offered, string? expected)
    {
        var manifest = new AddinManifest { Id = "example.addin" };
        manifest.Capabilities.Add(offered);

        var chosen = AddinProbeCommand.TryChooseCapability(manifest, requested, out var capability, out var problem);

        Assert.Equal(expected is not null, chosen);
        Assert.Equal(expected ?? string.Empty, capability);
        Assert.Equal(expected is null, problem.Length > 0);
    }

    [Theory]
    [InlineData("-122.6,47.4,-122.2,47.8", true)]
    [InlineData("170,-10,-170,10", true)]
    [InlineData("-122.6,47.8,-122.2,47.4", false)]
    [InlineData("-190,47.4,-122.2,47.8", false)]
    [InlineData("1,2,3", false)]
    [InlineData("a,b,c,d", false)]
    public void Probe_reads_a_bounding_box(string text, bool valid)
    {
        Assert.Equal(valid, AddinProbeCommand.TryParseBoundingBox(text, out _));
    }

    [Fact]
    public void Probe_reads_an_option_whose_value_holds_an_equals_sign()
    {
        Assert.True(AddinProbeCommand.TryParseOption("Url=https://x/?a=b", out var name, out var value));
        Assert.Equal("Url", name);
        Assert.Equal("https://x/?a=b", value);
        Assert.False(AddinProbeCommand.TryParseOption("=value", out _, out _));
        Assert.False(AddinProbeCommand.TryParseOption("novalue", out _, out _));
    }

    [Fact]
    public void Manifest_comparison_lists_what_addin_json_says_differently()
    {
        var file = new AddinManifestFile
        {
            Id = "example.addin",
            Version = "1.0.0",
            DisplayName = "Example",
            Executable = "example",
            Capabilities = [AddinCapabilities.AisProviderV1, AddinCapabilities.PositionProviderV1],
            Options =
            [
                new AddinManifestOption { Name = "Interval", Kind = SourceOptionKind.Duration },
                new AddinManifestOption { Name = "Host", Kind = SourceOptionKind.Text, Required = true },
                new AddinManifestOption { Name = "Gone" },
            ],
        };
        var runtime = new AddinManifest { Id = "example.addin", Version = "1.0.1", DisplayName = "Example" };
        runtime.Capabilities.Add(AddinCapabilities.AisProviderV1);
        runtime.Options.Add(new OptionFieldSchema { Name = "Interval", Kind = OptionKind.Integer });
        runtime.Options.Add(new OptionFieldSchema { Name = "Host", Kind = OptionKind.Text });
        runtime.Options.Add(new OptionFieldSchema { Name = "New", Kind = OptionKind.Text });

        var differences = AddinRunner.CompareManifests(file, runtime);

        Assert.Equal(
            [
                "version is '1.0.0' in addin.json but '1.0.1' in the add-in.",
                "addin.json declares capability 'position.provider.v1', which the add-in doesn't offer.",
                "Option 'Interval' is duration in addin.json but integer in the add-in.",
                "Option 'Host' is required in addin.json but optional in the add-in.",
                "addin.json declares option 'Gone', which the add-in doesn't take.",
                "The add-in takes option 'New', which addin.json doesn't declare, so SoundCharts doesn't show it.",
            ],
            differences);
    }

    [Fact]
    public void Pack_passes_the_runtime_zip_and_output_to_the_sdk()
    {
        var output = Path.Combine(_temp, "dist");
        var settings = new AddinPackCommand.Settings { Runtime = "win-x64", SelfContained = true, Zip = true, Output = output };

        Assert.Equal(
            [
                "AddinPack=true",
                "Configuration=Release",
                "RuntimeIdentifier=win-x64",
                "SelfContained=true",
                "AddinPackZip=true",
                $"AddinPackDir={Path.Combine(output, "win-x64")}{Path.DirectorySeparatorChar}",
            ],
            AddinPackCommand.PackProperties(settings));
        Assert.Equal(["AddinPack=true", "Configuration=Debug"], AddinPackCommand.PackProperties(new AddinPackCommand.Settings { Configuration = "Debug" }));
    }

    [Fact]
    public void Pack_reads_the_properties_msbuild_prints()
    {
        var properties = AddinPackCommand.ReadProperties("""
            Restore complete.
            {
              "Properties": {
                "AddinId": "example.addin",
                "PublishDir": "/p/bin/addin/any/example.addin/"
              }
            }
            """);

        Assert.Equal("example.addin", properties["AddinId"]);
        Assert.Equal("/p/bin/addin/any/example.addin/", properties["PublishDir"]);
        Assert.Empty(AddinPackCommand.ReadProperties("error"));
    }

    private void WriteSampleManifest(string name, Action<JsonObject> change)
    {
        var folder = SampleFolder();
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "addin.json")))?.AsObject()
            ?? throw new InvalidOperationException("The sample's addin.json isn't an object.");
        manifest["executable"] = "dotnet";
        manifest["arguments"] = new JsonArray(Path.Combine(folder, "EncDotNet.S100.Addins.Ais.Sample.dll"));
        change(manifest);
        var target = Directory.CreateDirectory(Path.Combine(_temp, name)).FullName;
        File.WriteAllText(Path.Combine(target, "addin.json"), manifest.ToJsonString());
    }

    /// <summary>A sample add-in's build output, which the build gives an addin.json.</summary>
    private static string SampleFolder(string sample = "EncDotNet.S100.Addins.Ais.Sample")
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Release";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "EncDotNet.S100.slnx")))
                continue;
            foreach (var candidate in new[] { configuration, "Release", "Debug" }.Distinct())
            {
                var folder = Path.Combine(dir.FullName, "tools", sample, "bin", candidate, "net10.0");
                if (File.Exists(Path.Combine(folder, AddinDiscovery.ManifestFileName)))
                    return folder;
            }
        }

        Assert.Skip($"{sample} hasn't been built.");
        return string.Empty;
    }

    private static async Task<(int Exit, string Stdout, string Stderr)> RunAsync(string[] args)
    {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exit = await CliApp.Build().RunAsync(args, TestContext.Current.CancellationToken);
            return (exit, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
