using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.Services;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="TimelineRange"/> attached to several map sessions (split map,
/// #1731): the range reads the primary, every session takes the app's clock,
/// and detaching the primary hands over to the next session.
/// </summary>
public sealed class TimelineRangeMultiSessionTests
{
    private static readonly DateTime Start = new(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc);

    private static MapsuiMapTimeSnapshot Range(DateTime minimum) => new()
    {
        Minimum = minimum,
        Maximum = minimum.AddDays(1),
        Current = minimum,
        Samples = [minimum, minimum.AddDays(1)],
    };

    [Fact]
    public void A_second_session_attaches_and_takes_the_clock()
    {
        var clock = new FakeTimeProvider();
        var time = new TestTime(clock);
        var first = new FakeMapDatasetSession();
        var second = new FakeMapDatasetSession();

        time.Range.AttachTo(first);
        time.Range.AttachTo(second);
        time.Range.AttachTo(second);
        first.RaiseTimeRangeChanged(Range(Start));

        Assert.Same(clock, first.Clock);
        Assert.Same(clock, second.Clock);
        // The view time starts at the first sample.
        Assert.Equal(Start, time.CurrentTime);
    }

    [Fact]
    public void The_range_reads_the_primary_only()
    {
        var range = new TimelineRange();
        var first = new FakeMapDatasetSession();
        var second = new FakeMapDatasetSession();
        range.AttachTo(first);
        range.AttachTo(second);
        var ranges = 0;
        range.RangeChanged += () => ranges++;

        second.RaiseTimeRangeChanged(Range(Start.AddHours(5)));

        Assert.Equal(0, ranges);
        Assert.False(range.IsActive);
    }

    [Fact]
    public void Detaching_the_primary_hands_the_range_to_the_next_session()
    {
        var range = new TimelineRange();
        var first = new FakeMapDatasetSession();
        var second = new FakeMapDatasetSession { TimeSnapshot = Range(Start.AddHours(2)) };
        range.AttachTo(first);
        range.AttachTo(second);
        var ranges = 0;
        range.RangeChanged += () => ranges++;

        Assert.True(range.Detach(first));

        Assert.False(first.HasSubscribers);
        Assert.Equal(1, ranges);
        Assert.Equal(Start.AddHours(2), range.MinTime);
        second.RaiseTimeRangeChanged(Range(Start.AddHours(4)));
        Assert.Equal(Start.AddHours(4), range.MinTime);

        Assert.True(range.Detach(second));
        Assert.False(range.IsActive);
        Assert.False(range.Detach(second));
    }
}
