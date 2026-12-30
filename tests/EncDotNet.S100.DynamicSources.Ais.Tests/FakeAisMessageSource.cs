using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

/// <summary>
/// In-memory <see cref="IAisMessageSource"/> for tests — drives the
/// dynamic source through scripted scenarios without any wire format.
/// </summary>
internal sealed class FakeAisMessageSource : IAisMessageSource
{
    public AisSourceMetadata Metadata { get; } = new()
    {
        Kind = DynamicSourceKind.Live,
        DisplayName = "Fake AIS source",
        Description = "Test fake.",
    };

    public bool SupportsAreaUpdate { get; set; } = true;

    public bool SupportsMmsiUpdate { get; set; } = true;

    public List<FakeAisSubscription> Subscriptions { get; } = new();

    public IAisSubscription Subscribe(AisSubscriptionRequest request)
    {
        var sub = new FakeAisSubscription(request)
        {
            SupportsAreaUpdate = SupportsAreaUpdate,
            SupportsMmsiUpdate = SupportsMmsiUpdate,
        };
        Subscriptions.Add(sub);
        return sub;
    }
}

internal sealed class FakeAisSubscription : IAisSubscription
{
    private AisSubscriptionRequest _active;

    public FakeAisSubscription(AisSubscriptionRequest request)
    {
        _active = request;
    }

    public AisSubscriptionRequest ActiveRequest => _active;

    public bool Disposed { get; private set; }

    public bool SupportsAreaUpdate { get; set; } = true;

    public bool SupportsMmsiUpdate { get; set; } = true;

    public List<IReadOnlyList<BoundingBox>?> AreaUpdates { get; } = new();

    public List<IReadOnlyCollection<uint>?> MmsiUpdates { get; } = new();

    public AisConnectionStatus ConnectionStatus { get; private set; } = AisConnectionStatus.Connected;

    public event EventHandler? ConnectionStatusChanged;

    public void SetConnectionStatus(AisConnectionStatus status)
    {
        ConnectionStatus = status;
        ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<AisPositionReport>? PositionReportReceived;
    public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
    public event EventHandler<AisTargetLost>? TargetLost;

    /// <summary>Whether <see cref="Start"/> has been called.</summary>
    public bool Started { get; private set; }

    /// <summary>Whether a position-report handler was attached when <see cref="Start"/> was called.</summary>
    public bool HadPositionHandlerAtStart { get; private set; }

    public void Start()
    {
        Started = true;
        HadPositionHandlerAtStart = PositionReportReceived is not null;
    }

    public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
    {
        if (!SupportsAreaUpdate) return false;
        AreaUpdates.Add(areas);
        _active = _active with { Areas = areas };
        return true;
    }

    public bool TryUpdateMmsis(IReadOnlyCollection<uint>? mmsis)
    {
        if (!SupportsMmsiUpdate) return false;
        var copy = mmsis is null ? null : mmsis.ToArray();
        MmsiUpdates.Add(copy);
        _active = _active with { Mmsis = copy };
        return true;
    }

    public void EmitPosition(AisPositionReport report)
        => PositionReportReceived?.Invoke(this, report);

    public void EmitStatic(AisStaticVoyageData data)
        => StaticVoyageDataReceived?.Invoke(this, data);

    public void EmitTargetLost(AisTargetLost lost)
        => TargetLost?.Invoke(this, lost);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
