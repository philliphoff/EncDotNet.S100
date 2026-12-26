using System.Threading.Channels;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Fleet;

/// <summary>The <see cref="IFleetSession{TOptions}"/> of one call.</summary>
internal sealed class FleetSession<TOptions> : IFleetSession<TOptions>
    where TOptions : class
{
    private readonly Channel<string?> _refreshes = Channel.CreateUnbounded<string?>(new UnboundedChannelOptions { SingleWriter = true });
    private Action<string?>? _onRefreshRequested;

    public FleetSession(TOptions options, FleetSubscribeRequest raw, AddinStreamOptions streamOptions)
    {
        Options = options;
        Raw = raw;
        Queue = new AddinEventQueue<FleetServerEvent, FleetStreamStatusProto>(streamOptions);

        // The first message always carries a status so the host knows the provider answered.
        Queue.SetStatus(FleetMapping.ToProto(FleetProviderState.Connecting, null, null));
    }

    public TOptions Options { get; }

    public FleetSubscribeRequest Raw { get; }

    public AddinEventQueue<FleetServerEvent, FleetStreamStatusProto> Queue { get; }

    public event EventHandler<FleetRefreshRequestedEventArgs>? RefreshRequested;

    public Task<string?> WaitForRefreshAsync(CancellationToken cancellationToken = default) =>
        _refreshes.Reader.ReadAsync(cancellationToken).AsTask();

    public async ValueTask PublishSnapshotAsync(
        IReadOnlyList<FleetDefinition> fleets,
        IReadOnlyList<FleetVoyageAssignment>? voyages = null,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        foreach (var fleet in fleets)
        {
            ArgumentNullException.ThrowIfNull(fleet, nameof(fleets));
            fleet.Validate();
        }

        if (voyages is not null)
        {
            foreach (var voyage in voyages)
            {
                ArgumentNullException.ThrowIfNull(voyage, nameof(voyages));
                voyage.Validate();
            }
        }

        var evt = FleetMapping.ToSnapshotEvent(fleets, voyages, syncedAt ?? DateTimeOffset.UtcNow);
        await Queue.ReportAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask PublishUpdateAsync(
        FleetDelta update,
        DateTimeOffset? syncedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        update.Validate();
        var evt = FleetMapping.ToUpdateEvent(update, syncedAt ?? DateTimeOffset.UtcNow);
        await Queue.ReportAsync(evt, cancellationToken).ConfigureAwait(false);
    }

    public void SetStatus(FleetProviderState state, string? message = null, DateTimeOffset? lastSyncedAt = null)
    {
        Queue.SetStatus(FleetMapping.ToProto(state, message, lastSyncedAt));
    }

    /// <summary>Sets the provider's virtual callback when the host sends a refresh command.</summary>
    public void OnRefreshRequested(Action<string?> handler) => _onRefreshRequested = handler;

    /// <summary>Applies one of the host's later commands.</summary>
    public void Apply(FleetClientCommand command)
    {
        if (command.CommandCase != FleetClientCommand.CommandOneofCase.Refresh)
        {
            return;
        }

        var reason = string.IsNullOrWhiteSpace(command.Refresh.Reason) ? null : command.Refresh.Reason;
        _refreshes.Writer.TryWrite(reason);
        RefreshRequested?.Invoke(this, new FleetRefreshRequestedEventArgs(reason));
        _onRefreshRequested?.Invoke(reason);
    }
}
