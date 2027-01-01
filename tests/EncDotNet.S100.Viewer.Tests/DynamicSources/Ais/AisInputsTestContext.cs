using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>AIS inputs over a temporary folder, with their own environment, secret store and AIS layer.</summary>
internal sealed class AisInputsTestContext : IAsyncDisposable, IAisInputsShell
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("s100-ais-inputs-");
    private readonly List<IAsyncDisposable> _owned = [];
    private AisInputService? _service;

    public AisInputsTestContext()
    {
        Paths = new ViewerDataPaths(baseDirectory: _directory.FullName);
        Settings = new ViewerSettings { SettingsFilePath = Paths.SettingsFilePath };
        Session = new AisLayerSession(new VesselTrafficState(new ViewerSettings
        {
            SettingsFilePath = Path.Combine(_directory.FullName, "traffic.json"),
        }));
    }

    public ViewerDataPaths Paths { get; }

    public ViewerSettings Settings { get; private set; }

    public AisProviderRegistry Registry { get; } = new();

    public AisLayerSession Session { get; }

    public ISecretStore Secrets { get; set; } = new InMemorySecretStore();

    public Dictionary<string, string> Environment { get; } = [];

    public CollectionLibrary? Library { get; set; }

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public OutOfProcAddinOptions AddinOptions { get; set; } = OutOfProcAddinOptions.Default;

    public AisInputService Service => _service ??= new AisInputService(
        Paths, Settings, Registry, Session, Secrets, Library, Time,
        environment: name => Environment.GetValueOrDefault(name), addinOptions: AddinOptions);

    /// <summary>What was asked of the window.</summary>
    public List<string> Asked { get; } = [];

    public AisInputDialogViewModel? Dialog { get; private set; }

    public DiscoveredAddin? ReviewedAddin { get; private set; }

    public Action<AddinTrustDecision>? ReviewCallback { get; private set; }

    public bool HasOwnShip { get; set; } = true;

    public string SettingsText => File.ReadAllText(Paths.SettingsFilePath);

    /// <summary>Starts the inputs with the settings as they are.</summary>
    public AisInputService Start()
    {
        Service.Start();
        return Service;
    }

    /// <summary>Ends the inputs and starts them again from what's on disk.</summary>
    public async Task<AisInputService> RestartAsync()
    {
        if (_service is not null)
        {
            await _service.DisposeAsync();
            _service = null;
        }

        Settings = ViewerSettings.Load(Paths.SettingsFilePath);
        return Start();
    }

    /// <summary>Puts AIS targets on the map, as loading the feed does.</summary>
    public AggregatedAisFeatureSource LoadLayer()
    {
        var layer = new AggregatedAisFeatureSource("ais", timeProvider: Time, deferSubscription: true);
        _owned.Add(layer);
        Registry.AttachAggregate(layer);
        Session.Attach(layer);
        layer.Start();
        return layer;
    }

    /// <summary>What the Help links asked the browser to open.</summary>
    public RecordingUrls Urls { get; } = new();

    /// <summary>The list, whose changes are applied at once.</summary>
    public AisInputsViewModel CreateList(Func<Uri, CancellationToken, Task<AisEndpointProbeResult>>? probe = null) =>
        new(Service, this, action => Avalonia.Threading.Dispatcher.UIThread.Invoke(action), Urls, Time, probe: probe);

    public static AisInputSettings Receiver(string id, string? name = null, bool on = false, string? address = null) =>
        new() { Id = id, Kind = AisInputKind.Receiver, Name = name ?? id, IsOn = on, Address = address ?? FreeUdpPort() };

    private static string FreeUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        return string.Create(CultureInfo.InvariantCulture, $"udp:{((IPEndPoint)socket.Client.LocalEndPoint!).Port}");
    }

    public static AisInputSettings Remote(string id, string address, bool on = true, Dictionary<string, string>? options = null) =>
        new() { Id = id, Kind = AisInputKind.Remote, Name = id, IsOn = on, Address = address, Options = options };

    public void SetInputs(params AisInputSettings[] inputs) => Settings.AisOverlay = new AisOverlaySettings { Inputs = [.. inputs] };

    /// <summary>Puts an add-in in the add-ins folder.</summary>
    public void AddAddin(
        string id,
        string executable,
        string[] arguments,
        bool allow = false,
        string? optionsJson = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Paths.AddinsDirectory, id));
        var optionsSegment = string.IsNullOrWhiteSpace(optionsJson) ? string.Empty : $",\n  \"options\": {optionsJson}";
        File.WriteAllText(
            Path.Combine(folder.FullName, "addin.json"),
            $$"""
            {
              "id": "{{id}}",
              "version": "1.0.0",
              "publisher": "Test Publisher",
              "displayName": "{{id}} from disk",
              "executable": "{{executable}}",
              "arguments": [{{string.Join(", ", arguments.Select(a => "\"" + a.Replace("\\", "\\\\", StringComparison.Ordinal) + "\""))}}],
              "capabilities": ["{{AddinCapabilities.AisProviderV1}}"]{{optionsSegment}}
            }
            """);

        if (allow)
        {
            var manifest = AddinManifestFile.Load(Path.Combine(folder.FullName, "addin.json"));
            var hash = AddinFingerprint.Compute(manifest);
            new JsonAddinTrustStore(Paths.AddinTrustFilePath).Save(new AddinTrustRecord
            {
                Id = manifest.Id,
                ManifestPath = manifest.ManifestPath!,
                Executable = manifest.ResolveExecutablePath(),
                ContentHash = hash,
                Version = manifest.Version,
                Capabilities = manifest.Capabilities,
                Decision = AddinTrustDecision.Allowed,
                DecidedAt = Time.GetUtcNow(),
            });
        }
    }

    public void AddSampleAddin(bool allow = false) => AddAddin(
        "sample.ais.simulator",
        "dotnet",
        [SampleDll],
        allow: allow,
        optionsJson: """
            [
              { "name": "IntervalMs", "label": "Update interval (ms)", "kind": "integer", "defaultValue": "200" },
              { "name": "ApiToken", "label": "Optional token", "kind": "secret" }
            ]
            """);

    /// <summary>A manifest with an optional number, a choice and a required password.</summary>
    public static AddinManifest Manifest(string name = "Coastal relay") => new()
    {
        Id = "relay",
        DisplayName = name,
        Version = "1.0",
        Options =
        {
            new OptionFieldSchema { Name = "Baud", Label = "Baud rate", Kind = OptionKind.Integer },
            new OptionFieldSchema { Name = "Password", Label = "Station password", Kind = OptionKind.Secret, Required = true, EnvironmentVariable = "HOME" },
        },
        DefaultOptions = { ["Baud"] = "9600" },
    };

    private static string SampleDll
    {
        get
        {
            var project = Path.GetDirectoryName(LibraryTestContext.RepoFile("tools", "EncDotNet.S100.Addins.Ais.Sample", "EncDotNet.S100.Addins.Ais.Sample.csproj"));
            var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Release" : "Debug";
            return Path.Combine(project!, "bin", configuration, "net10.0", "EncDotNet.S100.Addins.Ais.Sample.dll");
        }
    }

    /// <summary>Runs the sample as a remote endpoint on a free port.</summary>
    public async Task<string> StartRemoteSampleAsync(CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var process = Process.Start(new ProcessStartInfo("dotnet")
        {
            ArgumentList = { SampleDll, "--port", port.ToString(CultureInfo.InvariantCulture) },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        Assert.NotNull(process);
        _owned.Add(new SampleProcess(process));
        process.BeginErrorReadLine();
        var address = $"http://localhost:{port}";
        Assert.Equal("READY " + address, await process.StandardOutput.ReadLineAsync(cancellationToken));
        return address;
    }

    /// <summary>Waits until an input is as expected, reading it as the service's own timer does.</summary>
    public async Task<AisInput> WaitForAsync(string id, Func<AisInput, bool> expected, CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            Service.Refresh();
            var input = Service.Inputs.Single(i => i.Id == id);
            if (expected(input))
            {
                return input;
            }

            Assert.True(
                deadline.Elapsed < TimeSpan.FromSeconds(30),
                $"{id} is {input.State} ({input.Status.Connection.Error})");
            await Task.Delay(50, cancellationToken);
        }
    }

    /// <summary>
    /// Waits until the layer shows a vessel. An input is receiving from its first
    /// message, which may be a vessel's static data, before any position.
    /// </summary>
    public static async Task<IReadOnlyList<DynamicFeature>> WaitForFeaturesAsync(AggregatedAisFeatureSource layer, CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var features = layer.CurrentFeatures;
            if (features.Count > 0)
            {
                return features;
            }

            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(30), "The layer showed no vessel within 30 seconds.");
            await Task.Delay(50, cancellationToken);
        }
    }

    void IAisInputsShell.Show(AisInputDialogViewModel dialog)
    {
        Dialog = dialog;
        dialog.Closed += (_, _) => Dialog = null;
    }

    void IAisInputsShell.ShowAddinReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided)
    {
        ReviewedAddin = addin;
        ReviewCallback = onDecided;
        Asked.Add("review " + addin.Id);
    }

    void IAisInputsShell.ConfirmRemove(string name, Action remove)
    {
        Asked.Add("remove " + name);
        remove();
    }

    void IAisInputsShell.ShowLogs() => Asked.Add("logs");

    void IAisInputsShell.ZoomToOwnShip() => Asked.Add("zoom");

    void IAisInputsShell.OpenFolder(string path) => Asked.Add("folder " + path);

    public async ValueTask DisposeAsync()
    {
        if (_service is not null)
        {
            await _service.DisposeAsync();
        }

        foreach (var owned in _owned)
        {
            await owned.DisposeAsync();
        }

        Session.Dispose();
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (IOException)
        {
            // Left for the system to clean up.
        }
    }

    private sealed class SampleProcess(Process process) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // It exits when its input ends.
            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            process.Dispose();
        }
    }
}
