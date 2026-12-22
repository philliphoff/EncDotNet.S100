using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>A subscription's state, shared by the provider, the command reader and the writer.</summary>
internal sealed class AisSession<TOptions> : IAisSession<TOptions>
    where TOptions : class
{
    private readonly Lock _gate = new();
    private AisFilter _filter;

    // The filter the provider last read, from Filter or a wait, so a wait
    // returns a change that came while the provider wasn't waiting.
    private AisFilter _seen;
    private TaskCompletionSource<AisFilter> _filterChanged = NewSignal();
    private volatile bool _statusSet;

    public AisSession(TOptions options, AisSubscribeCommand subscribe, AddinStreamOptions streamOptions)
    {
        Options = options;
        Raw = subscribe;
        Subscription = new AisSubscription
        {
            IncludePositions = subscribe.IncludePositions,
            IncludeStaticData = subscribe.IncludeStatic,
        };
        _filter = new AisFilter(AisMapping.AreasOf(subscribe.Areas, subscribe.Area), subscribe.Mmsis);
        _seen = _filter;
        Queue = new AddinEventQueue<AisReport, AisStreamStatusProto>(streamOptions);
    }

    public TOptions Options { get; }

    public AisSubscription Subscription { get; }

    public AisSubscribeCommand Raw { get; }

    public AisFilter Filter
    {
        get
        {
            lock (_gate)
            {
                _seen = _filter;
                return _filter;
            }
        }
    }

    private AisFilter Current => Volatile.Read(ref _filter);

    public AddinEventQueue<AisReport, AisStreamStatusProto> Queue { get; }

    /// <summary>Whether the provider has set a status; until it has, the writer sends Streaming with the first reports.</summary>
    public bool StatusSet => _statusSet;

    public async Task<AisFilter> WaitForFilterChangeAsync(CancellationToken cancellationToken)
    {
        Task<AisFilter> changed;
        lock (_gate)
        {
            if (!ReferenceEquals(_filter, _seen))
            {
                _seen = _filter;
                return _filter;
            }

            changed = _filterChanged.Task;
        }

        await changed.WaitAsync(cancellationToken).ConfigureAwait(false);

        // Another change may have come since; return the latest.
        return Filter;
    }

    public void Report(AisReport report)
    {
        if (Wants(report))
        {
            Queue.Report(report);
        }
    }

    public async ValueTask ReportAsync(AisReport report, CancellationToken cancellationToken = default)
    {
        if (Wants(report))
        {
            await Queue.ReportAsync(report, cancellationToken).ConfigureAwait(false);
        }
    }

    public void SetStatus(AisProviderState state, string? message = null)
    {
        _statusSet = true;
        Queue.SetStatus(AisMapping.ToProto(state, message));
    }

    /// <summary>Applies one of the host's later commands.</summary>
    public void Apply(AisClientCommand command)
    {
        var current = Current;
        var next = command.CommandCase switch
        {
            AisClientCommand.CommandOneofCase.UpdateArea =>
                new AisFilter(AisMapping.AreasOf(command.UpdateArea.Areas, command.UpdateArea.Area), current.Mmsis),
            AisClientCommand.CommandOneofCase.UpdateMmsis => new AisFilter(current.Areas, command.UpdateMmsis.Mmsis),
            _ => null,
        };
        if (next is null)
        {
            return;
        }

        TaskCompletionSource<AisFilter> changed;
        lock (_gate)
        {
            Volatile.Write(ref _filter, next);
            changed = _filterChanged;
            _filterChanged = NewSignal();
        }

        changed.TrySetResult(next);
    }

    private bool Wants(AisReport report)
    {
        AisMapping.Validate(report);
        return report switch
        {
            AisPositionReport when !Subscription.IncludePositions => false,
            AisStaticData when !Subscription.IncludeStaticData => false,
            _ => Current.Accepts(report),
        };
    }

    private static TaskCompletionSource<AisFilter> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
