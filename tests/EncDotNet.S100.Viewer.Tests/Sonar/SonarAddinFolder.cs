using System.Runtime.CompilerServices;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Services.Sonar;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>An add-ins folder for a <see cref="SonarRig"/>, whose user answers each review with <see cref="Answer"/>. No add-in is started.</summary>
internal sealed class SonarAddinFolder : IAddinReviewShell, IDisposable
{
    private readonly SonarRig _rig;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("sonar-addins-");
    private SonarAddins? _sonars;

    public SonarAddinFolder(SonarRig rig)
    {
        _rig = rig;
        Manager = new AddinHostManager([_folder.FullName], new InMemoryAddinTrustStore());
    }

    public AddinHostManager Manager { get; }

    public bool Answer { get; set; } = true;

    public List<string> Opened { get; } = [];

    /// <summary>Puts an add-in with an optional length and a required key in the folder.</summary>
    public void Install(string id = "acme.sonar", string capability = "sonar.provider.v1")
    {
        var folder = _folder.CreateSubdirectory(id);
        File.WriteAllText(Path.Combine(folder.FullName, "addin.json"), $$"""
            {
              "id": "{{id}}", "version": "1.0.0", "displayName": "Acme bow sonar",
              "executable": "dotnet", "arguments": ["acme.dll"], "capabilities": ["{{capability}}"],
              "options": [
                { "name": "Range", "label": "Range", "kind": "integer", "defaultValue": "100" },
                { "name": "Key", "label": "Key", "kind": "secret", "required": true }
              ]
            }
            """);
    }

    public void Uninstall(string id = "acme.sonar") => _folder.CreateSubdirectory(id).Delete(recursive: true);

    public SonarAddins Open(ISecretStore secrets) =>
        _sonars ??= new SonarAddins(_rig.State, Manager, secrets, _folder.FullName, static a => a(), TimeProvider.System, NullLoggerFactory.Instance);

    /// <summary>
    /// Opens an input as the app does, with its checks, but gives a source that
    /// only waits. Reading the real one starts the add-in's program, and Windows
    /// won't delete the folder of a program that's running.
    /// </summary>
    public static ISonarSource OpenIdle(SonarAddins addins, SonarInput input) => new IdleSource(addins.Open(input).Metadata);

    public void ShowReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null)
    {
        if (Answer)
            Manager.Allow(addin.Id);
        else
            _ = Manager.DenyAsync(addin.Id);
    }

    public void OpenFolder(string path) => Opened.Add(path);

    public void Dispose()
    {
        _sonars?.Dispose();
        _folder.Delete(recursive: true);
    }

    private sealed class IdleSource(SonarSourceMetadata metadata) : ISonarSource, ISonarSubscription
    {
        public SonarSourceMetadata Metadata => metadata;

        public SonarSourceStatus Status { get; } = new(SonarConnectionState.Connecting);

        public event EventHandler? StatusChanged { add { } remove { } }

        public ISonarSubscription Subscribe() => this;

        public async IAsyncEnumerable<DecodedSonarPing> ReadPingsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }
    }
}
