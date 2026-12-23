using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Covers strict static manifests, SHA-256 directory fingerprinting, trust
/// persistence, session-only allowances, secret/environment isolation, and
/// lazy lease-based process supervision in <see cref="AddinHostManager"/>.
/// </summary>
[Collection(SampleAddinCollection.Name)]
public sealed class AddinTrustAndHostManagerTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-addin-trust-");

    public void Dispose()
    {
        try
        {
            _temp.Delete(recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    [Theory]
    [InlineData("""{ "id": "a.b", "executable": "dotnet", "capabilities": ["ais.provider.v1"] }""", "version")]
    [InlineData("""{ "id": "a.b", "version": "1.0.0", "executable": "dotnet" }""", "capabilities")]
    [InlineData("""{ "id": "a.b", "version": "1.0.0", "executable": "dotnet", "capabilities": [] }""", "capabilities")]
    [InlineData("""{ "id": "a.b", "version": "1.0.0", "protocolVersion": 99, "executable": "dotnet", "capabilities": ["ais.provider.v1"] }""", "protocol version")]
    [InlineData("""{ "id": "../escape", "version": "1.0.0", "executable": "dotnet", "capabilities": ["ais.provider.v1"] }""", "invalid id")]
    [InlineData("""{ "id": "a.b", "version": "1.0.0", "executable": "dotnet", "capabilities": ["ais.provider.v1"], "environment": { "S100_ADDIN_UDS_PATH": "/tmp/x" } }""", "reserved")]
    [InlineData("""{ "id": "a.b", "version": "1.0.0", "executable": "dotnet", "capabilities": ["ais.provider.v1"], "options": [{ "name": "Key", "kind": "secret", "defaultValue": "oops" }] }""", "secret")]
    public void Manifest_load_rejects_missing_or_unsafe_fields(string json, string expectedMessageFragment)
    {
        var path = Path.Combine(_temp.FullName, $"bad-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);

        var ex = Assert.Throws<InvalidDataException>(() => AddinManifestFile.Load(path));
        Assert.Contains(expectedMessageFragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fingerprint_detects_directory_changes_and_ignores_transient_cache_files()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_temp.FullName, "fp-addin"));
        var manifestPath = Path.Combine(dir.FullName, "addin.json");
        var payloadPath = Path.Combine(dir.FullName, "worker.txt");
        File.WriteAllText(manifestPath, """
            {
              "id": "acme.fp",
              "version": "1.0.0",
              "executable": "./worker.txt",
              "capabilities": ["ais.provider.v1"]
            }
            """);
        File.WriteAllText(payloadPath, "v1");

        var manifest = AddinManifestFile.Load(manifestPath);
        var hash1 = AddinFingerprint.Compute(manifest);
        Assert.Equal(64, hash1.Length);

        // Excluded cache/OS artifacts do not change the fingerprint.
        File.WriteAllText(Path.Combine(dir.FullName, ".DS_Store"), "mac");
        var pycache = Directory.CreateDirectory(Path.Combine(dir.FullName, "__pycache__"));
        File.WriteAllText(Path.Combine(pycache.FullName, "mod.pyc"), "bytecode");
        Assert.Equal(hash1, AddinFingerprint.Compute(manifest));

        // Modifying a payload file changes the fingerprint.
        File.WriteAllText(payloadPath, "v2");
        var hash2 = AddinFingerprint.Compute(manifest);
        Assert.NotEqual(hash1, hash2);

        // Adding a new file also changes the fingerprint.
        File.WriteAllText(Path.Combine(dir.FullName, "extra.dll"), "extra");
        Assert.NotEqual(hash2, AddinFingerprint.Compute(manifest));
    }

    [Fact]
    public void Secret_scope_isolates_stored_secrets_and_environment_variables()
    {
        var manifest = new AddinManifestFile
        {
            Id = "acme.spire-ais",
            Version = "1.0.0",
            Executable = "dotnet",
            Capabilities = [AddinCapabilities.AisProviderV1],
            Options =
            [
                new AddinManifestOption { Name = "ApiKey", Kind = SourceOptionKind.Secret, Required = true },
                new AddinManifestOption { Name = "SecondaryKey", Kind = SourceOptionKind.Secret },
                new AddinManifestOption { Name = "Region", Kind = SourceOptionKind.Text, DefaultValue = "Global" },
            ],
        };

        Assert.Equal("addin.acme.spire-ais.ApiKey", AddinSecretScope.SecretName(manifest.Id, "ApiKey"));
        Assert.Equal("S100_ADDIN_ACME_SPIRE_AIS_APIKEY", AddinSecretScope.ScopedEnvironmentVariable(manifest.Id, "ApiKey"));
        Assert.True(AddinSecretScope.IsOwnedSecretName(manifest.Id, "addin.acme.spire-ais.ApiKey"));
        Assert.False(AddinSecretScope.IsOwnedSecretName(manifest.Id, "addin.other.ApiKey"));
        Assert.False(AddinSecretScope.IsOwnedSecretName(manifest.Id, "ais.aisstream.apiKey"));

        var secrets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["addin.acme.spire-ais.ApiKey"] = "my-secret",
            ["ais.aisstream.apiKey"] = "stolen-aisstream-key",
            ["addin.other.ApiKey"] = "stolen-other-addin-key",
        };
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ENCDOTNET_AIS_STREAM_KEY"] = "host-aisstream-env",
            ["S100_ADDIN_ACME_SPIRE_AIS_SECONDARYKEY"] = "scoped-env-secret",
        };

        var savedOptions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ApiKey"] = SecretReference.For("addin.acme.spire-ais.ApiKey"),
            // Attempted cross-scope secret references must be dropped.
            ["Stolen1"] = SecretReference.For("ais.aisstream.apiKey"),
            ["Stolen2"] = SecretReference.For("addin.other.ApiKey"),
        };

        var resolved = AddinSecretScope.ResolveConfig(
            manifest,
            savedOptions,
            readSecret: name => secrets.GetValueOrDefault(name),
            readEnvironment: name => env.GetValueOrDefault(name));

        Assert.Equal("my-secret", resolved["ApiKey"]);
        Assert.Equal("scoped-env-secret", resolved["SecondaryKey"]);
        Assert.Equal("Global", resolved["Region"]);
        Assert.False(resolved.ContainsKey("Stolen1"));
        Assert.False(resolved.ContainsKey("Stolen2"));
    }

    [Fact]
    public void Runtime_manifest_validation_blocks_escalation()
    {
        var staticManifest = new AddinManifestFile
        {
            Id = "acme.ais",
            Version = "1.0.0",
            Executable = "dotnet",
            Capabilities = [AddinCapabilities.AisProviderV1],
            Options = [new AddinManifestOption { Name = "ApiKey", Kind = SourceOptionKind.Secret }],
        };

        // Undeclared capability rejected.
        var extraCap = new AddinManifest { Id = "acme.ais", ProtocolVersion = 1 };
        extraCap.Capabilities.Add(AddinCapabilities.AisProviderV1);
        extraCap.Capabilities.Add("weather.grid.v1");
        Assert.Throws<InvalidOperationException>(() => OutOfProcAddinHost.ValidateRuntimeManifest(staticManifest, extraCap));

        // Mismatched id rejected.
        var wrongId = new AddinManifest { Id = "evil.other", ProtocolVersion = 1 };
        wrongId.Capabilities.Add(AddinCapabilities.AisProviderV1);
        Assert.Throws<InvalidOperationException>(() => OutOfProcAddinHost.ValidateRuntimeManifest(staticManifest, wrongId));

        // Undeclared secret option rejected.
        var undeclaredSecret = new AddinManifest { Id = "acme.ais", ProtocolVersion = 1 };
        undeclaredSecret.Capabilities.Add(AddinCapabilities.AisProviderV1);
        undeclaredSecret.Options.Add(new OptionFieldSchema { Name = "SneakySecret", Kind = OptionKind.Secret });
        Assert.Throws<InvalidOperationException>(() => OutOfProcAddinHost.ValidateRuntimeManifest(staticManifest, undeclaredSecret));
    }

    [Fact]
    public void Trust_store_persists_decisions_detects_changes_and_fails_closed_on_corruption()
    {
        var trustFile = Path.Combine(_temp.FullName, "addins-trust.json");
        var addinDir = Directory.CreateDirectory(Path.Combine(_temp.FullName, "addins", "demo"));
        var manifestPath = Path.Combine(addinDir.FullName, "addin.json");
        var payloadPath = Path.Combine(addinDir.FullName, "payload.txt");
        File.WriteAllText(payloadPath, "original");
        File.WriteAllText(manifestPath, """
            {
              "id": "demo.addin",
              "version": "1.0.0",
              "executable": "dotnet",
              "capabilities": ["ais.provider.v1"]
            }
            """);

        var manifest = AddinManifestFile.Load(manifestPath);
        var hash = AddinFingerprint.Compute(manifest);

        var store = new JsonAddinTrustStore(trustFile);
        Assert.Equal(AddinTrustState.PendingReview, AddinTrustEvaluator.Evaluate(store, manifest, hash));

        store.Save(new AddinTrustRecord
        {
            Id = manifest.Id,
            ManifestPath = manifestPath,
            Executable = manifest.ResolveExecutablePath(),
            ContentHash = hash,
            Version = manifest.Version,
            Capabilities = manifest.Capabilities,
            Decision = AddinTrustDecision.Allowed,
            DecidedAt = DateTimeOffset.UtcNow,
        });

        // Reload from disk.
        var reloaded = new JsonAddinTrustStore(trustFile);
        Assert.Equal(AddinTrustState.Allowed, AddinTrustEvaluator.Evaluate(reloaded, manifest, hash));

        // File modification invalidates approval.
        File.WriteAllText(payloadPath, "tampered");
        var changedHash = AddinFingerprint.Compute(manifest);
        Assert.Equal(AddinTrustState.Changed, AddinTrustEvaluator.Evaluate(reloaded, manifest, changedHash));

        // Corrupt trust file fails closed.
        File.WriteAllText(trustFile, "{ corrupt json");
        var corruptStore = new JsonAddinTrustStore(trustFile);
        Assert.Equal(AddinTrustState.PendingReview, AddinTrustEvaluator.Evaluate(corruptStore, manifest, hash));

        // Session-only --allow-addin authorizes without persisting.
        var sessionStore = new JsonAddinTrustStore(trustFile, sessionAllowedIds: ["demo.addin"]);
        Assert.Equal(AddinTrustState.Allowed, AddinTrustEvaluator.Evaluate(sessionStore, manifest, changedHash));
        Assert.Null(sessionStore.Get("demo.addin"));
    }

    [Fact]
    public async Task Host_manager_enforces_opt_in_lazy_leases_tamper_check_and_revocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var addinsRoot = Directory.CreateDirectory(Path.Combine(_temp.FullName, "addins"));
        var dataRoot = Path.Combine(_temp.FullName, "addin-data");
        var trustFile = Path.Combine(_temp.FullName, "addins-trust.json");

        var sampleDir = Directory.CreateDirectory(Path.Combine(addinsRoot.FullName, "sample"));
        var markerFile = Path.Combine(sampleDir.FullName, "marker.txt");
        File.WriteAllText(markerFile, "v1");
        File.WriteAllText(Path.Combine(sampleDir.FullName, "addin.json"), $$"""
            {
              "id": "sample.ais.simulator",
              "version": "1.0.0",
              "publisher": "SoundCharts",
              "displayName": "Sample AIS",
              "executable": "dotnet",
              "arguments": ["{{OutOfProcGrpcAisAddinTests.FindSampleAddinDll().Replace("\\", "\\\\")}}"],
              "capabilities": ["{{AddinCapabilities.AisProviderV1}}"],
              "options": [
                { "name": "IntervalMs", "kind": "integer", "defaultValue": "200" },
                { "name": "ApiToken", "kind": "secret" }
              ]
            }
            """);

        var trustStore = new JsonAddinTrustStore(trustFile);
        await using var manager = new AddinHostManager(
            [addinsRoot.FullName],
            trustStore,
            hostOptions: SampleAddinCollection.HostOptions,
            dataRootDirectory: dataRoot);

        // Discovery lists the add-in without running it.
        var discovered = Assert.Single(manager.GetByCapability(AddinCapabilities.AisProviderV1));
        Assert.Equal(AddinTrustState.PendingReview, discovered.TrustState);
        Assert.False(discovered.IsRunning);
        Assert.Equal(AddinVerificationStatus.Unverified, discovered.Verification?.Status);

        // Unapproved add-in cannot be acquired.
        var notTrusted = await Assert.ThrowsAsync<AddinNotTrustedException>(
            () => manager.AcquireAsync("sample.ais.simulator", AddinCapabilities.AisProviderV1, ct));
        Assert.Equal(AddinTrustState.PendingReview, notTrusted.TrustState);

        // Allowing does not launch until a capability acquires a lease.
        var allowed = manager.Allow("sample.ais.simulator");
        Assert.Equal(AddinTrustState.Allowed, allowed.TrustState);
        Assert.False(allowed.IsRunning);

        // Acquiring two leases shares one supervised process; releasing both stops it.
        var lease1 = await manager.AcquireAsync("sample.ais.simulator", AddinCapabilities.AisProviderV1, ct);
        var lease2 = await manager.AcquireAsync("sample.ais.simulator", AddinCapabilities.AisProviderV1, ct);
        Assert.Same(lease1.Host, lease2.Host);
        Assert.True(lease1.Host.IsRunning);
        Assert.Equal(2, manager.Get("sample.ais.simulator")!.ActiveLeases);
        Assert.True(Directory.Exists(Path.Combine(dataRoot, "sample.ais.simulator")));

        await lease1.DisposeAsync();
        Assert.True(lease2.Host.IsRunning);
        Assert.Equal(1, manager.Get("sample.ais.simulator")!.ActiveLeases);

        await lease2.DisposeAsync();
        Assert.False(lease2.Host.IsRunning);
        Assert.Equal(0, manager.Get("sample.ais.simulator")!.ActiveLeases);

        // Modifying a file on disk after approval blocks the next launch (TOCTOU check).
        File.WriteAllText(markerFile, "v2-tampered");
        var changedEx = await Assert.ThrowsAsync<AddinNotTrustedException>(
            () => manager.AcquireAsync("sample.ais.simulator", AddinCapabilities.AisProviderV1, ct));
        Assert.Equal(AddinTrustState.Changed, changedEx.TrustState);
        Assert.Equal(AddinTrustState.Changed, manager.Get("sample.ais.simulator")!.TrustState);

        // Re-allow and verify Revoke immediately stops a running add-in.
        manager.Allow("sample.ais.simulator");
        var lease3 = await manager.AcquireAsync("sample.ais.simulator", AddinCapabilities.AisProviderV1, ct);
        Assert.True(lease3.Host.IsRunning);
        await manager.RevokeAsync("sample.ais.simulator", ct);
        Assert.False(lease3.Host.IsRunning);
        Assert.Equal(AddinTrustState.PendingReview, manager.Get("sample.ais.simulator")!.TrustState);
        await lease3.DisposeAsync();
    }

    [Fact]
    public async Task Child_process_environment_is_scrubbed_by_default()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell script to inspect child environment.");
        var ct = TestContext.Current.CancellationToken;
        var secretVar = $"S100_TEST_PARENT_SECRET_{Guid.NewGuid():N}";
        var dumpFile = Path.Combine(_temp.FullName, "child-env.txt");
        var dataDir = Path.Combine(_temp.FullName, "child-data");
        var scriptPath = Path.Combine(_temp.FullName, "dump-env.sh");
        File.WriteAllText(scriptPath, $"""
            #!/bin/sh
            env > "{dumpFile}"
            exit 0
            """);

        Environment.SetEnvironmentVariable(secretVar, "top-secret-value");
        try
        {
            var manifest = new AddinManifestFile
            {
                Id = "env.probe",
                Version = "1.0.0",
                Executable = "/bin/sh",
                Arguments = [scriptPath],
                Capabilities = [AddinCapabilities.AisProviderV1],
                Environment = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["DECLARED_VAR"] = "explicit-ok",
                },
            };

            await using var host = new OutOfProcAddinHost(
                manifest,
                new OutOfProcAddinOptions { DataDirectory = dataDir });

            // Script exits before READY, which is expected — we only need the dumped environment.
            await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(ct));

            var dumped = File.ReadAllText(dumpFile);
            Assert.DoesNotContain(secretVar, dumped, StringComparison.Ordinal);
            Assert.DoesNotContain("top-secret-value", dumped, StringComparison.Ordinal);
            Assert.Contains("DECLARED_VAR=explicit-ok", dumped, StringComparison.Ordinal);
            Assert.Contains($"{AddinCapabilities.UnixSocketEnvironmentVariable}=", dumped, StringComparison.Ordinal);
            Assert.Contains($"{AddinCapabilities.DataDirectoryEnvironmentVariable}={dataDir}", dumped, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretVar, null);
        }
    }
}
