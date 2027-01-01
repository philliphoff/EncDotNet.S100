using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Quantities;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Tests;

/// <summary>
/// Covers the host-context services (#2176): <c>hostServices</c> in
/// <c>addin.json</c> and <c>GetManifest</c>, their grants in the trust store,
/// and the per-launch endpoint that serves them with a token.
/// </summary>
[Collection(SampleAddinCollection.Name)]
public sealed class HostServicesTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("s100-hostsvc-");

    public void Dispose() => TestFolders.Delete(_temp.FullName);

    [Fact]
    public void Manifest_reads_host_services()
    {
        var manifest = LoadManifest("""
            { "id": "acme.alarm", "version": "1.0.0", "executable": "dotnet",
              "capabilities": ["ais.provider.v1"], "hostServices": [" host.ownship.v1 ", "host.ownship.v1", "host.view.v1"] }
            """);

        Assert.Equal(["host.ownship.v1", "host.view.v1"], manifest.HostServices);
    }

    [Theory]
    [InlineData("host.ownship.v1:dimensions", "scope")]
    [InlineData("ownship.v1", "invalid host service")]
    [InlineData("host.OwnShip.v1", "invalid host service")]
    [InlineData("host.ownship.1", "invalid host service")]
    public void Manifest_rejects_scopes_and_malformed_host_services(string service, string expectedMessageFragment)
    {
        var ex = Assert.Throws<InvalidDataException>(() => LoadManifest($$"""
            { "id": "acme.alarm", "version": "1.0.0", "executable": "dotnet",
              "capabilities": ["ais.provider.v1"], "hostServices": ["{{service}}"] }
            """));

        Assert.Contains(expectedMessageFragment, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(AddinHostServices.UnixSocketEnvironmentVariable)]
    [InlineData(AddinHostServices.TokenEnvironmentVariable)]
    public void Manifest_cannot_set_the_host_service_variables(string variable)
    {
        var ex = Assert.Throws<InvalidDataException>(() => LoadManifest($$"""
            { "id": "acme.alarm", "version": "1.0.0", "executable": "dotnet",
              "capabilities": ["ais.provider.v1"], "environment": { "{{variable}}": "x" } }
            """));

        Assert.Contains("reserved", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("host.ownship.v1", true)]
    [InlineData("host.under-keel.v12", true)]
    [InlineData("host.ownship.v0", false)]
    [InlineData("host.ownship.v01", false)]
    [InlineData("host..v1", false)]
    [InlineData("host.ownship.v1.extra", false)]
    [InlineData("host.ownship.v1:dimensions", false)]
    [InlineData(null, false)]
    public void Service_ids_are_checked(string? id, bool expected) =>
        Assert.Equal(expected, AddinHostServices.IsValidId(id));

    [Fact]
    public void Runtime_manifest_must_list_the_same_host_services()
    {
        var declared = Manifest([AddinHostServices.OwnShipV1]);

        OutOfProcAddinHost.ValidateRuntimeManifest(declared, Runtime([AddinHostServices.OwnShipV1]));

        var missing = Assert.Throws<CodedException>(() => OutOfProcAddinHost.ValidateRuntimeManifest(declared, Runtime([])));
        Assert.Contains("didn't report it", missing.Message, StringComparison.Ordinal);

        var undeclared = Assert.Throws<CodedException>(
            () => OutOfProcAddinHost.ValidateRuntimeManifest(Manifest([]), Runtime([AddinHostServices.OwnShipV1])));
        Assert.Contains("doesn't declare", undeclared.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_allowed_record_must_grant_every_declared_host_service()
    {
        var manifest = Manifest([AddinHostServices.OwnShipV1]);
        var store = new InMemoryAddinTrustStore();
        var record = new AddinTrustRecord
        {
            Id = manifest.Id,
            ManifestPath = Path.GetFullPath(manifest.ManifestPath ?? string.Empty),
            Executable = manifest.ResolveExecutablePath(),
            ContentHash = "abc",
            Decision = AddinTrustDecision.Allowed,
            DecidedAt = DateTimeOffset.UnixEpoch,
        };

        store.Save(record);
        Assert.Equal(AddinTrustState.Changed, AddinTrustEvaluator.Evaluate(store, manifest, "abc"));

        store.Save(record with { HostServices = [AddinHostServices.OwnShipV1] });
        Assert.Equal(AddinTrustState.Allowed, AddinTrustEvaluator.Evaluate(store, manifest, "abc"));
    }

    [Fact]
    public void Allowing_an_addin_records_its_host_services()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_temp.FullName, "alarm"));
        File.WriteAllText(Path.Combine(dir.FullName, "addin.json"), """
            { "id": "acme.alarm", "version": "1.0.0", "executable": "dotnet",
              "capabilities": ["ais.provider.v1"], "hostServices": ["host.ownship.v1"] }
            """);
        var store = new InMemoryAddinTrustStore();
        var manager = new AddinHostManager([_temp.FullName], store);

        Assert.Equal(AddinTrustState.PendingReview, manager.Get("acme.alarm")?.TrustState);
        var allowed = manager.Allow("acme.alarm");

        Assert.Equal(AddinTrustState.Allowed, allowed.TrustState);
        Assert.Equal([AddinHostServices.OwnShipV1], store.Get("acme.alarm")?.HostServices);
    }

    [Fact]
    public async Task HostInfo_reports_each_service_as_available_not_granted_or_not_in_this_host()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var endpoint = await StartAsync(new FakeOwnShip(), ["host.view.v1"], ct);

        var reply = await new HostInfo.HostInfoClient(Channel(endpoint)).GetServicesAsync(
            new GetServicesRequest(), Token(endpoint), cancellationToken: ct);

        Assert.Equal("Test host", reply.HostName);
        Assert.Collection(
            reply.Services,
            s => Assert.Equal(("host.ownship.v1", HostServiceStatus.NotGranted), (s.Id, s.Status)),
            s => Assert.Equal(("host.view.v1", HostServiceStatus.NotInHost), (s.Id, s.Status)));

        await using var granted = await StartAsync(new FakeOwnShip(), [AddinHostServices.OwnShipV1], ct);
        var grantedReply = await new HostInfo.HostInfoClient(Channel(granted)).GetServicesAsync(
            new GetServicesRequest(), Token(granted), cancellationToken: ct);
        Assert.Equal(HostServiceStatus.Available, Assert.Single(grantedReply.Services).Status);
    }

    [Fact]
    public async Task Calls_without_the_token_are_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var endpoint = await StartAsync(new FakeOwnShip(), [AddinHostServices.OwnShipV1], ct);
        var client = new OwnShip.OwnShipClient(Channel(endpoint));

        var none = await Assert.ThrowsAsync<RpcException>(
            () => client.GetAsync(new GetOwnShipRequest(), cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.Unauthenticated, none.StatusCode);

        var wrong = await Assert.ThrowsAsync<RpcException>(
            () => client.GetAsync(new GetOwnShipRequest(), new Metadata { { AddinHostServices.TokenMetadataKey, "nope" } }, cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.Unauthenticated, wrong.StatusCode);
    }

    [Fact]
    public async Task A_service_that_was_not_granted_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var endpoint = await StartAsync(new FakeOwnShip(), ["host.view.v1"], ct);

        var ex = await Assert.ThrowsAsync<RpcException>(
            () => new OwnShip.OwnShipClient(Channel(endpoint)).GetAsync(new GetOwnShipRequest(), Token(endpoint), cancellationToken: ct).ResponseAsync);

        Assert.Equal(StatusCode.PermissionDenied, ex.StatusCode);
    }

    [Fact]
    public async Task A_service_the_host_does_not_serve_is_unimplemented()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new AddinHostServiceCatalog("s100", []);
        await using var endpoint = await AddinHostServicesEndpoint.StartAsync(
            catalog, Manifest([AddinHostServices.OwnShipV1]), _temp.FullName, NullLoggerFactory.Instance, ct);

        var ex = await Assert.ThrowsAsync<RpcException>(
            () => new OwnShip.OwnShipClient(Channel(endpoint)).GetAsync(new GetOwnShipRequest(), Token(endpoint), cancellationToken: ct).ResponseAsync);

        Assert.Equal(StatusCode.Unimplemented, ex.StatusCode);
    }

    [Fact]
    public async Task Own_ship_reports_the_fix_and_the_vessel()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = new FakeOwnShip
        {
            Value = new HostOwnShip
            {
                Fix = new HostOwnShipFix
                {
                    Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000),
                    Latitude = 47.6,
                    Longitude = -122.4,
                    CourseOverGround = Angle.FromDegrees(90),
                    SpeedOverGround = Speed.FromKnots(6),
                    Kind = DynamicSourceKind.Simulated,
                    SourceName = "Simulator",
                },
                Vessel = new HostOwnShipVessel { Length = Length.FromMetres(50), Beam = Length.FromMetres(10) },
            },
        };
        await using var endpoint = await StartAsync(source, [AddinHostServices.OwnShipV1], ct);

        var state = await new OwnShip.OwnShipClient(Channel(endpoint)).GetAsync(new GetOwnShipRequest(), Token(endpoint), cancellationToken: ct);

        Assert.Equal(47.6, state.Fix.Latitude);
        Assert.Equal(-122.4, state.Fix.Longitude);
        Assert.Equal(90, state.Fix.CourseOverGroundDeg);
        Assert.Equal(6, state.Fix.SpeedOverGroundKnots, 9);
        Assert.False(state.Fix.HasHeadingDeg);
        Assert.Equal(OwnShipFixMode.Simulated, state.Fix.Mode);
        Assert.Equal("Simulator", state.Fix.SourceName);
        Assert.Equal(1_800_000_000_000, state.Fix.TimestampUnixMs);
        Assert.Equal(50, state.Vessel.LengthMetres);
        Assert.False(state.Vessel.HasDraughtMetres);
        Assert.False(state.FixWithheld);
    }

    [Fact]
    public async Task A_position_addin_does_not_get_its_own_fixes_back()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = new FakeOwnShip
        {
            Value = new HostOwnShip
            {
                Fix = new HostOwnShipFix { Timestamp = DateTimeOffset.UnixEpoch, Latitude = 1, Longitude = 2, Kind = DynamicSourceKind.Live, SourceAddinId = "ACME.ALARM" },
            },
        };
        await using var endpoint = await StartAsync(source, [AddinHostServices.OwnShipV1], ct);

        var state = await new OwnShip.OwnShipClient(Channel(endpoint)).GetAsync(new GetOwnShipRequest(), Token(endpoint), cancellationToken: ct);

        Assert.Null(state.Fix);
        Assert.True(state.FixWithheld);
    }

    [Fact]
    public async Task Watch_sends_the_current_state_then_each_change()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = new FakeOwnShip();
        await using var endpoint = await StartAsync(source, [AddinHostServices.OwnShipV1], ct);

        using var call = new OwnShip.OwnShipClient(Channel(endpoint)).Watch(
            new WatchOwnShipRequest { MinIntervalMs = 1 }, Token(endpoint), cancellationToken: ct);

        Assert.True(await call.ResponseStream.MoveNext(ct));
        Assert.Null(call.ResponseStream.Current.Fix);

        source.Set(new HostOwnShip { Fix = new HostOwnShipFix { Timestamp = DateTimeOffset.UnixEpoch, Latitude = 10, Longitude = 20, Kind = DynamicSourceKind.Replayed } });

        Assert.True(await call.ResponseStream.MoveNext(ct));
        var fix = Assert.IsType<OwnShipFix>(call.ResponseStream.Current.Fix);
        Assert.Equal((10, OwnShipFixMode.Replayed), (fix.Latitude, fix.Mode));
    }

    [Fact]
    public async Task Each_launch_gets_a_private_folder_that_goes_when_it_stops()
    {
        var ct = TestContext.Current.CancellationToken;
        var endpoint = await StartAsync(new FakeOwnShip(), [AddinHostServices.OwnShipV1], ct);
        var directory = Path.GetDirectoryName(endpoint.SocketPath) ?? string.Empty;

        Assert.True(File.Exists(endpoint.SocketPath) || Directory.Exists(directory));
        Assert.Equal(64, endpoint.Token.Length);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        }

        await endpoint.DisposeAsync();

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task A_local_addin_that_declares_host_services_gets_the_socket_and_token()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell script to inspect the child's environment.");
        var ct = TestContext.Current.CancellationToken;
        var dumpFile = Path.Combine(_temp.FullName, "child-env.txt");
        var scriptPath = Path.Combine(_temp.FullName, "dump-env.sh");
        File.WriteAllText(scriptPath, $"""
            #!/bin/sh
            env > "{dumpFile}"
            if [ -S "$S100_ADDIN_HOST_UDS_PATH" ]; then echo "SOCKET=yes" >> "{dumpFile}"; fi
            exit 0
            """);

        var catalog = new AddinHostServiceCatalog("Test host", [AddinHostServiceDefinition.OwnShip(new FakeOwnShip())]);
        var manifest = new AddinManifestFile
        {
            Id = "env.probe",
            Version = "1.0.0",
            Executable = "/bin/sh",
            Arguments = [scriptPath],
            Capabilities = [AddinCapabilities.AisProviderV1],
            HostServices = [AddinHostServices.OwnShipV1],
        };

        await using (var host = new OutOfProcAddinHost(manifest, new OutOfProcAddinOptions { HostServices = catalog, SocketDirectory = _temp.FullName }))
        {
            // The script exits before READY; only its environment matters.
            await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(ct));
        }

        var dumped = File.ReadAllText(dumpFile);
        Assert.Contains($"{AddinHostServices.UnixSocketEnvironmentVariable}=", dumped, StringComparison.Ordinal);
        Assert.Contains($"{AddinHostServices.TokenEnvironmentVariable}=", dumped, StringComparison.Ordinal);
        Assert.Contains("SOCKET=yes", dumped, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_temp.FullName, "s100-h-*"));

        // Without a declared service, or without services in the host, there's no second socket.
        foreach (var (services, options) in new (IReadOnlyList<string>, OutOfProcAddinOptions)[]
        {
            ([], new OutOfProcAddinOptions { HostServices = catalog }),
            ([AddinHostServices.OwnShipV1], new OutOfProcAddinOptions()),
        })
        {
            File.Delete(dumpFile);
            await using var host = new OutOfProcAddinHost(new AddinManifestFile
            {
                Id = manifest.Id,
                Version = manifest.Version,
                Executable = manifest.Executable,
                Arguments = manifest.Arguments,
                Capabilities = manifest.Capabilities,
                HostServices = services,
            }, options);
            await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(ct));
            Assert.DoesNotContain(AddinHostServices.UnixSocketEnvironmentVariable, File.ReadAllText(dumpFile), StringComparison.Ordinal);
        }
    }

    private AddinManifestFile LoadManifest(string json)
    {
        var path = Path.Combine(_temp.FullName, $"addin-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return AddinManifestFile.Load(path);
    }

    private AddinManifestFile Manifest(IReadOnlyList<string> hostServices) => new()
    {
        Id = "acme.alarm",
        Version = "1.0.0",
        Executable = "dotnet",
        Capabilities = [AddinCapabilities.AisProviderV1],
        HostServices = hostServices,
        ManifestDirectory = _temp.FullName,
        ManifestPath = Path.Combine(_temp.FullName, "addin.json"),
    };

    private static AddinManifest Runtime(IReadOnlyList<string> hostServices)
    {
        var manifest = new AddinManifest
        {
            Id = "acme.alarm",
            Version = "1.0.0",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Capabilities.Add(AddinCapabilities.AisProviderV1);
        manifest.HostServices.AddRange(hostServices);
        return manifest;
    }

    private Task<AddinHostServicesEndpoint> StartAsync(FakeOwnShip source, IReadOnlyList<string> declared, CancellationToken ct) =>
        AddinHostServicesEndpoint.StartAsync(
            new AddinHostServiceCatalog("Test host", [AddinHostServiceDefinition.OwnShip(source)]),
            Manifest(declared),
            _temp.FullName,
            NullLoggerFactory.Instance,
            ct);

    private static Grpc.Net.Client.GrpcChannel Channel(AddinHostServicesEndpoint endpoint) =>
        AddinChannelFactory.CreateUnixSocketChannel(endpoint.SocketPath);

    private static Metadata Token(AddinHostServicesEndpoint endpoint) =>
        new() { { AddinHostServices.TokenMetadataKey, endpoint.Token } };

    private sealed class FakeOwnShip : IHostOwnShipSource
    {
        public HostOwnShip Value { get; set; } = HostOwnShip.None;

        public event EventHandler? Changed;

        public HostOwnShip Read() => Value;

        public void Set(HostOwnShip value)
        {
            Value = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
