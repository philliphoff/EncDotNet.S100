using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>Something a position provider reports: a fix or a heading.</summary>
internal readonly record struct PositionItem(PositionFix? Fix, HeadingReading? Heading);

/// <summary>A subscription's state, shared by the provider, the command reader and the writer.</summary>
internal sealed class PositionSession<TOptions> : IPositionSession<TOptions>
    where TOptions : class
{
    private readonly Lock _gate = new();
    private readonly PositionLatestFix _latest;
    private PositionRequest _request;
    private TaskCompletionSource<PositionRequest> _requestChanged = NewSignal();
    private volatile bool _statusSet;

    public PositionSession(TOptions options, PositionSubscribeCommand subscribe, AddinStreamOptions streamOptions, PositionLatestFix latest)
    {
        Options = options;
        Raw = subscribe;
        _latest = latest;
        _request = PositionMapping.FromProto(subscribe.DesiredAccuracy, subscribe.HasMinUpdateIntervalMs ? subscribe.MinUpdateIntervalMs : null, subscribe.HasMinDistanceMetres ? subscribe.MinDistanceMetres : null);
        Queue = new AddinEventQueue<PositionItem, PositionStreamStatusProto>(streamOptions);
    }

    public TOptions Options { get; }

    public PositionSubscribeCommand Raw { get; }

    public PositionRequest Request => Volatile.Read(ref _request);

    public AddinEventQueue<PositionItem, PositionStreamStatusProto> Queue { get; }

    public bool StatusSet => _statusSet;

    public Task<PositionRequest> WaitForRequestChangeAsync(CancellationToken cancellationToken)
    {
        Task<PositionRequest> changed;
        lock (_gate)
        {
            changed = _requestChanged.Task;
        }

        return changed.WaitAsync(cancellationToken);
    }

    public void ReportFix(PositionFix fix)
    {
        PositionMapping.Validate(fix);
        _latest.Update(fix);
        Queue.Report(new PositionItem(fix, null));
    }

    public async ValueTask ReportFixAsync(PositionFix fix, CancellationToken cancellationToken = default)
    {
        PositionMapping.Validate(fix);
        _latest.Update(fix);
        await Queue.ReportAsync(new PositionItem(fix, null), cancellationToken).ConfigureAwait(false);
    }

    public void ReportHeading(HeadingReading heading)
    {
        PositionMapping.Validate(heading);
        Queue.Report(new PositionItem(null, heading));
    }

    public async ValueTask ReportHeadingAsync(HeadingReading heading, CancellationToken cancellationToken = default)
    {
        PositionMapping.Validate(heading);
        await Queue.ReportAsync(new PositionItem(null, heading), cancellationToken).ConfigureAwait(false);
    }

    public void SetStatus(PositionProviderState state, string? message = null)
    {
        _statusSet = true;
        Queue.SetStatus(PositionMapping.ToProto(state, message));
    }

    /// <summary>Applies one of the host's later commands.</summary>
    public void Apply(PositionClientCommand command)
    {
        if (command.CommandCase != PositionClientCommand.CommandOneofCase.UpdateRequest)
        {
            return;
        }

        var update = command.UpdateRequest;
        var next = PositionMapping.FromProto(update.DesiredAccuracy, update.HasMinUpdateIntervalMs ? update.MinUpdateIntervalMs : null, update.HasMinDistanceMetres ? update.MinDistanceMetres : null);
        TaskCompletionSource<PositionRequest> changed;
        lock (_gate)
        {
            Volatile.Write(ref _request, next);
            changed = _requestChanged;
            _requestChanged = NewSignal();
        }

        changed.TrySetResult(next);
    }

    private static TaskCompletionSource<PositionRequest> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
