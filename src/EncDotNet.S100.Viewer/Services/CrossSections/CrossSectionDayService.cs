using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

/// <summary>The section over one day.</summary>
/// <param name="Section">The section.</param>
/// <param name="Day">The day (UTC).</param>
/// <param name="Period">Its water level and width.</param>
internal sealed record CrossSectionDay(CrossSection Section, (DateTime Start, DateTime End) Day, CrossSectionPeriod Period);

/// <summary>A search for a needed width past the day shown.</summary>
/// <param name="Time">The first time found, or <c>null</c>.</param>
/// <param name="Until">How far it looked.</param>
internal sealed record CrossSectionWidthSearch(DateTimeOffset? Time, DateTimeOffset Until);

/// <summary>
/// The water level and width of the <see cref="CrossSectionService"/>'s
/// section over the day shown, and the needed width's next time
/// (cross-section design note D11, D13), worked out off the UI thread. The
/// answers come from <see cref="CrossSection.EvaluatePeriod"/> and
/// <see cref="CrossSection.FindNextAtLeast"/>.
/// </summary>
/// <remarks>
/// It runs after the section itself and never holds it back: moving the time
/// within the day asks for nothing new. A new line, needed depth or day
/// cancels what's running. Everything public is used on the UI thread.
/// </remarks>
internal sealed class CrossSectionDayService : IDisposable
{
    /// <summary>The longest step over the day, and what an arrow key moves.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(10);

    /// <summary>How far past the day a needed width is looked for: a spring and neap cycle.</summary>
    public static readonly TimeSpan SearchSpan = TimeSpan.FromDays(15);

    private readonly CrossSectionService _service;
    private readonly MapTimes _times;
    private readonly Action<Action> _post;
    private readonly Work<DayKey, CrossSectionDay> _day;
    private readonly Work<SearchKey, CrossSectionWidthSearch> _search;
    private bool _disposed;

    public CrossSectionDayService(CrossSectionService service, MapTimes times, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(post);
        _service = service;
        _times = times;
        _post = post;
        _day = new(this, ComputeDay);
        _search = new(this, ComputeSearch);
        _service.Changed += OnSectionChanged;
    }

    /// <summary>
    /// The day for the section, needed depth and day shown now, or
    /// <c>null</c> while it's worked out or without a section.
    /// </summary>
    public CrossSectionDay? Current => _day.Result;

    /// <summary>Whether the day or a later time is being worked out.</summary>
    public bool IsBuilding => _day.IsRunning || _search.IsRunning;

    /// <summary>The width asked for, or <c>null</c>. It goes when the section is closed.</summary>
    public Length? NeededWidth { get; private set; }

    /// <summary>
    /// The search past the day shown, or <c>null</c> while it runs or when it
    /// isn't needed: the line is wide enough now, or will be later that day.
    /// </summary>
    public CrossSectionWidthSearch? Later => _search.Result;

    /// <summary>The active map's view time, which the curve marks at once, before the section follows.</summary>
    public DateTimeOffset Time => _times.CurrentOf(null);

    /// <summary>Raised when the day, the search or the needed width changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Sets or clears the needed width (D11).</summary>
    public void SetNeededWidth(Length? width)
    {
        if (width == NeededWidth || (width is not null && !_service.State.HasSection))
            return;
        NeededWidth = width;
        Update();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves the app's view time (D12), which leaves Live.</summary>
    public void SetTime(DateTimeOffset time)
    {
        if (time != Time || _times.ModeOf(null) == TimeMode.Live)
            _times.SetTime(null, time.UtcDateTime);
    }

    /// <summary>Returns to Live (D12).</summary>
    public void GoLive() => _times.GoLive(null);

    public void Dispose()
    {
        _disposed = true;
        _service.Changed -= OnSectionChanged;
        _day.Want(null);
        _search.Want(null);
    }

    private void OnSectionChanged(object? sender, EventArgs e)
    {
        if (!_service.State.HasSection)
            NeededWidth = null;
        Update();
    }

    private void Update()
    {
        var shown = _service.IsStale ? null : _service.Current;
        _day.Want(shown is null ? null : new DayKey(shown.Section, shown.Need.Needed, shown.Day));
        _search.Want(
            shown is not null && Current is { } day && NeededWidth is { } width
            && !(shown.Active.HasSurface && shown.Active.NavigableWidth >= width)
            && day.Period.NextAtLeast(shown.Active.Time, width) is null
                ? new SearchKey(shown.Section, day.Period.NeededDepth, day.Period.End, width)
                : null);
    }

    private static CrossSectionDay ComputeDay(DayKey key, CancellationToken token) => new(
        key.Section,
        key.Day,
        key.Section.EvaluatePeriod(new DateTimeOffset(key.Day.Start), new DateTimeOffset(key.Day.End), Step, key.Needed, token));

    private static CrossSectionWidthSearch ComputeSearch(SearchKey key, CancellationToken token)
    {
        // Past the end of the data there's nothing to find; a prediction has no end.
        var until = key.From + SearchSpan;
        if (!key.Section.Samples.SelectMany(s => s.Series).Any(s => s.Source.IsPredicted)
            && key.Section.WaterLevelTimeRange() is { } range
            && range.End < until.UtcDateTime)
        {
            until = new DateTimeOffset(DateTime.SpecifyKind(range.End, DateTimeKind.Utc));
        }

        return until <= key.From
            ? new CrossSectionWidthSearch(null, until)
            : new CrossSectionWidthSearch(key.Section.FindNextAtLeast(key.From, until, Step, key.Needed, key.Width, token), until);
    }

    private sealed record DayKey(CrossSection Section, Quantities.Depth Needed, (DateTime Start, DateTime End) Day);

    private sealed record SearchKey(CrossSection Section, Quantities.Depth Needed, DateTimeOffset From, Length Width);

    /// <summary>One answer at a time for the latest key; an older key's is cancelled and dropped.</summary>
    private sealed class Work<TKey, TResult>(CrossSectionDayService owner, Func<TKey, CancellationToken, TResult> compute)
        where TKey : class
        where TResult : class
    {
        private TKey? _key;
        private CancellationTokenSource? _cancel;

        public TResult? Result { get; private set; }

        public bool IsRunning => _cancel is not null;

        public void Want(TKey? key)
        {
            if (Equals(key, _key))
                return;
            _key = key;
            Result = null;
            _cancel?.Cancel();
            _cancel = null;
            if (key is null)
                return;
            var cancel = _cancel = new CancellationTokenSource();
            _ = Task.Run(() =>
            {
                TResult? result = null;
                try
                {
                    result = compute(key, cancel.Token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    // Data that can't be read leaves the curve out; the section has already said why.
                    System.Diagnostics.Trace.TraceWarning($"The cross section's day couldn't be worked out: {ex.Message}");
                }

                owner._post(() =>
                {
                    if (owner._disposed || !ReferenceEquals(_cancel, cancel))
                        return;
                    _cancel = null;
                    Result = result;
                    owner.Update();
                    owner.Changed?.Invoke(owner, EventArgs.Empty);
                });
            });
        }
    }
}
