using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

public sealed class AddinDiscoveryAndSchemaTests
{
    [Fact]
    public void Discovery_loads_valid_manifests_filters_by_capability_and_skips_malformed()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"s100-addin-disc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var aisDir = Path.Combine(tempDir, "ais-provider");
            var weatherDir = Path.Combine(tempDir, "weather-provider");
            var brokenDir = Path.Combine(tempDir, "broken-provider");
            Directory.CreateDirectory(aisDir);
            Directory.CreateDirectory(weatherDir);
            Directory.CreateDirectory(brokenDir);

            File.WriteAllText(Path.Combine(aisDir, "addin.json"), """
                {
                  "id": "acme.ais",
                  "displayName": "Acme AIS",
                  "executable": "dotnet",
                  "arguments": ["acme.dll"],
                  "capabilities": ["ais.provider.v1"],
                  "priority": 75
                }
                """);
            File.WriteAllText(Path.Combine(weatherDir, "addin.json"), """
                {
                  "id": "acme.weather",
                  "displayName": "Acme Weather",
                  "executable": "./weather-addin",
                  "capabilities": ["weather.grid.v1"]
                }
                """);
            File.WriteAllText(Path.Combine(brokenDir, "addin.json"), "{ not valid json");

            var all = AddinDiscovery.Discover([tempDir]);
            Assert.Equal(2, all.Count);

            var aisOnly = AddinDiscovery.Discover([tempDir], AddinCapabilities.AisProviderV1);
            var single = Assert.Single(aisOnly);
            Assert.Equal("acme.ais", single.Id);
            Assert.Equal(75, single.Priority);
            Assert.Equal("dotnet", single.ResolveExecutablePath());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Option_schema_mapper_and_data_driven_SourceOptionsForm_work_without_reflection_type()
    {
        var manifest = new AddinManifest
        {
            Id = "acme.spire",
            DisplayName = "Spire AIS",
            Version = "1.0.0",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Options.Add(new OptionFieldSchema
        {
            Name = "ApiKey",
            Label = "Spire API Key",
            Description = "Account token",
            Kind = OptionKind.Secret,
            Required = true,
            EnvironmentVariable = "SPIRE_API_KEY",
        });
        manifest.Options.Add(new OptionFieldSchema
        {
            Name = "Region",
            Label = "Region",
            Kind = OptionKind.Choice,
            Choices = { "Global", "NorthAmerica", "Europe" },
        });
        manifest.DefaultOptions["Region"] = "Global";

        var fields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest);
        Assert.Equal(2, fields.Count);
        Assert.Equal(SourceOptionKind.Secret, fields[0].Kind);
        Assert.True(fields[0].Required);
        Assert.Equal("SPIRE_API_KEY", fields[0].EnvironmentVariable);
        Assert.Equal(SourceOptionKind.Choice, fields[1].Kind);
        Assert.Equal(["Global", "NorthAmerica", "Europe"], fields[1].Choices);

        var registration = new SourceRegistration
        {
            Id = manifest.Id,
            DisplayName = manifest.DisplayName,
            Spec = SpecName.Ais,
            OptionFields = fields,
            DefaultOptionValues = new Dictionary<string, string>(manifest.DefaultOptions, StringComparer.Ordinal),
            Create = _ => throw new NotImplementedException(),
        };

        Assert.Equal(2, SourceOptionsForm.Fields(registration).Count);
        Assert.Equal("ApiKey", SourceOptionsForm.MissingRequired(registration, null, _ => null)?.Name);
        Assert.Null(SourceOptionsForm.MissingRequired(registration, null, name => name == "SPIRE_API_KEY" ? "env-val" : null));

        var built = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(
            SourceOptionsForm.Build(registration, new Dictionary<string, string>
            {
                ["ApiKey"] = "sc-secret:acme.spire.apiKey",
                ["Region"] = "Europe",
            }));
        Assert.Equal("Europe", built["Region"]);
        Assert.Equal("sc-secret:acme.spire.apiKey", built["ApiKey"]);

        Assert.Throws<FormatException>(() =>
            SourceOptionsForm.Build(registration, new Dictionary<string, string>
            {
                ["ApiKey"] = "key",
                ["Region"] = "Antarctica",
            }));
    }
}
