namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>
/// The latest fix of the subscriptions that are running, for <c>GetCurrentPosition</c>.
/// One for each provider type.
/// </summary>
internal sealed class PositionLatestFix<TProvider> : PositionLatestFix
{
}

internal class PositionLatestFix
{
    private readonly Lock _gate = new();
    private int _running;
    private PositionFix? _latest;

    /// <summary>The latest fix, while a subscription runs.</summary>
    public PositionFix? Current
    {
        get
        {
            lock (_gate)
            {
                return _running > 0 ? _latest : null;
            }
        }
    }

    public void Update(PositionFix fix)
    {
        if (fix.Quality == PositionFixQuality.NoFix)
        {
            return;
        }

        lock (_gate)
        {
            if (_latest is null || fix.Timestamp >= _latest.Timestamp)
            {
                _latest = fix;
            }
        }
    }

    public IDisposable Running()
    {
        lock (_gate)
        {
            _running++;
        }

        return new Release(this);
    }

    private sealed class Release(PositionLatestFix owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0)
            {
                return;
            }

            lock (owner._gate)
            {
                if (--owner._running == 0)
                {
                    owner._latest = null;
                }
            }
        }
    }
}
