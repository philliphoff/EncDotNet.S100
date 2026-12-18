using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The tide curve and the width over the day (#2127), over
/// <see cref="PassageCheckFixture"/>'s bathymetry: 15 m deep with a 9 m shoal
/// the line crosses. High water is 2 m at 03:00 and 15:00, low water 0 m at
/// 09:00 and 21:00, and 10.1 m is needed, so the shoal is deep enough, and the
/// line about 3,900 m wide instead of 1,700 m, while the tide is 1.1 m or more:
/// a little less than 00:00–06:00 and 12:00–18:00.
/// </summary>
public sealed class CrossSectionTideTests : IDisposable
{
    private static readonly GeoPosition A = new(0.005, 0.095);
    private static readonly GeoPosition B = new(0.005, 0.130);
    private static readonly DateTime Day = PassageCheckFixture.WaterStart.Date;

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public CrossSectionTideTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    // ── The curve (D13) ─────────────────────────────────────────────

    [AvaloniaFact]
    public void The_curve_covers_the_day_on_the_sections_height_scale()
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        var curve = host.Find<CrossSectionTideControl>("CrossSection.Tide");
        var section = host.Find<CrossSectionPlotControl>("CrossSection.Plot");

        Assert.Equal(Day, fixture.Curve.Period.Start.UtcDateTime);
        Assert.Equal(Day.AddDays(1), fixture.Curve.Period.End.UtcDateTime);
        Assert.Equal(["00:00", "06:00", "12:00", "18:00", "00:00"], fixture.Curve.Ticks.Select(t => t.Label));

        // The same height is at the same place in both, so the surface runs straight across.
        var inCurve = curve.TranslatePoint(new Point(0, curve.YOf(1.5)!.Value), host.Window)!.Value.Y;
        var inSection = section.TranslatePoint(new Point(0, section.YOf(1.5)!.Value), host.Window)!.Value.Y;
        Assert.Equal(inSection, inCurve, 3);
        Assert.NotEmpty(host.CaptureFrame());
    }

    [AvaloniaFact]
    public void Dragging_the_curve_moves_the_view_time_and_leaves_Live()
    {
        using var fixture = new Fixture(now: Day.AddHours(10));
        using var host = fixture.Show();
        fixture.Time.Times.GoLive(null);
        fixture.Settle();
        Assert.Equal(TimeMode.Live, fixture.Time.Mode);
        var curve = host.Find<CrossSectionTideControl>("CrossSection.Tide");

        host.Window.MouseDown(At(host, curve, 7), MouseButton.Left);
        Assert.Equal(TimeMode.Pinned, fixture.Time.Mode);
        AssertNear(Day.AddHours(7), fixture.Time.CurrentTime);

        host.Window.MouseMove(At(host, curve, 12.5));
        AssertNear(Day.AddHours(12.5), fixture.Time.CurrentTime);
        Assert.Equal(0, fixture.Time.CurrentTime!.Value.Minute % 5);

        host.Window.MouseUp(At(host, curve, 12.5), MouseButton.Left);
        host.Window.MouseMove(At(host, curve, 20));
        AssertNear(Day.AddHours(12.5), fixture.Time.CurrentTime); // let go

        fixture.Settle();
        Assert.Equal(fixture.Time.CurrentTime, fixture.Service.Current!.Active.Time.UtcDateTime);

        // Past either end of the axis is the day's end: it never becomes another day.
        host.Window.MouseDown(At(host, curve, 20), MouseButton.Left);
        host.Window.MouseMove(curve.TranslatePoint(new Point(curve.Bounds.Width - 1, 60), host.Window)!.Value);
        Assert.Equal(Day.AddDays(1).AddMinutes(-1), fixture.Time.CurrentTime);
        host.Window.MouseUp(At(host, curve, 20), MouseButton.Left);
    }

    [AvaloniaFact]
    public void The_keys_step_the_time_and_N_goes_live()
    {
        using var fixture = new Fixture(now: Day.AddHours(10));
        using var host = fixture.Show();
        fixture.MoveTo(12);
        host.Find<CrossSectionTideControl>("CrossSection.Tide").Focus();

        Press(PhysicalKey.ArrowRight, Day.AddHours(12).AddMinutes(10));
        Press(PhysicalKey.ArrowLeft, Day.AddHours(12));
        Press(PhysicalKey.ArrowUp, Day.AddHours(12).AddMinutes(10));
        Press(PhysicalKey.ArrowDown, Day.AddHours(12));
        Press(PhysicalKey.PageUp, Day.AddHours(13));
        Press(PhysicalKey.PageDown, Day.AddHours(12));
        Press(PhysicalKey.End, Day.AddDays(1).AddMinutes(-1));
        Press(PhysicalKey.ArrowRight, Day.AddDays(1).AddMinutes(-1));
        Press(PhysicalKey.Home, Day);
        Press(PhysicalKey.PageDown, Day);
        Assert.Equal(TimeMode.Pinned, fixture.Time.Mode);

        Press(PhysicalKey.N, Day.AddHours(10));
        Assert.Equal(TimeMode.Live, fixture.Time.Mode);

        void Press(PhysicalKey key, DateTime expected)
        {
            host.Press(key);
            fixture.Settle();
            Assert.Equal(expected, fixture.Time.CurrentTime);
        }
    }

    [AvaloniaFact]
    public void High_and_low_water_jump_to_their_time()
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        fixture.MoveTo(12);
        host.Settle();
        var marks = host.FindAll<Button>("CrossSection.TideMark");
        Assert.Equal(["HW 03:00", "LW 09:00", "HW 15:00", "LW 21:00"], marks.Select(m => m.Content as string));

        host.Click(marks[2]);
        fixture.Settle();
        Assert.Equal(Day.AddHours(15), fixture.Time.CurrentTime);
        Assert.EndsWith("water level +2.0 m, high water", fixture.Tab.Tide.ValueText);
        Assert.Same(marks[2], host.FindAll<Button>("CrossSection.TideMark")[2]); // it keeps its focus

        // On the curve itself, a click near the mark goes to it exactly.
        fixture.MoveTo(12);
        host.Settle();
        var curve = host.Find<CrossSectionTideControl>("CrossSection.Tide");
        var near = At(host, curve, 9) + new Point(4, 0);
        host.Window.MouseDown(near, MouseButton.Left);
        host.Window.MouseUp(near, MouseButton.Left);
        Assert.Equal(Day.AddHours(9), fixture.Time.CurrentTime);
    }

    [AvaloniaFact]
    public void It_is_a_slider_named_Tide_whose_value_is_the_time_and_level()
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        fixture.MoveTo(15);
        host.Settle();
        var peer = ControlAutomationPeer.CreatePeerForElement(host.Find<CrossSectionTideControl>("CrossSection.Tide"));
        var value = Assert.IsAssignableFrom<IValueProvider>(peer);

        Assert.Equal("Tide", peer.GetName());
        Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
        Assert.StartsWith("2024-06-01 15:00:00 UTC · water level +2.0 m", value.Value);

        value.SetValue("06:20");
        Assert.Equal(Day.AddHours(6).AddMinutes(20), fixture.Time.CurrentTime);
        Assert.Throws<ArgumentException>(() => value.SetValue("soon"));
        Assert.Throws<ArgumentException>(() => value.SetValue("2024-06-03 10:00"));
        Assert.Equal(Day.AddHours(6).AddMinutes(20), fixture.Time.CurrentTime);
    }

    [AvaloniaFact]
    public void Where_the_data_ends_the_curve_does_too()
    {
        using var fixture = new Fixture(from: 6, to: 18);
        using var host = fixture.Show();
        fixture.MoveTo(20);
        host.Settle();

        Assert.True(fixture.Tab.Tide.HasCurve);
        Assert.All(fixture.Curve.Period.Steps, s => Assert.Equal(
            s.Time.UtcDateTime >= Day.AddHours(6) && s.Time.UtcDateTime <= Day.AddHours(18),
            s.WaterLevel is not null));
        Assert.Null(fixture.Tab.Tide.Level);
        Assert.Contains("not applied", fixture.Tab.Tide.ValueText);
        Assert.NotEmpty(host.CaptureFrame());
    }

    [AvaloniaFact]
    public void Without_a_water_level_there_is_no_curve()
    {
        using (var other = new Fixture(depthDatum: 12))
        using (var host = other.Show())
        {
            Assert.False(host.IsShown("CrossSection.Tide"));
            Assert.Empty(other.Tab.Tide.Marks);
        }

        using var fixture = new Fixture();
        using var shown = fixture.Show();
        Assert.True(shown.IsShown("CrossSection.Tide"));
        fixture.MoveTo(24 * 5);
        shown.Settle();
        Assert.False(shown.IsShown("CrossSection.Tide"));
    }

    [AvaloniaFact]
    public void Moving_the_time_within_the_day_does_not_work_it_out_again()
    {
        using var fixture = new Fixture();
        var day = fixture.Service.OverDay.Current;
        fixture.MoveTo(13);
        Assert.Same(day, fixture.Service.OverDay.Current);

        fixture.Service.SetEdits(new CrossSectionEdits { Needed = Depth.FromMetres(12) });
        Assert.Null(Record.Exception(fixture.Settle));
        Assert.NotSame(day, fixture.Service.OverDay.Current);
        Assert.Equal(12, fixture.Curve.Period.NeededDepth.TotalMetres);
    }

    // ── The needed width (D11) ──────────────────────────────────────

    [AvaloniaFact]
    public void A_needed_width_lists_its_times_and_offers_the_next_one()
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        fixture.MoveTo(9);
        host.Settle();
        Assert.False(host.IsShown("CrossSection.WidthTimes"));
        Assert.Equal(string.Empty, host.Find<TextBox>("CrossSection.NeededWidth").Text);

        Enter(host, "3000");
        fixture.Settle();
        host.Settle();
        Assert.Equal("3,000 m", fixture.Tab.NeededWidthText);
        Assert.StartsWith("3,000 m or more 00:", host.Find<TextBlock>("CrossSection.WidthTimes").Text);
        Assert.Equal(2, fixture.Curve.Spans.Count);

        host.Click(host.Find<Button>("CrossSection.NextWidth"));
        fixture.Settle();
        host.Settle();
        Assert.Equal(fixture.Curve.Spans[1].Start.UtcDateTime, fixture.Time.CurrentTime);
        Assert.True(fixture.Service.Current!.Active.NavigableWidth!.Value.TotalMetres >= 3000);
        Assert.False(host.IsShown("CrossSection.NextWidth")); // it's wide enough now

        // Emptied, it's gone.
        Enter(host, string.Empty);
        fixture.Settle();
        Assert.Null(fixture.Tab.Tide.TimesText);
    }

    [AvaloniaFact]
    public void The_next_time_can_be_on_a_later_day_or_not_known()
    {
        // Springs from the third day: only then is there a metre more.
        using var fixture = new Fixture(to: 24 * 5, tide: t => Tide(t) + (t >= Day.AddDays(2) ? 1 : 0), needed: 11.5);
        using var host = fixture.Show();
        Enter(host, "3000");
        fixture.Settle();
        host.Settle();

        Assert.Equal("Never 3,000 m or more on this day", fixture.Tab.Tide.TimesText);
        host.Click(host.Find<Button>("CrossSection.NextWidth"));
        fixture.Settle();
        Assert.InRange(fixture.Time.CurrentTime!.Value, Day.AddDays(2), Day.AddDays(2).AddHours(3));
        Assert.True(fixture.Service.Current!.Active.NavigableWidth!.Value.TotalMetres >= 3000);

        Enter(host, "9000");
        fixture.Settle();
        Assert.Null(fixture.Tab.Tide.NextText);
        Assert.Equal("No later time found up to 2024-06-06 00:00:00 UTC", fixture.Tab.Tide.NextNote);
    }

    [AvaloniaTheory]
    [InlineData("wide")]
    [InlineData("0")]
    [InlineData("-5")]
    public void A_needed_width_that_cant_be_one_says_so(string text)
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        Enter(host, text);

        Assert.Equal(Strings.CrossSection_InvalidNeededWidth, host.Find<TextBlock>("CrossSection.NeededWidthError").Text);
        Assert.Null(fixture.Service.OverDay.NeededWidth);
        host.Press(PhysicalKey.Escape);
        Assert.False(host.IsShown("CrossSection.NeededWidthError"));
    }

    [AvaloniaFact]
    public void Closing_the_section_drops_the_needed_width()
    {
        using var fixture = new Fixture();
        fixture.Service.OverDay.SetNeededWidth(Length.FromMetres(100));
        fixture.Settle();
        fixture.State.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(fixture.Service.OverDay.NeededWidth);
        Assert.Null(fixture.Service.OverDay.Current);
        Assert.False(fixture.Tab.Tide.HasCurve);
    }

    [AvaloniaFact]
    public async Task The_curve_draws_when_another_thread_used_its_type_first()
    {
        // As for the section: a static AvaloniaObject belongs to the first thread that touches the type.
        var type = typeof(CrossSectionTideControl);
        await Task.Run(
            () => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle),
            TestContext.Current.CancellationToken);

        using var fixture = new Fixture();
        using var host = fixture.Show();
        Assert.NotEmpty(host.CaptureFrame());
        Assert.DoesNotContain(
            type.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic),
            f => f.GetValue(null) is AvaloniaObject);
    }

    private static float Tide(DateTime t) => (float)(1 + Math.Cos((t - Day.AddHours(3)).TotalHours / 12 * 2 * Math.PI));

    private static Point At(ViewHost host, CrossSectionTideControl curve, double hour) =>
        curve.TranslatePoint(new Point(curve.XOf(new DateTimeOffset(Day.AddHours(hour)))!.Value, 60), host.Window)!.Value;

    private static void AssertNear(DateTime expected, DateTime? actual) =>
        Assert.InRange((actual!.Value - expected).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(6));

    private static void Enter(ViewHost host, string text)
    {
        var box = host.Find<TextBox>("CrossSection.NeededWidth");
        box.Focus();
        box.SelectAll();
        if (text.Length == 0)
            host.Press(PhysicalKey.Delete);
        else
            host.Type(text);
        host.Press(PhysicalKey.Enter);
    }

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(double from = -24, double to = 48, Func<DateTime, float>? tide = null, int? depthDatum = PassageCheckFixture.Lat, DateTime? now = null, double needed = 10.1)
        {
            var data = new PassageCheckFixture(
                waterEnd: Day.AddHours(to), depthDatum: depthDatum, tide: tide ?? Tide, waterStart: Day.AddHours(from));
            Time = new TestTime(now is { } n ? new FixedClock(n) : null);
            Time.Range.SetOpenEndedTime(true);
            Time.MoveTo(new DateTimeOffset(Day.AddHours(8)));
            Service = new CrossSectionService(
                State,
                data.Catalog,
                PassageCheckFixture.NewSources(),
                Time.Times,
                new RoutesService(new ClockViewTime(TimeProvider.System)),
                mariner: null,
                new Utc(),
                action => Dispatcher.UIThread.Post(action));
            Tab = new CrossSectionViewModel(Service, CrossSectionChartTests.Unadjusted(Service), mariner: null, new Utc());
            State.SetLine(A, B);
            Service.SetEdits(new CrossSectionEdits { Needed = Depth.FromMetres(needed) });
            Settle();
        }

        public CrossSectionState State { get; } = new();

        public CrossSectionService Service { get; }

        public CrossSectionViewModel Tab { get; }

        public TestTime Time { get; }

        public CrossSectionTideCurve Curve => Assert.IsType<CrossSectionTideCurve>(Tab.Tide.Curve);

        public void MoveTo(double hour)
        {
            Time.MoveTo(new DateTimeOffset(Day.AddHours(hour)));
            Settle();
        }

        public void Settle()
        {
            Dispatcher.UIThread.RunJobs();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while ((Service.IsBuilding || Service.OverDay.IsBuilding) && DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.False(Service.IsBuilding || Service.OverDay.IsBuilding, "Timed out waiting for the section.");
            Assert.Null(Service.Error);
        }

        public ViewHost Show()
        {
            var host = ViewHost.Show(new CrossSectionView { DataContext = Tab }, width: 1000, height: 420);
            host.Settle();
            return host;
        }

        public void Dispose() => Service.Dispose();
    }
}
