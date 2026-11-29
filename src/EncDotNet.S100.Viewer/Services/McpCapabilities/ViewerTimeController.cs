namespace EncDotNet.S100.Viewer.Services.McpCapabilities;

/// <summary>
/// Adapts the active map's time in <see cref="MapTimes"/> to the shared
/// <see cref="ITimeController"/> that backs the <c>set_time_step</c> tool.
/// </summary>
/// <remarks>
/// The read side maps straight through — <see cref="Current"/> to the active
/// map's time and <see cref="AvailableSteps"/> to the aggregated samples
/// (empty when nothing time-aware is loaded, which the tool surfaces as
/// <c>host_not_ready</c>). <see cref="SetTimeAsync"/> sets the active map's
/// time, and the link moves the others (split map step 3 Q6). It marshals the
/// change onto the UI thread, where <see cref="MapTimes"/> raises its events.
/// </remarks>
/// <param name="times">Each map's view time.</param>
/// <param name="dispatcher">Runs an action on the UI thread.</param>
internal sealed class ViewerTimeController(
    MapTimes times,
    Func<Action, Task> dispatcher)
    : ITimeController
{
    private readonly MapTimes _times = times
        ?? throw new ArgumentNullException(nameof(times));

    private readonly Func<Action, Task> _dispatcher = dispatcher
        ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <inheritdoc />
    public DateTime? Current => _times.TimeOf(null);

    /// <inheritdoc />
    public IReadOnlyList<DateTime> AvailableSteps => _times.Range.AllSamples;

    /// <inheritdoc />
    public Task SetTimeAsync(DateTime time, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _dispatcher(() => _times.SetTime(null, time));
    }
}
