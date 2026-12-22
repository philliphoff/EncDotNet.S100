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

    // The request the provider last read, from Request or a wait, so a wait
    // returns a change that came while the provider wasn't waiting.
    private PositionRequest _seen;
    private TaskCompletionSource<PositionRequest> _requestChanged = NewSignal();
    private volatile bool _statusSet;

    public PositionSession(TOptions options, PositionSubscribeCommand subscribe, AddinStreamOptions streamOptions, PositionLatestFix latest)
    {
        Options = options;
        Raw = subscribe;
        _latest = latest;
        _request = PositionMapping.FromProto(subscribe.DesiredAccuracy, subscribe.HasMinUpdateIntervalMs ? subscribe.MinUpdateIntervalMs : null, subscribe.HasMinDistanceMetres ? subscribe.MinDistanceMetres : null);
        _seen = _request;
        Queue = new AddinEventQueue<PositionItem, PositionStreamStatusProto>(streamOptions);
    }

    public TOptions Options { get; }

    public PositionSubscribeCommand Raw { get; }

    public PositionRequest Request
    {
        get
        {
            lock (_gate)
            {
                _seen = _request;
                return _request;
            }
        }
    }

    public AddinEventQueue<PositionItem, PositionStreamStatusProto> Queue { get; }

    public bool StatusSet => _statusSet;

    public async Task<PositionRequest> WaitForRequestChangeAsync(CancellationToken cancellationToken)
    {
        Task<PositionRequest> changed;
        lock (_gate)
        {
            if (!ReferenceEquals(_request, _seen))
            {
                _seen = _request;
                return _request;
            }

            changed = _requestChanged.Task;
        }

        await changed.WaitAsync(cancellationToken).ConfigureAwait(false);

        // Another change may have come since; return the latest.
        return Request;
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
