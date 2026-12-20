using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk;

internal sealed class AddinEnvironment : IAddinEnvironment
{
    private readonly Lazy<string> _dataDirectory;

    public AddinEnvironment(string addinId, AddinTransport transport, Func<string, string?> environment)
    {
        AddinId = addinId;
        Transport = transport;
        _dataDirectory = new Lazy<string>(() =>
        {
            var directory = environment(AddinCapabilities.DataDirectoryEnvironmentVariable) is { Length: > 0 } fromHost
                ? fromHost
                : Path.Combine(Path.GetTempPath(), "s100-addins", addinId);
            Directory.CreateDirectory(directory);
            return directory;
        });
    }

    public string AddinId { get; }

    public AddinTransport Transport { get; }

    public string DataDirectory => _dataDirectory.Value;
}
