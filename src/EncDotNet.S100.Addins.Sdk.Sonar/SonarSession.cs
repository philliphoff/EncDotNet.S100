using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>A subscription's state, shared by the provider and the writer.</summary>
internal sealed class SonarSession<TOptions> : ISonarSession<TOptions>
    where TOptions : class
{
    private volatile bool _statusSet;

    public SonarSession(TOptions options, SonarSubscribeRequest request, AddinStreamOptions streamOptions)
    {
        Options = options;
        Raw = request;
        Queue = new AddinEventQueue<SonarPing, SonarStreamStatusProto>(streamOptions);

        // The host tells a quiet sonar from an add-in that doesn't answer by this first status.
        Queue.SetStatus(SonarMapping.ToProto(SonarProviderState.Connecting, null));
    }

    public TOptions Options { get; }

    public SonarSubscribeRequest Raw { get; }

    public AddinEventQueue<SonarPing, SonarStreamStatusProto> Queue { get; }

    public bool StatusSet => _statusSet;

    public void ReportPing(SonarPing ping)
    {
        SonarMapping.Validate(ping);
        Queue.Report(ping);
    }

    public async ValueTask ReportPingAsync(SonarPing ping, CancellationToken cancellationToken = default)
    {
        SonarMapping.Validate(ping);
        await Queue.ReportAsync(ping, cancellationToken).ConfigureAwait(false);
    }

    public void SetStatus(SonarProviderState state, string? message = null)
    {
        _statusSet = true;
        Queue.SetStatus(SonarMapping.ToProto(state, message));
    }
}
